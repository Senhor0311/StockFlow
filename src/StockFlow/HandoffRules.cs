using System.Security.Cryptography;
using System.Text.Json;

namespace StockFlow;

internal static class HandoffRules
{
    internal static string Required(string? value, int max, string message) =>
        Optional(value, max) ?? throw new StockProblem(message);

    internal static string? Optional(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (trimmed.Length > max || trimmed.Any(char.IsControl))
            throw new StockProblem($"Use at most {max} characters without line breaks.");
        return trimmed;
    }

    internal static decimal Quantity(decimal? input, bool allowZero)
    {
        if (input is not decimal value || value < (allowZero ? 0m : 0.001m) || value > 999_999_999m ||
            decimal.Round(value, 3) != value)
            throw new StockProblem(allowZero ? "Enter a counted quantity of zero or more, with up to three decimal places."
                : "Enter a positive quantity with up to three decimal places.");
        return value;
    }

    internal static DateTime BusinessTime(DateTimeOffset input, DateTime now)
    {
        if (input == default || input.UtcDateTime > now) throw new StockProblem("Enter a valid date and time at or before now.");
        return input.UtcDateTime;
    }

    internal static string Fingerprint<T>(T input) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));

    internal static void CheckReplay(Guid request, string fingerprint, string expected, Guid actor, Guid originalActor)
    {
        if (request == Guid.Empty || fingerprint != expected || actor != originalActor)
            throw new StockProblem("This request was already used for a different submission.", 409);
    }

    internal static void RequireRequest(Guid id)
    {
        if (id == Guid.Empty) throw new StockProblem("A submission ID is required.");
    }

    internal static string LocationName(Location location) => $"{location.Kind} {location.Label}";
    internal static string Key(string value) => value.ToUpperInvariant();
}
