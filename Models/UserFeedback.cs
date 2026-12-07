using System.ComponentModel.DataAnnotations;

namespace ExPerT.Models;

public class UserFeedback
{
    public int Id { get; set; }

    public int UserId { get; set; }

    [Range(1, 5)]
    public int Rating { get; set; }

    [Required, MaxLength(40)]
    public string Topic { get; set; } = "Overall";

    [MaxLength(1000)]
    public string? Comment { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
}

public sealed record UserRatingSummary(
    int? LatestRating,
    DateTime? LastRatedAtUtc,
    int TotalSubmissions);
