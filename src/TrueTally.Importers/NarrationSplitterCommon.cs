using System.Text.RegularExpressions;
using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Shared narration normalization and common channel helpers used by bank narration splitters.
/// </summary>
internal static partial class NarrationSplitterCommon
{
    public const int MaxReferenceLength = 40;
    public const int MaxNameLength = 100;
    public const int MaxVpaLength = 100;
    public const int MaxBankLength = 20;

    public static bool TrySplitImps(string text, out ParsedNarration result)
    {
        if (!text.StartsWith("IMPS", StringComparison.OrdinalIgnoreCase)
            || (text.Length > 4 && text[4] is not ('/' or ' ' or '-' or '*')))
        {
            result = null!;
            return false;
        }

        var parts = text.Contains('/', StringComparison.Ordinal)
            ? text.Split('/')
            : text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var rawRef = parts.Length > 1 ? TrimToMax(parts[1], MaxReferenceLength) : null;
        string? name = null;
        if (parts.Length > 2)
        {
            var candidate = TrimToMax(parts[2], MaxNameLength);
            if (!string.IsNullOrEmpty(candidate)
                && !candidate.Equals("IMPS", StringComparison.OrdinalIgnoreCase))
            {
                name = candidate;
            }
        }

        result = new ParsedNarration(Channels.Imps, null, rawRef, name, null, null);
        return true;
    }

    public static bool TrySplitAchOrNach(string text, out ParsedNarration result)
    {
        var tokens = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            result = null!;
            return false;
        }

        var first = tokens[0];
        int startIndex;
        if (first.Equals("ACHDr", StringComparison.OrdinalIgnoreCase)
            || first.Equals("ACHCr", StringComparison.OrdinalIgnoreCase)
            || first.Equals("ACH", StringComparison.OrdinalIgnoreCase)
            || first.Equals("NACH", StringComparison.OrdinalIgnoreCase)
            || first.StartsWith("NACH/", StringComparison.OrdinalIgnoreCase)
            || first.StartsWith("ACH/", StringComparison.OrdinalIgnoreCase))
        {
            if (first.Contains('/', StringComparison.Ordinal))
            {
                var slashParts = text.Split('/');
                var refPart = slashParts.Length > 1 ? TrimToMax(slashParts[1], MaxReferenceLength) : null;
                var namePart = slashParts.Length > 2 ? TrimToMax(string.Join(" ", slashParts[2..]), MaxNameLength) : null;
                result = new ParsedNarration(Channels.Ach, null, refPart, namePart, null, null);
                return true;
            }

            startIndex = 1;
            if (tokens.Length > 1 && (tokens[1].Equals("DR", StringComparison.OrdinalIgnoreCase) || tokens[1].Equals("CR", StringComparison.OrdinalIgnoreCase)))
            {
                startIndex = 2;
            }
        }
        else
        {
            result = null!;
            return false;
        }

        string? mandateRef = null;
        var nameStartIndex = startIndex;
        if (startIndex < tokens.Length && MandateOrRefTokenRegex().IsMatch(tokens[startIndex]))
        {
            mandateRef = TrimToMax(tokens[startIndex], MaxReferenceLength);
            nameStartIndex = startIndex + 1;
        }

        var counterpartyName = nameStartIndex < tokens.Length
            ? TrimToMax(string.Join(' ', tokens[nameStartIndex..]), MaxNameLength)
            : null;

        result = new ParsedNarration(Channels.Ach, null, mandateRef, counterpartyName, null, null);
        return true;
    }

    public static bool TrySplitAtm(string text, string? fallbackRef, out ParsedNarration result)
    {
        if (!AtmPrefixRegex().IsMatch(text))
        {
            result = null!;
            return false;
        }

        var atmRef = fallbackRef;
        var tokens = text.Split([' ', '/', '-'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var tok in tokens.Skip(1))
        {
            if (tok.Length >= 4 && tok.All(char.IsAsciiDigit))
            {
                atmRef = TrimToMax(tok, MaxReferenceLength);
                if (tok.Length >= 6)
                {
                    break;
                }
            }
        }

        result = new ParsedNarration(Channels.Atm, null, atmRef, null, null, null);
        return true;
    }

    public static bool TrySplitInterest(string text, string? fallbackRef, out ParsedNarration result)
    {
        if (!InterestPatternRegex().IsMatch(text))
        {
            result = null!;
            return false;
        }

        result = new ParsedNarration(Channels.Interest, null, fallbackRef, null, null, null);
        return true;
    }

    public static bool TrySplitCharge(string text, string? fallbackRef, out ParsedNarration result)
    {
        if (!ChargePatternRegex().IsMatch(text))
        {
            result = null!;
            return false;
        }

        result = new ParsedNarration(Channels.Charge, null, fallbackRef, null, null, null);
        return true;
    }

    public static string? NormalizeUpiKind(string rawKind)
    {
        var trimmed = rawKind.Trim().ToUpperInvariant();
        return trimmed switch
        {
            UpiKinds.Cr => UpiKinds.Cr,
            UpiKinds.Dr => UpiKinds.Dr,
            UpiKinds.P2A => UpiKinds.P2A,
            UpiKinds.P2M => UpiKinds.P2M,
            _ => null,
        };
    }

    public static string? NormalizeTableRef(string? tableRef)
    {
        if (string.IsNullOrWhiteSpace(tableRef))
        {
            return null;
        }

        var trimmed = tableRef.Trim();
        if (trimmed is "-" or "--" or "null")
        {
            return null;
        }

        return TrimToMax(trimmed, MaxReferenceLength);
    }

    public static string NormalizeSpaces(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return MultiSpaceRegex().Replace(value.Trim(), " ");
    }

    public static string? TrimToMax(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen].TrimEnd();
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"^(?=.*\d)[A-Za-z0-9\-]+$", RegexOptions.CultureInvariant)]
    public static partial Regex MandateOrRefTokenRegex();

    [GeneratedRegex(@"^[A-Z]{4}0[A-Z0-9]{6}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    public static partial Regex IfscRegex();

    [GeneratedRegex(@"^(?:ATM|ATW|CWDR)(?:\b|/|-)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AtmPrefixRegex();

    [GeneratedRegex(@"(?:^INTEREST\b|^INT\.?\s*(?:CREDIT|CR|DR|DEBIT|PAID)|\bINT\.PD\b)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex InterestPatternRegex();

    [GeneratedRegex(@"\b(?:CHARGE|CHARGES|CHG|CHGS|SMS\s+ALERT|AMC|PENALTY|PENAL|MIN\.?\s*BAL|FEE|FEES)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ChargePatternRegex();
}
