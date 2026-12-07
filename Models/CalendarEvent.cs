using System.ComponentModel.DataAnnotations;

namespace ExPerT.Models;

public class CalendarEvent
{
    public int Id { get; set; }

    public int UserId { get; set; }

    [Required, MaxLength(100)]
    public string Title { get; set; } = string.Empty;

    public DateOnly EventDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Required, MaxLength(32)]
    public string EventType { get; set; } = "Bill";

    public decimal? Amount { get; set; }

    public int? CategoryId { get; set; }

    [MaxLength(300)]
    public string? Notes { get; set; }

    public bool IsCompleted { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public Category? Category { get; set; }
}

public sealed class CalendarEventInput
{
    public int? Id { get; set; }

    [Required(ErrorMessage = "Please enter an event title.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Title must be between 1 and 100 characters.")]
    public string Title { get; set; } = string.Empty;

    [Required]
    public DateOnly EventDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Required]
    public string EventType { get; set; } = "Bill";

    [Range(0.01, 999999999.99, ErrorMessage = "Amount must be greater than zero.")]
    public decimal? Amount { get; set; }

    public int? CategoryId { get; set; }

    [StringLength(300, ErrorMessage = "Notes must be 300 characters or fewer.")]
    public string? Notes { get; set; }

    public bool IsCompleted { get; set; }
}

public sealed record CalendarEventItem(
    int Id,
    string Title,
    DateOnly EventDate,
    string EventType,
    decimal? Amount,
    int? CategoryId,
    string? CategoryName,
    string? CategoryColorHex,
    string? Notes,
    bool IsCompleted);

public static class CalendarEventCatalog
{
    public static readonly IReadOnlyList<(string Key, string Label, string ColorHex)> Types =
    [
        ("Bill", "Bill due", "#B43C32"),
        ("Subscription", "Subscription", "#B5691D"),
        ("Payday", "Payday", "#467353"),
        ("Goal", "Savings goal", "#4F6D7A"),
        ("Reminder", "Reminder", "#7A4F34")
    ];

    public static string GetLabel(string? type) =>
        Types.FirstOrDefault(t => string.Equals(t.Key, type, StringComparison.OrdinalIgnoreCase)).Label ?? "Reminder";

    public static string GetColor(string? type) =>
        Types.FirstOrDefault(t => string.Equals(t.Key, type, StringComparison.OrdinalIgnoreCase)).ColorHex ?? "#7A4F34";
}
