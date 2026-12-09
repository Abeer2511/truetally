using System.Text.RegularExpressions;
using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Extracts structured channel, UPI kind, reference, and truncated counterparty fields from SBI narrations (D-071).
/// Unmatched patterns fall back cleanly to <see cref="Channels.Other"/>.
/// </summary>
public static partial class SbiNarrationSplitter
{
    private const int MaxReferenceLength = 40;
    private const int MaxNameLength = 100;
    private const int MaxVpaLength = 100;
    private const int MaxBankLength = 20;

    public static ParsedNarration Split(string? narration, string? tableReference = null)
    {
        var text = NormalizeSpaces(narration);
        var fallbackRef = NormalizeTableRef(tableReference);

        if (string.IsNullOrEmpty(text))
        {
            return new ParsedNarration(Channels.Other, null, fallbackRef, null, null, null);
        }

        if (TrySplitUpi(text, out var upiResult))
        {
            return upiResult;
        }

        if (TrySplitImps(text, out var impsResult))
        {
            return impsResult;
        }

        if (TrySplitAchOrNach(text, out var achResult))
        {
            return achResult;
        }

        if (TrySplitNeftOrRtgs(text, out var wireResult))
        {
            return wireResult;
        }

        if (TrySplitAtm(text, fallbackRef, out var atmResult))
        {
            return atmResult;
        }

        if (TrySplitInterest(text, fallbackRef, out var interestResult))
        {
            return interestResult;
        }

        if (TrySplitCharge(text, fallbackRef, out var chargeResult))
        {
            return chargeResult;
        }

        return new ParsedNarration(Channels.Other, null, fallbackRef, null, null, null);
    }

    private static bool TrySplitUpi(string text, out ParsedNarration result)
    {
        if (!text.StartsWith("UPI/", StringComparison.OrdinalIgnoreCase))
        {
            result = null!;
            return false;
        }

        var parts = text.Split('/');
        var kind = parts.Length > 1 ? NormalizeUpiKind(parts[1]) : null;
        var rawRef = parts.Length > 2 ? TrimToMax(parts[2], MaxReferenceLength) : null;
        var name = parts.Length > 3 ? TrimToMax(parts[3], MaxNameLength) : null;
        var bank = parts.Length > 4 ? TrimToMax(parts[4], MaxBankLength) : null;
        var vpa = parts.Length > 5 ? TrimToMax(parts[5], MaxVpaLength) : null;

        result = new ParsedNarration(
            Channel: Channels.Upi,
            UpiKind: kind,
            Reference: rawRef,
            CounterpartyName: name,
            CounterpartyVpa: vpa,
            CounterpartyBank: bank);
        return true;
    }

    private static bool TrySplitImps(string text, out ParsedNarration result)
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

    private static bool TrySplitAchOrNach(string text, out ParsedNarration result)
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

    private static bool TrySplitNeftOrRtgs(string text, out ParsedNarration result)
    {
        var channel = text.StartsWith("NEFT", StringComparison.OrdinalIgnoreCase)
            ? Channels.Neft
            : text.StartsWith("RTGS", StringComparison.OrdinalIgnoreCase)
                ? Channels.Rtgs
                : null;

        if (channel is null)
        {
            result = null!;
            return false;
        }

        var sep = text.Contains('*', StringComparison.Ordinal) ? '*'
            : text.Contains('/', StringComparison.Ordinal) ? '/'
            : text.Contains('-', StringComparison.Ordinal) ? '-'
            : ' ';

        var parts = text.Split(sep, StringSplitOptions.RemoveEmptyEntries);
        string? rawRef = null;
        var nameTokens = new List<string>();

        for (var i = 1; i < parts.Length; i++)
        {
            var token = parts[i].Trim();
            if (string.IsNullOrEmpty(token))
            {
                continue;
            }

            if (token.Equals("CR", StringComparison.OrdinalIgnoreCase)
                || token.Equals("DR", StringComparison.OrdinalIgnoreCase)
                || IfscRegex().IsMatch(token))
            {
                continue;
            }

            if (rawRef is null && MandateOrRefTokenRegex().IsMatch(token) && token.Length >= 6)
            {
                rawRef = TrimToMax(token, MaxReferenceLength);
                continue;
            }

            nameTokens.Add(token);
        }

        var name = nameTokens.Count > 0 ? TrimToMax(string.Join(' ', nameTokens), MaxNameLength) : null;
        result = new ParsedNarration(channel, null, rawRef, name, null, null);
        return true;
    }

    private static bool TrySplitAtm(string text, string? fallbackRef, out ParsedNarration result)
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
                break;
            }
        }

        result = new ParsedNarration(Channels.Atm, null, atmRef, null, null, null);
        return true;
    }

    private static bool TrySplitInterest(string text, string? fallbackRef, out ParsedNarration result)
    {
        if (!InterestPatternRegex().IsMatch(text))
        {
            result = null!;
            return false;
        }

        result = new ParsedNarration(Channels.Interest, null, fallbackRef, null, null, null);
        return true;
    }

    private static bool TrySplitCharge(string text, string? fallbackRef, out ParsedNarration result)
    {
        if (!ChargePatternRegex().IsMatch(text))
        {
            result = null!;
            return false;
        }

        result = new ParsedNarration(Channels.Charge, null, fallbackRef, null, null, null);
        return true;
    }

    private static string? NormalizeUpiKind(string rawKind)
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

    private static string? NormalizeTableRef(string? tableRef)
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

    private static string NormalizeSpaces(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return MultiSpaceRegex().Replace(value.Trim(), " ");
    }

    private static string? TrimToMax(string? value, int maxLen)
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
    private static partial Regex MandateOrRefTokenRegex();

    [GeneratedRegex(@"^[A-Z]{4}0[A-Z0-9]{6}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IfscRegex();

    [GeneratedRegex(@"^(?:ATM|ATW|CWDR)(?:\b|/|-)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AtmPrefixRegex();

    [GeneratedRegex(@"^(?:INTEREST\b|INT\.?\s*(?:CREDIT|CR|DR|DEBIT|PAID))", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex InterestPatternRegex();

    [GeneratedRegex(@"\b(?:CHARGE|CHARGES|CHG|CHGS|SMS\s+ALERT|AMC|PENALTY|PENAL|MIN\.?\s*BAL|FEE|FEES)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ChargePatternRegex();
}
