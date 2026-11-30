using ExPerT.Data;
using ExPerT.Models;
using Microsoft.EntityFrameworkCore;

namespace ExPerT.Services;

public sealed record ServiceResult(bool Success, string? ErrorMessage = null);

public class CategoryService(IDbContextFactory<AppDbContext> dbFactory, SupabaseSyncService? syncService = null)
{
    public async Task<IReadOnlyList<CategoryListItem>> GetCategoriesWithStatusAsync(int userId, DateOnly? referenceDate = null)
    {
        var today = referenceDate ?? DateOnly.FromDateTime(DateTime.Today);
        await using var db = await dbFactory.CreateDbContextAsync();

        var categories = await db.Categories
            .AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.Name)
            .ToListAsync();

        var expenses = await db.Expenses
            .AsNoTracking()
            .Where(e => e.UserId == userId)
            .Select(e => new { e.CategoryId, e.Amount, e.Date })
            .ToListAsync();

        var (weekStart, weekEnd) = BudgetCalculator.GetWeekRange(today);
        var (monthStart, monthEnd) = BudgetCalculator.GetMonthRange(today.Year, today.Month);

        var result = new List<CategoryListItem>(categories.Count);
        foreach (var cat in categories)
        {
            var catExpenses = expenses.Where(e => e.CategoryId == cat.Id).ToList();
            var totalCount = catExpenses.Count;
            var totalAllTime = catExpenses.Sum(e => e.Amount);

            var periodSpent = cat.BudgetPeriod == BudgetPeriod.Weekly
                ? catExpenses.Where(e => e.Date >= weekStart && e.Date <= weekEnd).Sum(e => e.Amount)
                : catExpenses.Where(e => e.Date >= monthStart && e.Date <= monthEnd).Sum(e => e.Amount);

            var status = BudgetCalculator.BuildStatus(cat, periodSpent, today);

            result.Add(new CategoryListItem(
                cat.Id,
                cat.Name,
                cat.ColorHex,
                cat.Icon,
                cat.BudgetPeriod,
                cat.BudgetLimit,
                totalCount,
                totalAllTime,
                status));
        }

        return result;
    }

    public async Task<ServiceResult> CreateCategoryAsync(int userId, CategoryInput input)
    {
        var trimmedName = input.Name.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return new ServiceResult(false, "Category name is required.");
        }

        if (input.BudgetPeriod != BudgetPeriod.None && (input.BudgetLimit is null || input.BudgetLimit <= 0))
        {
            return new ServiceResult(false, "Please enter a positive budget limit.");
        }

        await using var db = await dbFactory.CreateDbContextAsync();

        var duplicate = await db.Categories
            .AnyAsync(c => c.UserId == userId && c.Name.ToLower() == trimmedName.ToLower());
        if (duplicate)
        {
            return new ServiceResult(false, $"You already have a category named \"{trimmedName}\".");
        }

        var now = DateTime.UtcNow;
        var category = new Category
        {
            UserId = userId,
            Name = trimmedName,
            ColorHex = string.IsNullOrWhiteSpace(input.ColorHex) ? "#5C3A28" : input.ColorHex.Trim(),
            Icon = string.IsNullOrWhiteSpace(input.Icon) ? "tag" : input.Icon.Trim(),
            BudgetPeriod = input.BudgetPeriod,
            BudgetLimit = input.BudgetPeriod == BudgetPeriod.None ? null : input.BudgetLimit,
            CreatedAt = now,
            UpdatedAtUtc = now,
            SyncId = Guid.NewGuid(),
            SyncState = SyncState.PendingUpsert
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync();

        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return new ServiceResult(true);
    }

    public async Task<ServiceResult> UpdateCategoryAsync(int userId, int categoryId, CategoryInput input)
    {
        var trimmedName = input.Name.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return new ServiceResult(false, "Category name is required.");
        }

        if (input.BudgetPeriod != BudgetPeriod.None && (input.BudgetLimit is null || input.BudgetLimit <= 0))
        {
            return new ServiceResult(false, "Please enter a positive budget limit.");
        }

        await using var db = await dbFactory.CreateDbContextAsync();

        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == categoryId && c.UserId == userId);
        if (category is null)
        {
            return new ServiceResult(false, "Category not found.");
        }

        var duplicate = await db.Categories
            .AnyAsync(c => c.UserId == userId && c.Id != categoryId && c.Name.ToLower() == trimmedName.ToLower());
        if (duplicate)
        {
            return new ServiceResult(false, $"Another category named \"{trimmedName}\" already exists.");
        }

        category.Name = trimmedName;
        category.ColorHex = string.IsNullOrWhiteSpace(input.ColorHex) ? category.ColorHex : input.ColorHex.Trim();
        category.Icon = string.IsNullOrWhiteSpace(input.Icon) ? category.Icon : input.Icon.Trim();
        category.BudgetPeriod = input.BudgetPeriod;
        category.BudgetLimit = input.BudgetPeriod == BudgetPeriod.None ? null : input.BudgetLimit;
        category.UpdatedAtUtc = DateTime.UtcNow;
        category.SyncState = SyncState.PendingUpsert;

        await db.SaveChangesAsync();

        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return new ServiceResult(true);
    }

    public async Task<ServiceResult> DeleteCategoryAsync(int userId, int categoryId, int? reassignToCategoryId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == categoryId && c.UserId == userId);
        if (category is null)
        {
            return new ServiceResult(false, "Category not found.");
        }

        var now = DateTime.UtcNow;
        var relatedExpenses = await db.Expenses
            .Where(e => e.UserId == userId && e.CategoryId == categoryId)
            .ToListAsync();

        if (relatedExpenses.Count > 0)
        {
            if (reassignToCategoryId.HasValue)
            {
                if (reassignToCategoryId.Value == categoryId)
                {
                    return new ServiceResult(false, "Cannot reassign expenses to the category being deleted.");
                }

                var targetExists = await db.Categories
                    .AnyAsync(c => c.Id == reassignToCategoryId.Value && c.UserId == userId);
                if (!targetExists)
                {
                    return new ServiceResult(false, "Replacement category not found.");
                }

                foreach (var expense in relatedExpenses)
                {
                    expense.CategoryId = reassignToCategoryId.Value;
                    expense.UpdatedAtUtc = now;
                    expense.SyncState = SyncState.PendingUpsert;
                }
            }
            else
            {
                foreach (var expense in relatedExpenses)
                {
                    expense.IsDeleted = true;
                    expense.UpdatedAtUtc = now;
                    expense.SyncState = SyncState.PendingDelete;
                }
            }
        }

        category.IsDeleted = true;
        category.UpdatedAtUtc = now;
        category.SyncState = SyncState.PendingDelete;
        await db.SaveChangesAsync();

        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return new ServiceResult(true);
    }
}
