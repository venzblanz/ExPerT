using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ExPerT.Data;
using ExPerT.Models;
using ExPerT.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ExPerT.Services;

public sealed record SyncRunResult(
    bool Success,
    bool IsConfigured,
    int PushedUsers = 0,
    int PushedCategories = 0,
    int PushedExpenses = 0,
    int PulledUsers = 0,
    int PulledCategories = 0,
    int PulledExpenses = 0,
    string? ErrorMessage = null);

public sealed record EntitySyncCounts(int Synced, int PendingUpsert, int PendingDelete);

public sealed record SyncStatusReport(
    bool IsConfigured,
    string SupabaseUrl,
    EntitySyncCounts Users,
    EntitySyncCounts Categories,
    EntitySyncCounts Expenses,
    DateTime? LastSuccessfulSyncAtUtc,
    DateTime? LastPullAtUtc,
    string? LastSyncError);

public sealed class SupabaseSyncService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly SupabaseOptions _options;
    private readonly ILogger<SupabaseSyncService> _logger;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public SupabaseSyncService(
        IDbContextFactory<AppDbContext> dbFactory,
        IHttpClientFactory httpClientFactory,
        IOptions<SupabaseOptions> options,
        ILogger<SupabaseSyncService> logger)
    {
        _dbFactory = dbFactory;
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public bool IsConfigured => _options.IsConfigured;

    // Best-effort push after local writes; stays queued in SQLite if offline.
    public async Task TriggerWriteThroughAsync()
    {
        if (!_options.IsConfigured)
        {
            return;
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            await TryPushPendingAsync(cts.Token);
        }
        catch (Exception ex) when (IsTransientNetworkException(ex))
        {
            _logger.LogDebug(ex, "Offline during write-through push; changes kept pending in SQLite.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Write-through sync to Supabase deferred; changes kept pending in SQLite.");
        }
    }

    public async Task<SyncRunResult> TryPushPendingAsync(CancellationToken ct = default)
    {
        if (!_options.IsConfigured)
        {
            return new SyncRunResult(true, IsConfigured: false);
        }

        await _syncLock.WaitAsync(ct);
        try
        {
            var (users, cats, exps) = await PushPendingInternalAsync(ct);
            await RecordSyncOutcomeAsync(pullTimeUtc: null, success: true, error: null);
            return new SyncRunResult(true, true, PushedUsers: users, PushedCategories: cats, PushedExpenses: exps);
        }
        catch (Exception ex)
        {
            await SafeRecordErrorAsync(ex.Message);
            if (IsTransientNetworkException(ex))
            {
                _logger.LogDebug(ex, "Supabase unavailable; local changes remain pending.");
                return new SyncRunResult(false, true, ErrorMessage: "Network/Supabase unreachable (saved offline in SQLite).");
            }
            _logger.LogWarning(ex, "Supabase push failed.");
            return new SyncRunResult(false, true, ErrorMessage: ex.Message);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<SyncRunResult> SyncAllAsync(CancellationToken ct = default)
    {
        if (!_options.IsConfigured)
        {
            return new SyncRunResult(false, IsConfigured: false, ErrorMessage: "Supabase is not configured.");
        }

        await _syncLock.WaitAsync(ct);
        try
        {
            var (pushedUsers, pushedCats, pushedExps) = await PushPendingInternalAsync(ct);
            var (pulledUsers, pulledCats, pulledExps, pullStamp) = await PullUpdatesInternalAsync(ct);
            await RecordSyncOutcomeAsync(pullTimeUtc: pullStamp, success: true, error: null);

            return new SyncRunResult(
                Success: true,
                IsConfigured: true,
                PushedUsers: pushedUsers,
                PushedCategories: pushedCats,
                PushedExpenses: pushedExps,
                PulledUsers: pulledUsers,
                PulledCategories: pulledCats,
                PulledExpenses: pulledExps);
        }
        catch (Exception ex)
        {
            await SafeRecordErrorAsync(ex.Message);
            var msg = IsTransientNetworkException(ex)
                ? $"Network/Supabase unreachable: {ex.Message}"
                : ex.Message;
            return new SyncRunResult(false, true, ErrorMessage: msg);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<SyncStatusReport> GetStatusAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var userStates = await db.Users.IgnoreQueryFilters().Select(u => u.SyncState).ToListAsync(ct);
        var catStates = await db.Categories.IgnoreQueryFilters().Select(c => c.SyncState).ToListAsync(ct);
        var expStates = await db.Expenses.IgnoreQueryFilters().Select(e => e.SyncState).ToListAsync(ct);
        var meta = await db.SyncMetadata.AsNoTracking().OrderBy(m => m.Id).FirstOrDefaultAsync(ct);

        static EntitySyncCounts Summarize(List<SyncState> states) => new(
            states.Count(s => s == SyncState.Synced),
            states.Count(s => s == SyncState.PendingUpsert),
            states.Count(s => s == SyncState.PendingDelete));

        return new SyncStatusReport(
            _options.IsConfigured,
            _options.NormalizedBaseUrl,
            Summarize(userStates),
            Summarize(catStates),
            Summarize(expStates),
            meta?.LastSuccessfulSyncAtUtc,
            meta?.LastPullAtUtc,
            meta?.LastSyncError);
    }

    private async Task<(int Users, int Categories, int Expenses)> PushPendingInternalAsync(CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        using var client = CreateClient();

        var pushedUsers = 0;
        var pushedCategories = 0;
        var pushedExpenses = 0;

        // Merge offline DBs by email SyncId before pushing.
        var pendingUsers = await db.Users
            .IgnoreQueryFilters()
            .Where(u => u.SyncState != SyncState.Synced)
            .ToListAsync(ct);

        foreach (var user in pendingUsers)
        {
            var existingRemote = await FetchRemoteUserByEmailAsync(client, user.Email, ct);
            if (existingRemote is not null && existingRemote.SyncId != user.SyncId)
            {
                user.SyncId = existingRemote.SyncId;
                await db.SaveChangesAsync(ct);

                if (existingRemote.UpdatedAtUtc.UtcDateTime > EnsureUtc(user.UpdatedAtUtc).UtcDateTime)
                {
                    user.FullName = existingRemote.FullName;
                    user.CurrencyCode = existingRemote.CurrencyCode;
                    user.PasswordHash = existingRemote.PasswordHash;
                    user.UpdatedAtUtc = existingRemote.UpdatedAtUtc.UtcDateTime;
                    user.SyncState = SyncState.Synced;
                    await db.SaveChangesAsync(ct);
                    continue;
                }
            }

            var dto = new RemoteUserDto
            {
                SyncId = user.SyncId,
                FullName = user.FullName,
                Email = user.Email,
                PasswordHash = user.PasswordHash,
                CurrencyCode = user.CurrencyCode,
                CreatedAt = EnsureUtc(user.CreatedAt),
                UpdatedAtUtc = EnsureUtc(user.UpdatedAtUtc),
                IsDeleted = user.IsDeleted
            };

            await UpsertBatchAsync(client, "app_users", "sync_id", new[] { dto }, ct);
            user.SyncState = SyncState.Synced;
            pushedUsers++;
        }
        if (pendingUsers.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        // Push category deletes before upserts to avoid unique-name collisions.
        var pendingCatDeletes = await db.Categories
            .IgnoreQueryFilters()
            .Include(c => c.User)
            .Where(c => c.SyncState == SyncState.PendingDelete)
            .ToListAsync(ct);

        if (pendingCatDeletes.Count > 0)
        {
            var delDtos = pendingCatDeletes.Select(c => new RemoteCategoryDto
            {
                SyncId = c.SyncId,
                UserSyncId = c.User.SyncId,
                Name = c.Name,
                ColorHex = c.ColorHex,
                Icon = c.Icon,
                BudgetPeriod = (int)c.BudgetPeriod,
                BudgetLimit = c.BudgetLimit,
                CreatedAt = EnsureUtc(c.CreatedAt),
                UpdatedAtUtc = EnsureUtc(c.UpdatedAtUtc),
                IsDeleted = true
            }).ToList();

            await UpsertBatchAsync(client, "categories", "sync_id", delDtos, ct);
            foreach (var cat in pendingCatDeletes)
            {
                cat.SyncState = SyncState.Synced;
            }
            pushedCategories += pendingCatDeletes.Count;
            await db.SaveChangesAsync(ct);
        }

        // Push categories before expenses so foreign references exist remotely.
        var pendingCatUpserts = await db.Categories
            .IgnoreQueryFilters()
            .Include(c => c.User)
            .Where(c => c.SyncState == SyncState.PendingUpsert)
            .ToListAsync(ct);

        if (pendingCatUpserts.Count > 0)
        {
            var userSyncIds = pendingCatUpserts.Select(c => c.User.SyncId).Distinct().ToList();
            var remoteCatsByUser = new Dictionary<Guid, List<RemoteCategoryDto>>();
            foreach (var uid in userSyncIds)
            {
                remoteCatsByUser[uid] = await FetchActiveRemoteCategoriesForUserAsync(client, uid, ct);
            }

            var catDtos = new List<RemoteCategoryDto>(pendingCatUpserts.Count);
            foreach (var cat in pendingCatUpserts)
            {
                if (remoteCatsByUser.TryGetValue(cat.User.SyncId, out var existingList))
                {
                    var matchByName = existingList.FirstOrDefault(r =>
                        string.Equals(r.Name, cat.Name, StringComparison.OrdinalIgnoreCase) && r.SyncId != cat.SyncId);
                    if (matchByName is not null)
                    {
                        cat.SyncId = matchByName.SyncId;
                    }
                }

                catDtos.Add(new RemoteCategoryDto
                {
                    SyncId = cat.SyncId,
                    UserSyncId = cat.User.SyncId,
                    Name = cat.Name,
                    ColorHex = cat.ColorHex,
                    Icon = cat.Icon,
                    BudgetPeriod = (int)cat.BudgetPeriod,
                    BudgetLimit = cat.BudgetLimit,
                    CreatedAt = EnsureUtc(cat.CreatedAt),
                    UpdatedAtUtc = EnsureUtc(cat.UpdatedAtUtc),
                    IsDeleted = cat.IsDeleted
                });
            }

            await UpsertBatchAsync(client, "categories", "sync_id", catDtos, ct);
            foreach (var cat in pendingCatUpserts)
            {
                cat.SyncState = SyncState.Synced;
            }
            pushedCategories += pendingCatUpserts.Count;
            await db.SaveChangesAsync(ct);
        }

        var pendingExpenses = await db.Expenses
            .IgnoreQueryFilters()
            .Include(e => e.User)
            .Include(e => e.Category)
            .Where(e => e.SyncState != SyncState.Synced)
            .ToListAsync(ct);

        if (pendingExpenses.Count > 0)
        {
            var expDtos = pendingExpenses.Select(e => new RemoteExpenseDto
            {
                SyncId = e.SyncId,
                UserSyncId = e.User.SyncId,
                CategorySyncId = e.Category.SyncId,
                Title = e.Title,
                Amount = e.Amount,
                ExpenseDate = e.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Notes = e.Notes,
                CreatedAt = EnsureUtc(e.CreatedAt),
                UpdatedAtUtc = EnsureUtc(e.UpdatedAtUtc),
                IsDeleted = e.IsDeleted
            }).ToList();

            await UpsertBatchAsync(client, "expenses", "sync_id", expDtos, ct);
            foreach (var exp in pendingExpenses)
            {
                exp.SyncState = SyncState.Synced;
            }
            pushedExpenses += pendingExpenses.Count;
            await db.SaveChangesAsync(ct);
        }

        return (pushedUsers, pushedCategories, pushedExpenses);
    }

    private async Task<(int Users, int Categories, int Expenses, DateTime PullStampUtc)> PullUpdatesInternalAsync(CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        using var client = CreateClient();

        var meta = await db.SyncMetadata.AsNoTracking().OrderBy(m => m.Id).FirstOrDefaultAsync(ct);
        var sinceUtc = meta?.LastPullAtUtc?.AddSeconds(-5);
        var nextPullStampUtc = DateTime.UtcNow;

        var pulledUsers = 0;
        var pulledCategories = 0;
        var pulledExpenses = 0;

        var remoteUsers = await FetchUpdatesAsync<RemoteUserDto>(client, "app_users", sinceUtc, ct);
        if (remoteUsers.Count > 0)
        {
            var localUsers = await db.Users.IgnoreQueryFilters().ToListAsync(ct);
            foreach (var ru in remoteUsers)
            {
                var local = localUsers.FirstOrDefault(u => u.SyncId == ru.SyncId)
                            ?? localUsers.FirstOrDefault(u => string.Equals(u.Email, ru.Email, StringComparison.OrdinalIgnoreCase));

                if (local is null)
                {
                    if (!ru.IsDeleted)
                    {
                        var added = new User
                        {
                            SyncId = ru.SyncId,
                            FullName = ru.FullName,
                            Email = ru.Email.Trim().ToLowerInvariant(),
                            PasswordHash = ru.PasswordHash,
                            CurrencyCode = ru.CurrencyCode,
                            CreatedAt = ru.CreatedAt.UtcDateTime,
                            UpdatedAtUtc = ru.UpdatedAtUtc.UtcDateTime,
                            IsDeleted = ru.IsDeleted,
                            SyncState = SyncState.Synced
                        };
                        db.Users.Add(added);
                        localUsers.Add(added);
                        pulledUsers++;
                    }
                }
                else if (local.SyncState == SyncState.Synced && ru.UpdatedAtUtc.UtcDateTime > local.UpdatedAtUtc)
                {
                    local.SyncId = ru.SyncId;
                    local.FullName = ru.FullName;
                    local.Email = ru.Email.Trim().ToLowerInvariant();
                    local.PasswordHash = ru.PasswordHash;
                    local.CurrencyCode = ru.CurrencyCode;
                    local.UpdatedAtUtc = ru.UpdatedAtUtc.UtcDateTime;
                    local.IsDeleted = ru.IsDeleted;
                    pulledUsers++;
                }
            }
            await db.SaveChangesAsync(ct);
        }

        var remoteCategories = await FetchUpdatesAsync<RemoteCategoryDto>(client, "categories", sinceUtc, ct);
        if (remoteCategories.Count > 0)
        {
            var usersBySync = await db.Users.IgnoreQueryFilters().ToDictionaryAsync(u => u.SyncId, u => u.Id, ct);
            var localCats = await db.Categories.IgnoreQueryFilters().ToListAsync(ct);

            foreach (var rc in remoteCategories)
            {
                if (!usersBySync.TryGetValue(rc.UserSyncId, out var localUserId))
                {
                    continue;
                }

                var local = localCats.FirstOrDefault(c => c.SyncId == rc.SyncId)
                            ?? (!rc.IsDeleted
                                ? localCats.FirstOrDefault(c => !c.IsDeleted
                                    && c.UserId == localUserId
                                    && string.Equals(c.Name, rc.Name, StringComparison.OrdinalIgnoreCase))
                                : null);

                if (local is null)
                {
                    if (!rc.IsDeleted)
                    {
                        var added = new Category
                        {
                            SyncId = rc.SyncId,
                            UserId = localUserId,
                            Name = rc.Name,
                            ColorHex = rc.ColorHex,
                            Icon = rc.Icon,
                            BudgetPeriod = (BudgetPeriod)rc.BudgetPeriod,
                            BudgetLimit = rc.BudgetLimit,
                            CreatedAt = rc.CreatedAt.UtcDateTime,
                            UpdatedAtUtc = rc.UpdatedAtUtc.UtcDateTime,
                            IsDeleted = false,
                            SyncState = SyncState.Synced
                        };
                        db.Categories.Add(added);
                        localCats.Add(added);
                        pulledCategories++;
                    }
                }
                else if (local.SyncState == SyncState.Synced && rc.UpdatedAtUtc.UtcDateTime > local.UpdatedAtUtc)
                {
                    local.SyncId = rc.SyncId;
                    local.Name = rc.Name;
                    local.ColorHex = rc.ColorHex;
                    local.Icon = rc.Icon;
                    local.BudgetPeriod = (BudgetPeriod)rc.BudgetPeriod;
                    local.BudgetLimit = rc.BudgetLimit;
                    local.UpdatedAtUtc = rc.UpdatedAtUtc.UtcDateTime;
                    local.IsDeleted = rc.IsDeleted;
                    pulledCategories++;
                }
            }
            await db.SaveChangesAsync(ct);
        }

        var remoteExpenses = await FetchUpdatesAsync<RemoteExpenseDto>(client, "expenses", sinceUtc, ct);
        if (remoteExpenses.Count > 0)
        {
            var usersBySync = await db.Users.IgnoreQueryFilters().ToDictionaryAsync(u => u.SyncId, u => u.Id, ct);
            var catsBySync = await db.Categories.IgnoreQueryFilters().ToDictionaryAsync(c => c.SyncId, c => c.Id, ct);
            var localExpenses = await db.Expenses.IgnoreQueryFilters().ToListAsync(ct);

            foreach (var re in remoteExpenses)
            {
                if (!usersBySync.TryGetValue(re.UserSyncId, out var localUserId)
                    || !catsBySync.TryGetValue(re.CategorySyncId, out var localCatId))
                {
                    continue;
                }

                if (!DateOnly.TryParseExact(re.ExpenseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
                {
                    parsedDate = DateOnly.FromDateTime(re.CreatedAt.UtcDateTime);
                }

                var local = localExpenses.FirstOrDefault(e => e.SyncId == re.SyncId);
                if (local is null)
                {
                    if (!re.IsDeleted)
                    {
                        var added = new Expense
                        {
                            SyncId = re.SyncId,
                            UserId = localUserId,
                            CategoryId = localCatId,
                            Title = re.Title,
                            Amount = re.Amount,
                            Date = parsedDate,
                            Notes = re.Notes,
                            CreatedAt = re.CreatedAt.UtcDateTime,
                            UpdatedAtUtc = re.UpdatedAtUtc.UtcDateTime,
                            IsDeleted = false,
                            SyncState = SyncState.Synced
                        };
                        db.Expenses.Add(added);
                        localExpenses.Add(added);
                        pulledExpenses++;
                    }
                }
                else if (local.SyncState == SyncState.Synced && re.UpdatedAtUtc.UtcDateTime > local.UpdatedAtUtc)
                {
                    local.CategoryId = localCatId;
                    local.Title = re.Title;
                    local.Amount = re.Amount;
                    local.Date = parsedDate;
                    local.Notes = re.Notes;
                    local.UpdatedAtUtc = re.UpdatedAtUtc.UtcDateTime;
                    local.IsDeleted = re.IsDeleted;
                    pulledExpenses++;
                }
            }
            await db.SaveChangesAsync(ct);
        }

        return (pulledUsers, pulledCategories, pulledExpenses, nextPullStampUtc);
    }

    private HttpClient CreateClient()
    {
        var client = _httpClientFactory.CreateClient("Supabase");
        client.BaseAddress = new Uri($"{_options.NormalizedBaseUrl}/rest/v1/");
        client.Timeout = TimeSpan.FromSeconds(8);
        client.DefaultRequestHeaders.Clear();
        client.DefaultRequestHeaders.Add("apikey", _options.ApiKey);
        // Only legacy JWT keys belong in Authorization: Bearer; new sb_secret_/sb_publishable_ keys use apikey only.
        if (!_options.ApiKey.StartsWith("sb_", StringComparison.OrdinalIgnoreCase))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        }
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    private static async Task<RemoteUserDto?> FetchRemoteUserByEmailAsync(HttpClient client, string email, CancellationToken ct)
    {
        var url = $"app_users?email=eq.{Uri.EscapeDataString(email)}&select=*&limit=1";
        using var resp = await client.GetAsync(url, ct);
        await EnsureSuccessWithDetailAsync(resp, "app_users lookup", ct);
        var items = await resp.Content.ReadFromJsonAsync<List<RemoteUserDto>>(JsonOptions, ct);
        return items?.FirstOrDefault();
    }

    private static async Task<List<RemoteCategoryDto>> FetchActiveRemoteCategoriesForUserAsync(
        HttpClient client,
        Guid userSyncId,
        CancellationToken ct)
    {
        var url = $"categories?user_sync_id=eq.{userSyncId}&is_deleted=eq.false&select=*";
        using var resp = await client.GetAsync(url, ct);
        await EnsureSuccessWithDetailAsync(resp, "categories lookup", ct);
        return await resp.Content.ReadFromJsonAsync<List<RemoteCategoryDto>>(JsonOptions, ct) ?? [];
    }

    private static async Task<List<T>> FetchUpdatesAsync<T>(
        HttpClient client,
        string table,
        DateTime? sinceUtc,
        CancellationToken ct)
    {
        var filter = sinceUtc.HasValue
            ? $"updated_at_utc=gte.{Uri.EscapeDataString(sinceUtc.Value.ToString("O", CultureInfo.InvariantCulture))}&"
            : string.Empty;

        var url = $"{table}?{filter}select=*&order=updated_at_utc.asc";
        using var resp = await client.GetAsync(url, ct);
        await EnsureSuccessWithDetailAsync(resp, $"{table} pull", ct);
        return await resp.Content.ReadFromJsonAsync<List<T>>(JsonOptions, ct) ?? [];
    }

    private static async Task UpsertBatchAsync<T>(
        HttpClient client,
        string table,
        string onConflictColumn,
        IEnumerable<T> payload,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{table}?on_conflict={onConflictColumn}")
        {
            Content = JsonContent.Create(payload, options: JsonOptions)
        };
        req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");

        using var resp = await client.SendAsync(req, ct);
        await EnsureSuccessWithDetailAsync(resp, $"{table} upsert", ct);
    }

    private static async Task EnsureSuccessWithDetailAsync(HttpResponseMessage resp, string op, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode)
        {
            return;
        }

        var body = await resp.Content.ReadAsStringAsync(ct);
        throw new InvalidOperationException($"Supabase {op} failed ({(int)resp.StatusCode} {resp.ReasonPhrase}): {body}");
    }

    private async Task RecordSyncOutcomeAsync(DateTime? pullTimeUtc, bool success, string? error)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        var meta = await db.SyncMetadata.OrderBy(m => m.Id).FirstOrDefaultAsync();
        if (meta is null)
        {
            meta = new SyncMetadata { Id = 1 };
            db.SyncMetadata.Add(meta);
        }

        if (pullTimeUtc.HasValue)
        {
            meta.LastPullAtUtc = pullTimeUtc.Value;
        }
        if (success)
        {
            meta.LastSuccessfulSyncAtUtc = DateTime.UtcNow;
            meta.LastSyncError = null;
        }
        else if (!string.IsNullOrEmpty(error))
        {
            meta.LastSyncError = error.Length > 500 ? error[..500] : error;
        }

        await db.SaveChangesAsync();
    }

    private async Task SafeRecordErrorAsync(string message)
    {
        try
        {
            await RecordSyncOutcomeAsync(pullTimeUtc: null, success: false, error: message);
        }
        catch
        {
        }
    }

    private static DateTimeOffset EnsureUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc
            ? new DateTimeOffset(dt, TimeSpan.Zero)
            : new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc), TimeSpan.Zero);

    private static bool IsTransientNetworkException(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or OperationCanceledException;

    private sealed class RemoteUserDto
    {
        public Guid SyncId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
        public string CurrencyCode { get; set; } = "USD";
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAtUtc { get; set; }
        public bool IsDeleted { get; set; }
    }

    private sealed class RemoteCategoryDto
    {
        public Guid SyncId { get; set; }
        public Guid UserSyncId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string ColorHex { get; set; } = "#5C3A28";
        public string Icon { get; set; } = "tag";
        public int BudgetPeriod { get; set; }
        public decimal? BudgetLimit { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAtUtc { get; set; }
        public bool IsDeleted { get; set; }
    }

    private sealed class RemoteExpenseDto
    {
        public Guid SyncId { get; set; }
        public Guid UserSyncId { get; set; }
        public Guid CategorySyncId { get; set; }
        public string Title { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string ExpenseDate { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset UpdatedAtUtc { get; set; }
        public bool IsDeleted { get; set; }
    }
}
