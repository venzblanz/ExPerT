using System.ComponentModel.DataAnnotations;

namespace ExPerT.Models;

public class Expense
{
    public int Id { get; set; }

    public int UserId { get; set; }

    public int CategoryId { get; set; }

    [Required, MaxLength(100)]
    public string Title { get; set; } = string.Empty;

    [Range(0.01, 999999999.99)]
    public decimal Amount { get; set; }

    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [MaxLength(300)]
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Guid SyncId { get; set; } = Guid.NewGuid();
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public bool IsDeleted { get; set; }
    public SyncState SyncState { get; set; } = SyncState.PendingUpsert;

    public User User { get; set; } = null!;
    public Category Category { get; set; } = null!;
}
