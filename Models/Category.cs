using System.ComponentModel.DataAnnotations;

namespace ExPerT.Models;

public class Category
{
    public int Id { get; set; }

    public int UserId { get; set; }

    [Required, MaxLength(50)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(16)]
    public string ColorHex { get; set; } = "#5C3A28";

    [Required, MaxLength(32)]
    public string Icon { get; set; } = "tag";

    public BudgetPeriod BudgetPeriod { get; set; } = BudgetPeriod.None;

    public decimal? BudgetLimit { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Guid SyncId { get; set; } = Guid.NewGuid();
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public bool IsDeleted { get; set; }
    public SyncState SyncState { get; set; } = SyncState.PendingUpsert;

    public User User { get; set; } = null!;
    public ICollection<Expense> Expenses { get; set; } = new List<Expense>();
}
