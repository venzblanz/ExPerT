using ExPerT.Models;

namespace ExPerT.Services;

public static class BudgetCalculator
{
    public const decimal NearLimitThresholdRatio = 0.80m;

    public static (DateOnly Start, DateOnly End) GetWeekRange(DateOnly referenceDate)
    {
        var daysSinceMonday = ((int)referenceDate.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        var start = referenceDate.AddDays(-daysSinceMonday);
        return (start, start.AddDays(6));
    }

    public static (DateOnly Start, DateOnly End) GetMonthRange(int year, int month)
    {
        var start = new DateOnly(year, month, 1);
        return (start, start.AddMonths(1).AddDays(-1));
    }

    public static (DateOnly Start, DateOnly End) GetPeriodRange(BudgetPeriod period, DateOnly referenceDate) =>
        period switch
        {
            BudgetPeriod.Weekly => GetWeekRange(referenceDate),
            _ => GetMonthRange(referenceDate.Year, referenceDate.Month)
        };

    public static BudgetStatusLevel GetLevel(BudgetPeriod period, decimal? limit, decimal spent)
    {
        if (period == BudgetPeriod.None || limit is null || limit <= 0)
        {
            return BudgetStatusLevel.None;
        }

        if (spent > limit.Value)
        {
            return BudgetStatusLevel.OverBudget;
        }

        if (spent >= limit.Value * NearLimitThresholdRatio)
        {
            return BudgetStatusLevel.NearLimit;
        }

        return BudgetStatusLevel.OnTrack;
    }

    public static CategoryBudgetStatus BuildStatus(
        Category category,
        decimal spent,
        DateOnly referenceDate)
    {
        var (start, end) = GetPeriodRange(category.BudgetPeriod, referenceDate);
        var effectiveLimit = category.BudgetPeriod == BudgetPeriod.None ? null : category.BudgetLimit;
        var level = GetLevel(category.BudgetPeriod, effectiveLimit, spent);

        return new CategoryBudgetStatus(
            category.Id,
            category.Name,
            category.ColorHex,
            category.Icon,
            category.BudgetPeriod,
            effectiveLimit,
            spent,
            start,
            end,
            level);
    }

    public static string FormatPeriodWindow(CategoryBudgetStatus status) =>
        status.Period switch
        {
            BudgetPeriod.Weekly => $"Weekly ({status.PeriodStart:MMM d} – {status.PeriodEnd:MMM d})",
            BudgetPeriod.Monthly => $"Monthly ({status.PeriodStart:MMM yyyy})",
            _ => "No budget limit"
        };
}
