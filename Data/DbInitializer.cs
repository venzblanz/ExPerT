using ExPerT.Models;
using Microsoft.EntityFrameworkCore;

namespace ExPerT.Data;

public static class DbInitializer
{
    public static async Task InitializeAsync(IDbContextFactory<AppDbContext> dbFactory)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();
        await EnsureSyncSchemaAsync(db);
    }

    private static async Task EnsureSyncSchemaAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "SyncMetadata" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_SyncMetadata" PRIMARY KEY AUTOINCREMENT,
                "LastPullAtUtc" TEXT NULL,
                "LastSuccessfulSyncAtUtc" TEXT NULL,
                "LastSyncError" TEXT NULL
            );
            """);

        var upgradedColumns = false;
        foreach (var table in new[] { "Users", "Categories", "Expenses" })
        {
            var existingCols = await GetTableColumnsAsync(db, table);
            if (!existingCols.Contains("SyncId"))
            {
                await ExecuteNonQueryAsync(db,
                    $"ALTER TABLE \"{table}\" ADD COLUMN \"SyncId\" TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';");
                upgradedColumns = true;
            }
            if (!existingCols.Contains("UpdatedAtUtc"))
            {
                await ExecuteNonQueryAsync(db,
                    $"ALTER TABLE \"{table}\" ADD COLUMN \"UpdatedAtUtc\" TEXT NOT NULL DEFAULT '2026-01-01 00:00:00';");
                await ExecuteNonQueryAsync(db,
                    $"UPDATE \"{table}\" SET \"UpdatedAtUtc\" = COALESCE(\"CreatedAt\", '2026-01-01 00:00:00');");
            }
            if (!existingCols.Contains("IsDeleted"))
            {
                await ExecuteNonQueryAsync(db,
                    $"ALTER TABLE \"{table}\" ADD COLUMN \"IsDeleted\" INTEGER NOT NULL DEFAULT 0;");
            }
            if (!existingCols.Contains("SyncState"))
            {
                await ExecuteNonQueryAsync(db,
                    $"ALTER TABLE \"{table}\" ADD COLUMN \"SyncState\" INTEGER NOT NULL DEFAULT 0;");
            }
        }

        if (upgradedColumns)
        {
            var usersToFix = await db.Users.IgnoreQueryFilters().Where(u => u.SyncId == Guid.Empty).ToListAsync();
            foreach (var u in usersToFix)
            {
                u.SyncId = Guid.NewGuid();
            }

            var catsToFix = await db.Categories.IgnoreQueryFilters().Where(c => c.SyncId == Guid.Empty).ToListAsync();
            foreach (var c in catsToFix)
            {
                c.SyncId = Guid.NewGuid();
            }

            var expsToFix = await db.Expenses.IgnoreQueryFilters().Where(e => e.SyncId == Guid.Empty).ToListAsync();
            foreach (var e in expsToFix)
            {
                e.SyncId = Guid.NewGuid();
            }

            if (usersToFix.Count > 0 || catsToFix.Count > 0 || expsToFix.Count > 0)
            {
                await db.SaveChangesAsync();
            }
        }

        // Upgrade unfiltered category name index from pre-sync DBs to filtered (WHERE IsDeleted = 0)
        var catIndexSql = await GetIndexSqlAsync(db, "IX_Categories_UserId_Name");
        if (!string.IsNullOrEmpty(catIndexSql) && !catIndexSql.Contains("WHERE", StringComparison.OrdinalIgnoreCase))
        {
            await db.Database.ExecuteSqlRawAsync("DROP INDEX IF EXISTS \"IX_Categories_UserId_Name\";");
            await db.Database.ExecuteSqlRawAsync(
                "CREATE UNIQUE INDEX \"IX_Categories_UserId_Name\" ON \"Categories\" (\"UserId\", \"Name\") WHERE \"IsDeleted\" = 0;");
        }

        await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Users_SyncId\" ON \"Users\" (\"SyncId\");");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Users_SyncState\" ON \"Users\" (\"SyncState\");");
        await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Categories_SyncId\" ON \"Categories\" (\"SyncId\");");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Categories_SyncState\" ON \"Categories\" (\"SyncState\");");
        await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Expenses_SyncId\" ON \"Expenses\" (\"SyncId\");");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Expenses_SyncState\" ON \"Expenses\" (\"SyncState\");");

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "CalendarEvents" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_CalendarEvents" PRIMARY KEY AUTOINCREMENT,
                "UserId" INTEGER NOT NULL,
                "Title" TEXT NOT NULL,
                "EventDate" TEXT NOT NULL,
                "EventType" TEXT NOT NULL DEFAULT 'Bill',
                "Amount" TEXT NULL,
                "CategoryId" INTEGER NULL,
                "Notes" TEXT NULL,
                "IsCompleted" INTEGER NOT NULL DEFAULT 0,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "FK_CalendarEvents_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_CalendarEvents_Categories_CategoryId" FOREIGN KEY ("CategoryId") REFERENCES "Categories" ("Id") ON DELETE SET NULL
            );
            """);
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_CalendarEvents_UserId_EventDate\" ON \"CalendarEvents\" (\"UserId\", \"EventDate\");");

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "UserFeedbacks" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_UserFeedbacks" PRIMARY KEY AUTOINCREMENT,
                "UserId" INTEGER NOT NULL,
                "Rating" INTEGER NOT NULL,
                "Topic" TEXT NOT NULL DEFAULT 'Overall',
                "Comment" TEXT NULL,
                "CreatedAtUtc" TEXT NOT NULL,
                CONSTRAINT "FK_UserFeedbacks_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
            );
            """);
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_UserFeedbacks_UserId_CreatedAtUtc\" ON \"UserFeedbacks\" (\"UserId\", \"CreatedAtUtc\");");
    }

    private static async Task ExecuteNonQueryAsync(AppDbContext db, string sql)
    {
        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await conn.OpenAsync();
        }
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            await cmd.ExecuteNonQueryAsync();
        }
        finally
        {
            if (shouldClose)
            {
                await conn.CloseAsync();
            }
        }
    }

    private static async Task<HashSet<string>> GetTableColumnsAsync(AppDbContext db, string tableName)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await conn.OpenAsync();
        }
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{tableName}\");";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                cols.Add(reader.GetString(1));
            }
        }
        finally
        {
            if (shouldClose)
            {
                await conn.CloseAsync();
            }
        }
        return cols;
    }

    private static async Task<string?> GetIndexSqlAsync(AppDbContext db, string indexName)
    {
        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await conn.OpenAsync();
        }
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = @name;";
            var p = cmd.CreateParameter();
            p.ParameterName = "@name";
            p.Value = indexName;
            cmd.Parameters.Add(p);
            var scalar = await cmd.ExecuteScalarAsync();
            return scalar as string;
        }
        finally
        {
            if (shouldClose)
            {
                await conn.CloseAsync();
            }
        }
    }

    public static List<Category> CreateStarterCategories(int userId) =>
    [
        new()
        {
            UserId = userId,
            Name = "Subscriptions",
            ColorHex = "#5C3A28",
            Icon = "tag",
            BudgetPeriod = BudgetPeriod.Monthly,
            BudgetLimit = 30.00m
        },
        new()
        {
            UserId = userId,
            Name = "Groceries",
            ColorHex = "#467353",
            Icon = "cart",
            BudgetPeriod = BudgetPeriod.Monthly,
            BudgetLimit = 450.00m
        },
        new()
        {
            UserId = userId,
            Name = "Dining Out",
            ColorHex = "#A66D46",
            Icon = "utensils",
            BudgetPeriod = BudgetPeriod.Monthly,
            BudgetLimit = 200.00m
        },
        new()
        {
            UserId = userId,
            Name = "Transport",
            ColorHex = "#4F6D7A",
            Icon = "car",
            BudgetPeriod = BudgetPeriod.Weekly,
            BudgetLimit = 55.00m
        },
        new()
        {
            UserId = userId,
            Name = "Utilities & Bills",
            ColorHex = "#B5691D",
            Icon = "bolt",
            BudgetPeriod = BudgetPeriod.Monthly,
            BudgetLimit = 180.00m
        },
        new()
        {
            UserId = userId,
            Name = "Leisure & Media",
            ColorHex = "#6B5B7B",
            Icon = "film",
            BudgetPeriod = BudgetPeriod.Monthly,
            BudgetLimit = 80.00m
        }
    ];

    public static List<Expense> CreateSampleExpenses(int userId, IReadOnlyList<Category> categories, DateOnly today)
    {
        if (categories.Count == 0)
        {
            return [];
        }

        Category FindOrFirst(string preferredName) =>
            categories.FirstOrDefault(c => c.Name.Contains(preferredName, StringComparison.OrdinalIgnoreCase))
            ?? categories[0];

        var subscriptions = FindOrFirst("Subscriptions");
        var groceries = FindOrFirst("Groceries");
        var dining = FindOrFirst("Dining");
        var transport = FindOrFirst("Transport");
        var utilities = FindOrFirst("Utilities");
        var leisure = FindOrFirst("Leisure");

        // Clamp sample dates inside the active month/week so dashboards and warnings show meaningful state immediately.
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var weekStart = Services.BudgetCalculator.GetWeekRange(today).Start;
        DateOnly SafeInMonth(int daysBack)
        {
            var d = today.AddDays(-daysBack);
            return d < monthStart ? monthStart : d;
        }
        DateOnly SafeInWeek(int daysBack)
        {
            var d = today.AddDays(-daysBack);
            return d < weekStart ? weekStart : d;
        }

        return
        [
            new() { UserId = userId, CategoryId = subscriptions.Id, Title = "Streaming Service", Amount = 15.99m, Date = today, Notes = "Monthly video plan" },
            new() { UserId = userId, CategoryId = subscriptions.Id, Title = "Cloud Storage Plan", Amount = 9.99m, Date = SafeInMonth(1), Notes = "Backup & sync" },
            new() { UserId = userId, CategoryId = subscriptions.Id, Title = "Music Subscription", Amount = 10.99m, Date = SafeInMonth(2), Notes = "Intentional monthly over-budget sample" },
            new() { UserId = userId, CategoryId = groceries.Id, Title = "Weekly Fresh Market Run", Amount = 128.60m, Date = SafeInMonth(2), Notes = "Produce, milk, pantry staples" },
            new() { UserId = userId, CategoryId = groceries.Id, Title = "Bakery & Pantry Restock", Amount = 86.20m, Date = SafeInMonth(9), Notes = "Bread, olive oil, spices" },
            new() { UserId = userId, CategoryId = dining.Id, Title = "Bistro Ramen Dinner", Amount = 54.00m, Date = SafeInMonth(3), Notes = "Dinner with friends" },
            new() { UserId = userId, CategoryId = dining.Id, Title = "Weekend Brunch", Amount = 68.50m, Date = SafeInMonth(6), Notes = "Brunch with friends" },
            new() { UserId = userId, CategoryId = dining.Id, Title = "Sushi Takeout", Amount = 49.00m, Date = SafeInMonth(11), Notes = "Near monthly limit sample" },
            new() { UserId = userId, CategoryId = transport.Id, Title = "Fuel & Transit Pass", Amount = 32.50m, Date = today, Notes = "Weekly commute reload" },
            new() { UserId = userId, CategoryId = transport.Id, Title = "Evening Rideshare", Amount = 16.50m, Date = SafeInWeek(1), Notes = "Near weekly limit sample" },
            new() { UserId = userId, CategoryId = utilities.Id, Title = "Fiber Internet Bill", Amount = 65.00m, Date = SafeInMonth(5), Notes = "Monthly autopay" },
            new() { UserId = userId, CategoryId = utilities.Id, Title = "Electric & Water", Amount = 94.30m, Date = SafeInMonth(12), Notes = "Utility statement" },
            new() { UserId = userId, CategoryId = leisure.Id, Title = "Indie Cinema Tickets", Amount = 32.00m, Date = SafeInMonth(7), Notes = "Evening screening" }
        ];
    }
}
