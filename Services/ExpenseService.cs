using System.Globalization;
using System.Text;
using ExPerT.Data;
using ExPerT.Models;
using Microsoft.EntityFrameworkCore;

namespace ExPerT.Services;

public sealed record SaveExpenseResult(
    bool Success,
    string? ErrorMessage = null,
    CategoryBudgetStatus? UpdatedBudgetStatus = null);

public class ExpenseService(IDbContextFactory<AppDbContext> dbFactory, SupabaseSyncService? syncService = null)
{
    public async Task<IReadOnlyList<ExpenseListItem>> GetExpensesAsync(
        int userId,
        ExpenseFilter filter,
        DateOnly? referenceDate = null)
    {
        var today = referenceDate ?? DateOnly.FromDateTime(DateTime.Today);
        var (start, end) = ResolveDateFilterRange(filter, today);

        await using var db = await dbFactory.CreateDbContextAsync();

        var query = db.Expenses
            .AsNoTracking()
            .Include(e => e.Category)
            .Where(e => e.UserId == userId);

        if (filter.CategoryId.HasValue)
        {
            query = query.Where(e => e.CategoryId == filter.CategoryId.Value);
        }

        if (start.HasValue)
        {
            query = query.Where(e => e.Date >= start.Value);
        }

        if (end.HasValue)
        {
            query = query.Where(e => e.Date <= end.Value);
        }

        var items = await query
            .Select(e => new ExpenseListItem(
                e.Id,
                e.CategoryId,
                e.Category.Name,
                e.Category.ColorHex,
                e.Category.Icon,
                e.Title,
                e.Amount,
                e.Date,
                e.Notes))
            .ToListAsync();

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            items = items.Where(e =>
                e.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (e.Notes is not null && e.Notes.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                e.CategoryName.Contains(term, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        // Sort in memory so decimal Amount ordering works seamlessly with SQLite.
        IEnumerable<ExpenseListItem> sorted = filter.SortOrder switch
        {
            ExpenseSortOrder.DateAsc => items.OrderBy(e => e.Date).ThenBy(e => e.Id),
            ExpenseSortOrder.AmountDesc => items.OrderByDescending(e => e.Amount).ThenByDescending(e => e.Date),
            ExpenseSortOrder.AmountAsc => items.OrderBy(e => e.Amount).ThenByDescending(e => e.Date),
            _ => items.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
        };

        return sorted.ToList();
    }

    public async Task<SaveExpenseResult> SaveExpenseAsync(int userId, ExpenseInput input)
    {
        var title = input.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            return new SaveExpenseResult(false, "Description is required.");
        }

        if (input.Amount <= 0)
        {
            return new SaveExpenseResult(false, "Amount must be greater than zero.");
        }

        await using var db = await dbFactory.CreateDbContextAsync();

        var category = await db.Categories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == input.CategoryId && c.UserId == userId);

        if (category is null)
        {
            return new SaveExpenseResult(false, "Selected category does not exist.");
        }

        var now = DateTime.UtcNow;
        if (input.Id.HasValue)
        {
            var existing = await db.Expenses
                .FirstOrDefaultAsync(e => e.Id == input.Id.Value && e.UserId == userId);
            if (existing is null)
            {
                return new SaveExpenseResult(false, "Expense not found.");
            }

            existing.Title = title;
            existing.Amount = Math.Round(input.Amount, 2, MidpointRounding.AwayFromZero);
            existing.CategoryId = category.Id;
            existing.Date = input.Date;
            existing.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
            existing.UpdatedAtUtc = now;
            existing.SyncState = SyncState.PendingUpsert;
        }
        else
        {
            var expense = new Expense
            {
                UserId = userId,
                CategoryId = category.Id,
                Title = title,
                Amount = Math.Round(input.Amount, 2, MidpointRounding.AwayFromZero),
                Date = input.Date,
                Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
                CreatedAt = now,
                UpdatedAtUtc = now,
                SyncId = Guid.NewGuid(),
                SyncState = SyncState.PendingUpsert
            };
            db.Expenses.Add(expense);
        }

        await db.SaveChangesAsync();

        var status = await ComputeCategoryStatusForDateAsync(db, userId, category, input.Date);
        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return new SaveExpenseResult(true, UpdatedBudgetStatus: status);
    }

    public async Task<ServiceResult> DeleteExpenseAsync(int userId, int expenseId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == expenseId && e.UserId == userId);
        if (expense is null)
        {
            return new ServiceResult(false, "Expense not found.");
        }

        expense.IsDeleted = true;
        expense.UpdatedAtUtc = DateTime.UtcNow;
        expense.SyncState = SyncState.PendingDelete;
        await db.SaveChangesAsync();

        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return new ServiceResult(true);
    }

