using ExPerT.Data;
using ExPerT.Models;
using Microsoft.EntityFrameworkCore;

namespace ExPerT.Services;

public sealed class CalendarEventService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<IReadOnlyList<CalendarEventItem>> GetEventsForRangeAsync(int userId, DateOnly startDate, DateOnly endDate)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var events = await db.CalendarEvents
            .AsNoTracking()
            .Include(e => e.Category)
            .Where(e => e.UserId == userId && e.EventDate >= startDate && e.EventDate <= endDate)
            .OrderBy(e => e.EventDate)
            .ThenBy(e => e.IsCompleted)
            .ThenBy(e => e.Id)
            .ToListAsync();

        return events.Select(MapItem).ToList();
    }

    public async Task<IReadOnlyList<CalendarEventItem>> GetUpcomingEventsAsync(int userId, int daysAhead = 45, int limit = 6)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var horizon = today.AddDays(daysAhead);

        var events = await db.CalendarEvents
            .AsNoTracking()
            .Include(e => e.Category)
            .Where(e => e.UserId == userId && !e.IsCompleted && e.EventDate >= today && e.EventDate <= horizon)
            .OrderBy(e => e.EventDate)
            .ThenBy(e => e.Id)
            .Take(limit)
            .ToListAsync();

        return events.Select(MapItem).ToList();
    }

    public async Task<(bool Success, string? Error, CalendarEventItem? Event)> SaveEventAsync(int userId, CalendarEventInput input)
    {
        var title = input.Title.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            return (false, "Event title is required.", null);
        }

        if (input.Amount is <= 0)
        {
            return (false, "Amount must be greater than zero.", null);
        }

        await using var db = await dbFactory.CreateDbContextAsync();

        int? validCategoryId = null;
        if (input.CategoryId.HasValue && input.CategoryId.Value > 0)
        {
            var ownsCategory = await db.Categories.AnyAsync(c => c.Id == input.CategoryId.Value && c.UserId == userId);
            if (ownsCategory)
            {
                validCategoryId = input.CategoryId.Value;
            }
        }

        CalendarEvent entity;
        if (input.Id.HasValue)
        {
            var existing = await db.CalendarEvents
                .FirstOrDefaultAsync(e => e.Id == input.Id.Value && e.UserId == userId);

            if (existing is null)
            {
                return (false, "Event could not be found.", null);
            }

            entity = existing;
        }
        else
        {
            entity = new CalendarEvent
            {
                UserId = userId,
                CreatedAt = DateTime.UtcNow
            };
            db.CalendarEvents.Add(entity);
        }

        entity.Title = title;
        entity.EventDate = input.EventDate;
        entity.EventType = string.IsNullOrWhiteSpace(input.EventType) ? "Reminder" : input.EventType.Trim();
        entity.Amount = input.Amount.HasValue ? Math.Round(input.Amount.Value, 2) : null;
        entity.CategoryId = validCategoryId;
        entity.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        entity.IsCompleted = input.IsCompleted;

        await db.SaveChangesAsync();

        var saved = await db.CalendarEvents
            .AsNoTracking()
            .Include(e => e.Category)
            .FirstAsync(e => e.Id == entity.Id);

        return (true, null, MapItem(saved));
    }

    public async Task<bool> ToggleCompletedAsync(int userId, int eventId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var existing = await db.CalendarEvents
            .FirstOrDefaultAsync(e => e.Id == eventId && e.UserId == userId);

        if (existing is null)
        {
            return false;
        }

        existing.IsCompleted = !existing.IsCompleted;
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteEventAsync(int userId, int eventId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var existing = await db.CalendarEvents
            .FirstOrDefaultAsync(e => e.Id == eventId && e.UserId == userId);

        if (existing is null)
        {
            return false;
        }

        db.CalendarEvents.Remove(existing);
        await db.SaveChangesAsync();
        return true;
    }

    private static CalendarEventItem MapItem(CalendarEvent e) => new(
        e.Id,
        e.Title,
        e.EventDate,
        e.EventType,
        e.Amount,
        e.CategoryId,
        e.Category?.Name,
        e.Category?.ColorHex,
        e.Notes,
        e.IsCompleted);
}
