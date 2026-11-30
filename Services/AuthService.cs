using System.Security.Claims;
using ExPerT.Data;
using ExPerT.Models;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ExPerT.Services;

public sealed record AuthResult(bool Success, string? ErrorMessage = null, User? User = null);

public class AuthService(IDbContextFactory<AppDbContext> dbFactory, SupabaseSyncService? syncService = null)
{
    private readonly PasswordHasher<User> _passwordHasher = new();

    public async Task<AuthResult> RegisterAsync(
        string fullName,
        string email,
        string password,
        string currencyCode,
        bool includeStarterCategories = true)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var trimmedName = fullName.Trim();

        if (string.IsNullOrWhiteSpace(trimmedName) || string.IsNullOrWhiteSpace(normalizedEmail))
        {
            return new AuthResult(false, "Name and email are required.");
        }

        await using var db = await dbFactory.CreateDbContextAsync();

        var exists = await db.Users.AnyAsync(u => u.Email == normalizedEmail);
        if (exists)
        {
            return new AuthResult(false, "An account with this email already exists.");
        }

        var now = DateTime.UtcNow;
        var user = new User
        {
            FullName = trimmedName,
            Email = normalizedEmail,
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? "USD" : currencyCode.Trim().ToUpperInvariant(),
            CreatedAt = now,
            UpdatedAtUtc = now,
            SyncId = Guid.NewGuid(),
            SyncState = SyncState.PendingUpsert
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, password);

        db.Users.Add(user);
        await db.SaveChangesAsync();

        if (includeStarterCategories)
        {
            db.Categories.AddRange(DbInitializer.CreateStarterCategories(user.Id));
            await db.SaveChangesAsync();
        }

        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return new AuthResult(true, User: user);
    }

    public async Task<AuthResult> ValidateCredentialsAsync(string email, string password)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        await using var db = await dbFactory.CreateDbContextAsync();

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail);
        if (user is null)
        {
            return new AuthResult(false, "Invalid email or password.");
        }

        var verification = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            return new AuthResult(false, "Invalid email or password.");
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = _passwordHasher.HashPassword(user, password);
            user.UpdatedAtUtc = DateTime.UtcNow;
            user.SyncState = SyncState.PendingUpsert;
            await db.SaveChangesAsync();
            if (syncService is not null)
            {
                await syncService.TriggerWriteThroughAsync();
            }
        }

        return new AuthResult(true, User: user);
    }

    public async Task<User> EnsureDemoUserAsync()
    {
        const string demoEmail = "demo@expert.app";
        await using var db = await dbFactory.CreateDbContextAsync();

        var existing = await db.Users.FirstOrDefaultAsync(u => u.Email == demoEmail);
        if (existing is not null)
        {
            return existing;
        }

        var now = DateTime.UtcNow;
        var demoUser = new User
        {
            FullName = "Demo User",
            Email = demoEmail,
            CurrencyCode = "USD",
            CreatedAt = now,
            UpdatedAtUtc = now,
            SyncId = Guid.NewGuid(),
            SyncState = SyncState.PendingUpsert
        };
        demoUser.PasswordHash = _passwordHasher.HashPassword(demoUser, "Expert123!");

        db.Users.Add(demoUser);
        await db.SaveChangesAsync();

        var categories = DbInitializer.CreateStarterCategories(demoUser.Id);
        db.Categories.AddRange(categories);
        await db.SaveChangesAsync();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var expenses = DbInitializer.CreateSampleExpenses(demoUser.Id, categories, today);
        db.Expenses.AddRange(expenses);
        await db.SaveChangesAsync();

        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return demoUser;
    }

    public async Task<User?> GetUserByIdAsync(int userId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
    }

    public async Task<AuthResult> UpdateProfileAsync(int userId, string fullName, string currencyCode)
    {
        var trimmedName = fullName.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            return new AuthResult(false, "Full name cannot be empty.");
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return new AuthResult(false, "User account not found.");
        }

        user.FullName = trimmedName;
        user.CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? "USD" : currencyCode.Trim().ToUpperInvariant();
        user.UpdatedAtUtc = DateTime.UtcNow;
        user.SyncState = SyncState.PendingUpsert;
        await db.SaveChangesAsync();

        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return new AuthResult(true, User: user);
    }

    public async Task<AuthResult> ChangePasswordAsync(int userId, string currentPassword, string newPassword)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
        {
            return new AuthResult(false, "New password must be at least 6 characters.");
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return new AuthResult(false, "User account not found.");
        }

        var verify = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword);
        if (verify == PasswordVerificationResult.Failed)
        {
            return new AuthResult(false, "Current password is incorrect.");
        }

        user.PasswordHash = _passwordHasher.HashPassword(user, newPassword);
        user.UpdatedAtUtc = DateTime.UtcNow;
        user.SyncState = SyncState.PendingUpsert;
        await db.SaveChangesAsync();

        if (syncService is not null)
        {
            await syncService.TriggerWriteThroughAsync();
        }

        return new AuthResult(true, User: user);
    }

    public static ClaimsPrincipal BuildClaimsPrincipal(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(UserSessionHelper.CurrencyClaimType, user.CurrencyCode)
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        return new ClaimsPrincipal(identity);
    }
}
