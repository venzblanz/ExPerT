using ExPerT.Components;
using ExPerT.Data;
using ExPerT.Models;
using ExPerT.Options;
using ExPerT.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var isSyncCli = args.Length > 0 && string.Equals(args[0], "sync", StringComparison.OrdinalIgnoreCase);

var builder = WebApplication.CreateBuilder(args);
if (isSyncCli)
{
    builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Error);
    builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
    builder.Logging.AddFilter("System.Net.Http", LogLevel.Warning);
}

var dbPath = Path.Combine(builder.Environment.ContentRootPath, "expert.db");

builder.Services.Configure<SupabaseOptions>(
    builder.Configuration.GetSection(SupabaseOptions.SectionName));
builder.Services.AddHttpClient("Supabase");

builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlite($"Data Source={dbPath}"));

builder.Services.AddSingleton<SupabaseSyncService>();
if (!isSyncCli)
{
    builder.Services.AddHostedService<SupabaseBackgroundSyncService>();
}

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "ExPerT.Auth";
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
    });

builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

// Trust reverse-proxy headers (Render / Cloudflare may add multiple proxy hops)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = null;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<CategoryService>();
builder.Services.AddScoped<ExpenseService>();
builder.Services.AddScoped<CalendarEventService>();
builder.Services.AddScoped<FeedbackService>();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
    await DbInitializer.InitializeAsync(dbFactory);
}

if (isSyncCli)
{
    Environment.ExitCode = await SyncCliRunner.ExecuteAsync(app.Services, args);
    return;
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PORT")))
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapGet("/healthz", () => Results.Ok("ok")).AllowAnonymous();

app.MapPost("/auth/logout", async (HttpContext httpContext) =>
{
    await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
});

app.MapGet("/api/expenses/export", async (
    HttpContext httpContext,
    ExpenseService expenseService,
    [FromQuery] string? search,
    [FromQuery] int? categoryId,
    [FromQuery] DateFilterPreset? preset,
    [FromQuery] DateOnly? startDate,
    [FromQuery] DateOnly? endDate,
    [FromQuery] ExpenseSortOrder? sort) =>
{
    var userId = UserSessionHelper.GetUserId(httpContext.User);
    if (!userId.HasValue)
    {
        return Results.Unauthorized();
    }

    var filter = new ExpenseFilter
    {
        Search = search ?? string.Empty,
        CategoryId = categoryId,
        DatePreset = preset ?? DateFilterPreset.AllTime,
        StartDate = startDate,
        EndDate = endDate,
        SortOrder = sort ?? ExpenseSortOrder.DateDesc
    };

    var csvBytes = await expenseService.GenerateCsvAsync(userId.Value, filter);
    var fileName = $"expert-expenses-{DateOnly.FromDateTime(DateTime.Today):yyyy-MM-dd}.csv";
    return Results.File(csvBytes, "text/csv; charset=utf-8", fileName);
}).RequireAuthorization();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