    public async Task<CategoryBudgetStatus?> PreviewBudgetImpactAsync(
        int userId,
        int categoryId,
        decimal candidateAmount,
        DateOnly date,
        int? editingExpenseId = null)
    {
        if (categoryId <= 0)
        {
            return null;
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        var category = await db.Categories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == categoryId && c.UserId == userId);

        if (category is null || category.BudgetPeriod == BudgetPeriod.None || category.BudgetLimit is null or <= 0)
        {
            return null;
        }

        var (start, end) = BudgetCalculator.GetPeriodRange(category.BudgetPeriod, date);

        var otherExpenses = await db.Expenses
            .AsNoTracking()
            .Where(e => e.UserId == userId
                        && e.CategoryId == categoryId
                        && e.Date >= start
                        && e.Date <= end
                        && (!editingExpenseId.HasValue || e.Id != editingExpenseId.Value))
            .Select(e => e.Amount)
            .ToListAsync();

        var projectedTotal = otherExpenses.Sum() + Math.Max(0, candidateAmount);
        return BudgetCalculator.BuildStatus(category, projectedTotal, date);
    }

    public async Task<DashboardSummary> GetDashboardSummaryAsync(
        int userId,
        DashboardPeriodMode mode,
        int year,
        int month,
        DateOnly? referenceDate = null)
    {
        var today = referenceDate ?? DateOnly.FromDateTime(DateTime.Today);
        var (weekStart, weekEnd) = BudgetCalculator.GetWeekRange(today);

        var (periodStart, periodEnd, periodLabel, prevStart, prevEnd) = mode switch
        {
            DashboardPeriodMode.ThisWeek => (
                weekStart,
                weekEnd,
                $"This Week ({weekStart:MMM d} – {weekEnd:MMM d})",
                weekStart.AddDays(-7),
                weekEnd.AddDays(-7)),
            DashboardPeriodMode.ThisYear => (
                new DateOnly(year, 1, 1),
                new DateOnly(year, 12, 31),
                $"Year {year}",
                new DateOnly(year - 1, 1, 1),
                new DateOnly(year - 1, 12, 31)),
            DashboardPeriodMode.CustomMonth => (
                new DateOnly(year, month, 1),
                new DateOnly(year, month, 1).AddMonths(1).AddDays(-1),
                new DateOnly(year, month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture),
                new DateOnly(year, month, 1).AddMonths(-1),
                new DateOnly(year, month, 1).AddDays(-1)),
            _ => (
                new DateOnly(today.Year, today.Month, 1),
                new DateOnly(today.Year, today.Month, 1).AddMonths(1).AddDays(-1),
                today.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
                new DateOnly(today.Year, today.Month, 1).AddMonths(-1),
                new DateOnly(today.Year, today.Month, 1).AddDays(-1))
        };

        await using var db = await dbFactory.CreateDbContextAsync();

        var categories = await db.Categories
            .AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.Name)
            .ToListAsync();

        var allExpenses = await db.Expenses
            .AsNoTracking()
            .Where(e => e.UserId == userId)
            .Select(e => new
            {
                e.Id,
                e.CategoryId,
                e.Title,
                e.Amount,
                e.Date,
                e.Notes
            })
            .ToListAsync();

        var periodExpenses = allExpenses
            .Where(e => e.Date >= periodStart && e.Date <= periodEnd)
            .ToList();

        var previousPeriodTotal = allExpenses
            .Where(e => e.Date >= prevStart && e.Date <= prevEnd)
            .Sum(e => e.Amount);

        var thisWeekExpenses = allExpenses
            .Where(e => e.Date >= weekStart && e.Date <= weekEnd)
            .ToList();

        var (activeMonthStart, activeMonthEnd) = BudgetCalculator.GetMonthRange(today.Year, today.Month);

        var periodTotal = periodExpenses.Sum(e => e.Amount);
        var periodCount = periodExpenses.Count;
        var thisWeekTotal = thisWeekExpenses.Sum(e => e.Amount);
        var thisWeekCount = thisWeekExpenses.Count;
        var avgExpense = periodCount > 0 ? Math.Round(periodTotal / periodCount, 2) : 0m;

        var categoryLookup = categories.ToDictionary(c => c.Id);

        // Compute active budget status per category using today's active weekly/monthly window
        // (or the selected custom month when browsing a past/future month for monthly budgets).
        var budgetRefDate = mode == DashboardPeriodMode.CustomMonth
            ? new DateOnly(year, month, 1)
            : today;

        var breakdown = new List<CategorySummaryItem>(categories.Count);
        var activeAlerts = new List<CategoryBudgetStatus>();
        var budgetedCount = 0;
        var overBudgetCount = 0;
        var nearLimitCount = 0;
        decimal totalBudgetLimit = 0m;
        decimal totalBudgetWindowSpent = 0m;

