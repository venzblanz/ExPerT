using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace ExPerT.Models;

public enum BudgetStatusLevel
{
    None = 0,
    OnTrack = 1,
    NearLimit = 2,
    OverBudget = 3
}

public enum DashboardPeriodMode
{
    ThisMonth = 0,
    ThisWeek = 1,
    CustomMonth = 2,
    ThisYear = 3
}

public enum ExpenseSortOrder
{
    DateDesc = 0,
    DateAsc = 1,
    AmountDesc = 2,
    AmountAsc = 3
}

public enum DateFilterPreset
{
    AllTime = 0,
    ThisMonth = 1,
    LastMonth = 2,
    ThisWeek = 3,
    Custom = 4
}

public sealed record CategoryBudgetStatus(
    int CategoryId,
    string CategoryName,
    string ColorHex,
    string Icon,
    BudgetPeriod Period,
    decimal? Limit,
    decimal Spent,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    BudgetStatusLevel Level)
{
    public bool HasBudget => Period != BudgetPeriod.None && Limit is > 0;
    public decimal Remaining => HasBudget ? Math.Max(0, Limit!.Value - Spent) : 0;
    public decimal OverAmount => HasBudget ? Math.Max(0, Spent - Limit!.Value) : 0;
    public double PercentageUsed => HasBudget && Limit!.Value > 0
        ? (double)Math.Round(Spent / Limit.Value * 100m, 1)
        : 0;
    public bool IsOverBudget => Level == BudgetStatusLevel.OverBudget;
    public bool IsNearLimit => Level == BudgetStatusLevel.NearLimit;
}

public sealed class CategoryInput
{
    [Required(ErrorMessage = "Category name is required.")]
    [StringLength(50, MinimumLength = 1, ErrorMessage = "Name must be between 1 and 50 characters.")]
    public string Name { get; set; } = string.Empty;

    [Required]
    public string ColorHex { get; set; } = "#5C3A28";

    [Required]
    public string Icon { get; set; } = "tag";

    public BudgetPeriod BudgetPeriod { get; set; } = BudgetPeriod.None;

    [Range(0.01, 999999999.99, ErrorMessage = "Budget limit must be greater than zero.")]
    public decimal? BudgetLimit { get; set; }
}

public sealed record CategoryListItem(
    int Id,
    string Name,
    string ColorHex,
    string Icon,
    BudgetPeriod BudgetPeriod,
    decimal? BudgetLimit,
    int TotalExpenseCount,
    decimal TotalAllTimeSpent,
    CategoryBudgetStatus ActiveBudgetStatus);

public sealed class ExpenseInput
{
    public int? Id { get; set; }

    [Required(ErrorMessage = "Please enter an expense description.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Description must be 1–100 characters.")]
    public string Title { get; set; } = string.Empty;

