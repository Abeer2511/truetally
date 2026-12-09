using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TrueTally.Core;

/// <summary>
/// Computes canonical statement line keys and their lowercase SHA-256 hex digest (D-054).
/// </summary>
public static class LineKey
{
    public static string CanonicalString(
        int accountId,
        DateOnly postingDate,
        Money amount,
        string direction,
        string? reference,
        byte occurrence)
    {
        if (accountId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(accountId), "Account ID must be positive.");
        }

        if (!amount.IsPositive)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "Line amount must be strictly positive.");
        }

        if (direction is not (LineDirections.Debit or LineDirections.Credit))
        {
            throw new ArgumentException("Direction must be 'D' or 'C'.", nameof(direction));
        }

        if (occurrence < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(occurrence), "Occurrence must be at least 1.");
        }

        var normalizedReference = string.IsNullOrWhiteSpace(reference)
            ? string.Empty
            : reference.Trim().ToUpperInvariant();

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{accountId}|{postingDate:yyyy-MM-dd}|{amount.ToApiString()}|{direction}|{normalizedReference}|{occurrence}");
    }

    public static string Compute(
        int accountId,
        DateOnly postingDate,
        Money amount,
        string direction,
        string? reference,
        byte occurrence)
    {
        var canonical = CanonicalString(accountId, postingDate, amount, direction, reference, occurrence);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(hash);
    }
}
