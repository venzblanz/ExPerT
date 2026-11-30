namespace ExPerT.Services;

public static class SyncCliRunner
{
    public static async Task<int> ExecuteAsync(IServiceProvider services, string[] args)
    {
        var syncService = services.GetRequiredService<SupabaseSyncService>();
        var isStatusOnly = args.Any(a =>
            string.Equals(a, "--status", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "-s", StringComparison.OrdinalIgnoreCase));

        if (isStatusOnly)
        {
            var status = await syncService.GetStatusAsync();
            Console.WriteLine();
            Console.WriteLine("=== ExPerT Sync Status ===");
            Console.WriteLine($"Mode:        {(status.IsConfigured ? $"Local-First SQLite + Supabase ({status.SupabaseUrl})" : "Local-Only SQLite (Supabase not configured)")}");
            Console.WriteLine($"Users:       {status.Users.Synced} synced | {status.Users.PendingUpsert} pending upsert | {status.Users.PendingDelete} pending delete");
            Console.WriteLine($"Categories:  {status.Categories.Synced} synced | {status.Categories.PendingUpsert} pending upsert | {status.Categories.PendingDelete} pending delete");
            Console.WriteLine($"Expenses:    {status.Expenses.Synced} synced | {status.Expenses.PendingUpsert} pending upsert | {status.Expenses.PendingDelete} pending delete");
            Console.WriteLine($"Last Sync:   {(status.LastSuccessfulSyncAtUtc.HasValue ? $"{status.LastSuccessfulSyncAtUtc.Value:u}" : "Never")}");
            if (!string.IsNullOrWhiteSpace(status.LastSyncError))
            {
                Console.WriteLine($"Last Error:  {status.LastSyncError}");
            }
            Console.WriteLine();
            return 0;
        }

        if (!syncService.IsConfigured)
        {
            Console.WriteLine();
            Console.WriteLine("Supabase is not configured yet.");
            Console.WriteLine("Add your Supabase URL and ApiKey to appsettings.Development.json (or via `dotnet user-secrets`) and run `dotnet run -- sync` again.");
            Console.WriteLine();
            return 1;
        }

        Console.WriteLine("Syncing local SQLite (expert.db) with Supabase...");
        var result = await syncService.SyncAllAsync();
        if (!result.Success)
        {
            Console.Error.WriteLine($"Sync failed: {result.ErrorMessage}");
            return 1;
        }

        Console.WriteLine($"Sync complete!");
        Console.WriteLine($"  Pushed: {result.PushedUsers} users, {result.PushedCategories} categories, {result.PushedExpenses} expenses");
        Console.WriteLine($"  Pulled: {result.PulledUsers} users, {result.PulledCategories} categories, {result.PulledExpenses} expenses");
        return 0;
    }
}