    [Range(0.01, 999999999.99, ErrorMessage = "Amount must be at least 0.01.")]
    public decimal Amount { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Please select a category.")]
    public int CategoryId { get; set; }

    [Required]
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [StringLength(300, ErrorMessage = "Notes must be 300 characters or fewer.")]
    public string? Notes { get; set; }
}

public sealed record ExpenseListItem(
    int Id,
    int CategoryId,
    string CategoryName,
    string CategoryColorHex,
    string CategoryIcon,
    string Title,
    decimal Amount,
    DateOnly Date,
    string? Notes);

public sealed class ExpenseFilter
{
    public string Search { get; set; } = string.Empty;
    public int? CategoryId { get; set; }
    public DateFilterPreset DatePreset { get; set; } = DateFilterPreset.ThisMonth;
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public ExpenseSortOrder SortOrder { get; set; } = ExpenseSortOrder.DateDesc;
}

public sealed record CategorySummaryItem(
    int CategoryId,
    string CategoryName,
    string ColorHex,
    string Icon,
    decimal PeriodSpent,
    int ExpenseCount,
    double SharePercentage,
    CategoryBudgetStatus ActiveBudgetStatus);

public sealed record DailySpendPoint(
    DateOnly Date,
    string Label,
    decimal Amount,
    string? TooltipLabel = null);

public sealed record FrequentExpenseTemplate(
    string Title,
    decimal Amount,
    int CategoryId,
    string CategoryName,
    string CategoryColorHex,
    string CategoryIcon,
    int UseCount);

public sealed record DashboardSummary(
    string PeriodLabel,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal PeriodTotalSpent,
    decimal PreviousPeriodTotalSpent,
    int PeriodExpenseCount,
    decimal ThisWeekTotalSpent,
    int ThisWeekExpenseCount,
    decimal AverageExpense,
    int BudgetedCategoryCount,
    int OverBudgetCount,
    int NearLimitCount,
    decimal TotalBudgetLimit,
    decimal TotalBudgetWindowSpent,
    IReadOnlyList<CategoryBudgetStatus> ActiveAlerts,
    IReadOnlyList<CategorySummaryItem> CategoryBreakdown,
    IReadOnlyList<ExpenseListItem> RecentExpenses,
    IReadOnlyList<DailySpendPoint> DailySpend,
    int TotalAllTimeExpenses,
    IReadOnlyList<FrequentExpenseTemplate> FrequentExpenses);

public sealed record CurrencyOption(string Code, string Symbol, string Label);

public sealed record SwatchOption(string Hex, string Name);

public sealed record IconOption(string Key, string Label);

public static class CurrencyHelper
{
    public static readonly IReadOnlyList<CurrencyOption> Options =
    [
        new("USD", "$", "USD ($) — US Dollar"),
        new("PHP", "₱", "PHP (₱) — Philippine Peso"),
        new("EUR", "€", "EUR (€) — Euro"),
        new("GBP", "£", "GBP (£) — British Pound"),
        new("JPY", "¥", "JPY (¥) — Japanese Yen"),
        new("CAD", "C$", "CAD (C$) — Canadian Dollar"),
        new("AUD", "A$", "AUD (A$) — Australian Dollar")
    ];

    public static string GetSymbol(string? currencyCode)
    {
        var match = Options.FirstOrDefault(o =>
            string.Equals(o.Code, currencyCode, StringComparison.OrdinalIgnoreCase));
        return match?.Symbol ?? "$";
    }

    public static string Format(decimal amount, string? currencyCode)
    {
        var symbol = GetSymbol(currencyCode);
        var decimals = string.Equals(currencyCode, "JPY", StringComparison.OrdinalIgnoreCase) ? 0 : 2;
        var formatted = Math.Abs(amount).ToString($"N{decimals}", CultureInfo.InvariantCulture);
        return amount < 0 ? $"-{symbol}{formatted}" : $"{symbol}{formatted}";
    }
}

public static class CategoryCatalog
{
    public static readonly IReadOnlyList<SwatchOption> Swatches =
    [
        new("#5C3A28", "Dark Brown"),
        new("#A66D46", "Warm Tan"),
        new("#467353", "Forest Sage"),
        new("#B5691D", "Toasted Amber"),
        new("#B43C32", "Cherry Red"),
        new("#6B5B7B", "Plum"),
        new("#4F6D7A", "Slate Blue"),
        new("#8F5E38", "Sienna"),
        new("#9E5A63", "Dusty Rose"),
        new("#7C8450", "Olive Green")
    ];

    public static readonly IReadOnlyList<IconOption> Icons =
    [
        new("coffee", "Beverages"),
        new("cart", "Groceries"),
        new("utensils", "Dining"),
        new("car", "Transport"),
        new("home", "Housing"),
        new("bolt", "Utilities"),
        new("film", "Leisure"),
        new("heart", "Health"),
        new("bag", "Shopping"),
        new("book", "Learning"),
        new("plane", "Travel"),
        new("tag", "General")
    ];
}
