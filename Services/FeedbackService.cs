using ExPerT.Data;
using ExPerT.Models;
using Microsoft.EntityFrameworkCore;

namespace ExPerT.Services;

public sealed class FeedbackService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<UserRatingSummary> GetUserRatingSummaryAsync(int userId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var latest = await db.UserFeedbacks
            .AsNoTracking()
            .Where(f => f.UserId == userId)
            .OrderByDescending(f => f.CreatedAtUtc)
            .ThenByDescending(f => f.Id)
            .Select(f => new { f.Rating, f.CreatedAtUtc })
            .FirstOrDefaultAsync();

        var count = await db.UserFeedbacks
            .AsNoTracking()
            .CountAsync(f => f.UserId == userId);

        return new UserRatingSummary(latest?.Rating, latest?.CreatedAtUtc, count);
    }

    public async Task<(bool Success, string? Error)> SubmitFeedbackAsync(int userId, int rating, string topic, string? comment)
    {
        if (rating is < 1 or > 5)
        {
            return (false, "Please select a rating from 1 to 5 stars.");
        }

        await using var db = await dbFactory.CreateDbContextAsync();

        var entity = new UserFeedback
        {
            UserId = userId,
            Rating = rating,
            Topic = string.IsNullOrWhiteSpace(topic) ? "Overall" : topic.Trim(),
            Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
            CreatedAtUtc = DateTime.UtcNow
        };

        db.UserFeedbacks.Add(entity);
        await db.SaveChangesAsync();

        return (true, null);
    }
}