        foreach (var cat in categories)
        {
            var catPeriodExpenses = periodExpenses.Where(e => e.CategoryId == cat.Id).ToList();
            var catPeriodSpent = catPeriodExpenses.Sum(e => e.Amount);
            var share = periodTotal > 0 ? (double)Math.Round(catPeriodSpent / periodTotal * 100m, 1) : 0;

            // Active budget window uses current week for weekly budgets and active/selected month for monthly budgets.
            decimal budgetWindowSpent;
            DateOnly statusRefDate;
            if (cat.BudgetPeriod == BudgetPeriod.Weekly)
            {
                statusRefDate = today;
                budgetWindowSpent = allExpenses
                    .Where(e => e.CategoryId == cat.Id && e.Date >= weekStart && e.Date <= weekEnd)
                    .Sum(e => e.Amount);
            }
            else
            {
                statusRefDate = budgetRefDate;
                var (mStart, mEnd) = mode == DashboardPeriodMode.CustomMonth
                    ? (periodStart, periodEnd)
                    : (activeMonthStart, activeMonthEnd);

                budgetWindowSpent = allExpenses
                    .Where(e => e.CategoryId == cat.Id && e.Date >= mStart && e.Date <= mEnd)
                    .Sum(e => e.Amount);
            }

            var status = BudgetCalculator.BuildStatus(cat, budgetWindowSpent, statusRefDate);
            if (status.HasBudget)
            {
                budgetedCount++;
                totalBudgetLimit += status.Limit!.Value;
                totalBudgetWindowSpent += status.Spent;
                if (status.IsOverBudget)
                {
                    overBudgetCount++;
                    activeAlerts.Add(status);
                }
                else if (status.IsNearLimit)
                {
                    nearLimitCount++;
                    activeAlerts.Add(status);
                }
            }

            breakdown.Add(new CategorySummaryItem(
                cat.Id,
                cat.Name,
                cat.ColorHex,
                cat.Icon,
                catPeriodSpent,
                catPeriodExpenses.Count,
                share,
                status));
        }

        breakdown = breakdown
            .OrderByDescending(b => b.PeriodSpent)
            .ThenBy(b => b.CategoryName)
            .ToList();

        activeAlerts = activeAlerts
            .OrderByDescending(a => a.IsOverBudget)
            .ThenByDescending(a => a.PercentageUsed)
            .ToList();

        var recent = allExpenses
            .OrderByDescending(e => e.Date)
            .ThenByDescending(e => e.Id)
            .Take(6)
            .Select(e =>
            {
                var cat = categoryLookup.GetValueOrDefault(e.CategoryId);
                return new ExpenseListItem(
                    e.Id,
                    e.CategoryId,
                    cat?.Name ?? "Uncategorized",
                    cat?.ColorHex ?? "#5C3A28",
                    cat?.Icon ?? "tag",
                    e.Title,
                    e.Amount,
                    e.Date,
                    e.Notes);
            })
            .ToList();

