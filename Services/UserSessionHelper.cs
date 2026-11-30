using System.Security.Claims;

namespace ExPerT.Services;

public static class UserSessionHelper
{
    public const string CurrencyClaimType = "expert:currency";

    public static int? GetUserId(ClaimsPrincipal? principal)
    {
        var raw = principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(raw, out var id) ? id : null;
    }

    public static string GetFullName(ClaimsPrincipal? principal) =>
        principal?.FindFirstValue(ClaimTypes.Name) ?? "Guest";

    public static string GetEmail(ClaimsPrincipal? principal) =>
        principal?.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    public static string GetCurrencyCode(ClaimsPrincipal? principal) =>
        principal?.FindFirstValue(CurrencyClaimType) ?? "USD";

    public static string GetInitials(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return "EX";
        }

        var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 1
            ? parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant()
            : $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
    }
}