        var frequent = allExpenses
            .GroupBy(e => (TitleKey: e.Title.Trim().ToLowerInvariant(), e.CategoryId))
            .Select(g =>
            {
                var latest = g.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id).First();
                var cat = categoryLookup.GetValueOrDefault(latest.CategoryId);
                return new FrequentExpenseTemplate(
                    latest.Title,
                    latest.Amount,
                    latest.CategoryId,
                    cat?.Name ?? "Uncategorized",
                    cat?.ColorHex ?? "#5C3A28",
                    cat?.Icon ?? "tag",
                    g.Count());
            })
            .OrderByDescending(f => f.UseCount)
            .ThenBy(f => f.Title)
            .Take(4)
            .ToList();

        var dailyPoints = BuildDailyTrendPoints(periodStart, periodEnd, mode, periodExpenses.Select(e => (e.Date, e.Amount)));

        return new DashboardSummary(
            periodLabel,
            periodStart,
            periodEnd,
            periodTotal,
            previousPeriodTotal,
            periodCount,
            thisWeekTotal,
            thisWeekCount,
            avgExpense,
            budgetedCount,
            overBudgetCount,
            nearLimitCount,
            totalBudgetLimit,
            totalBudgetWindowSpent,
            activeAlerts,
            breakdown,
            recent,
            dailyPoints,
            allExpenses.Count,
            frequent);
    }

    public async Task<ServiceResult> LoadSampleExpensesAsync(int userId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var categories = await db.Categories
            .Where(c => c.UserId == userId)
            .ToListAsync();

        if (categories.Count == 0)
        {
            categories = DbInitializer.CreateStarterCategories(userId);
            db.Categories.AddRange(categories);
            await db.SaveChangesAsync();
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var samples = DbInitializer.CreateSampleExpenses(userId, categories, today);
        db.Expenses.AddRange(samples);
        await db.SaveChangesAsync();

        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return new ServiceResult(true);
    }

    public async Task<byte[]> GenerateCsvAsync(int userId, ExpenseFilter filter)
    {
        var rows = await GetExpensesAsync(userId, filter);
        var sb = new StringBuilder();
        sb.AppendLine("Date,Category,Description,Amount,Notes");

        foreach (var row in rows)
        {
            sb.Append(row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
              .Append(EscapeCsv(row.CategoryName)).Append(',')
              .Append(EscapeCsv(row.Title)).Append(',')
              .Append(row.Amount.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
              .Append(EscapeCsv(row.Notes ?? string.Empty))
              .AppendLine();
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
        return value;
    }

    private static async Task<CategoryBudgetStatus?> ComputeCategoryStatusForDateAsync(
        AppDbContext db,
        int userId,
        Category category,
        DateOnly date)
    {
        if (category.BudgetPeriod == BudgetPeriod.None || category.BudgetLimit is null or <= 0)
        {
            return null;
        }

        var (start, end) = BudgetCalculator.GetPeriodRange(category.BudgetPeriod, date);
        var amounts = await db.Expenses
            .AsNoTracking()
            .Where(e => e.UserId == userId
                        && e.CategoryId == category.Id
                        && e.Date >= start
                        && e.Date <= end)
            .Select(e => e.Amount)
            .ToListAsync();

        return BudgetCalculator.BuildStatus(category, amounts.Sum(), date);
    }

    private static (DateOnly? Start, DateOnly? End) ResolveDateFilterRange(ExpenseFilter filter, DateOnly today) =>
        filter.DatePreset switch
        {
            DateFilterPreset.ThisMonth => BudgetCalculator.GetMonthRange(today.Year, today.Month),
            DateFilterPreset.LastMonth =>
                BudgetCalculator.GetMonthRange(today.AddMonths(-1).Year, today.AddMonths(-1).Month),
            DateFilterPreset.ThisWeek => BudgetCalculator.GetWeekRange(today),
            DateFilterPreset.Custom => (filter.StartDate, filter.EndDate),
            _ => (null, null)
        };

    private static IReadOnlyList<DailySpendPoint> BuildDailyTrendPoints(
        DateOnly periodStart,
        DateOnly periodEnd,
        DashboardPeriodMode mode,
        IEnumerable<(DateOnly Date, decimal Amount)> expenses)
    {
        var expenseList = expenses.ToList();
        var grouped = expenseList
            .GroupBy(e => e.Date)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        var points = new List<DailySpendPoint>();

        if (mode == DashboardPeriodMode.ThisWeek)
        {
            for (var d = periodStart; d <= periodEnd; d = d.AddDays(1))
            {
                grouped.TryGetValue(d, out var amt);
                points.Add(new DailySpendPoint(
                    d,
                    d.ToString("ddd", CultureInfo.InvariantCulture),
                    amt,
                    d.ToString("ddd, MMM d", CultureInfo.InvariantCulture)));
            }
            return points;
        }

        if (mode == DashboardPeriodMode.ThisYear)
        {
            // 3 buckets per month (days 1-10, 11-20, 21-end) -> 36 crisp vertical bars labeled Jan..Dec
            for (var m = 1; m <= 12; m++)
            {
                var monthStart = new DateOnly(periodStart.Year, m, 1);
                var daysInMonth = DateTime.DaysInMonth(periodStart.Year, m);
                var ranges = new[]
                {
                    (Start: 1, End: 10, ShowLabel: true),
                    (Start: 11, End: 20, ShowLabel: false),
                    (Start: 21, End: daysInMonth, ShowLabel: false)
                };

                foreach (var r in ranges)
                {
                    var bStart = new DateOnly(periodStart.Year, m, r.Start);
                    var bEnd = new DateOnly(periodStart.Year, m, r.End);
                    var amt = expenseList
                        .Where(e => e.Date >= bStart && e.Date <= bEnd)
                        .Sum(e => e.Amount);

                    var label = r.ShowLabel ? monthStart.ToString("MMM", CultureInfo.InvariantCulture) : string.Empty;
                    var tip = $"{bStart:MMM d}–{bEnd:d, yyyy}";
                    points.Add(new DailySpendPoint(bStart, label, amt, tip));
                }
            }
            return points;
        }

        // Monthly view: one bar per day in the month so the Overview timeline spans the entire month cleanly.
        var totalDays = periodEnd.Day;
        for (var d = periodStart; d <= periodEnd; d = d.AddDays(1))
        {
            grouped.TryGetValue(d, out var amt);
            var showAxisLabel = d.Day == 1 || d.Day % 5 == 0 || d.Day == totalDays;
            var label = showAxisLabel ? d.Day.ToString(CultureInfo.InvariantCulture) : string.Empty;
            points.Add(new DailySpendPoint(
                d,
                label,
                amt,
                d.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)));
        }

        return points;
    }
}
