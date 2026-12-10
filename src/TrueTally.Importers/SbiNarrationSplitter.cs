using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Extracts structured channel, UPI kind, reference, and truncated counterparty fields from SBI narrations (D-071).
/// Unmatched patterns fall back cleanly to <see cref="Channels.Other"/>.
/// </summary>
public static class SbiNarrationSplitter
{
    public static ParsedNarration Split(string? narration, string? tableReference = null)
    {
        var text = NarrationSplitterCommon.NormalizeSpaces(narration);
        var fallbackRef = NarrationSplitterCommon.NormalizeTableRef(tableReference);

        if (string.IsNullOrEmpty(text))
        {
            return new ParsedNarration(Channels.Other, null, fallbackRef, null, null, null);
        }

        if (TrySplitUpi(text, out var upiResult))
        {
            return upiResult;
        }

        if (NarrationSplitterCommon.TrySplitImps(text, out var impsResult))
        {
            return impsResult;
        }

        if (NarrationSplitterCommon.TrySplitAchOrNach(text, out var achResult))
        {
            return achResult;
        }

        if (TrySplitNeftOrRtgs(text, out var wireResult))
        {
            return wireResult;
        }

        if (NarrationSplitterCommon.TrySplitAtm(text, fallbackRef, out var atmResult))
        {
            return atmResult;
        }

        if (NarrationSplitterCommon.TrySplitInterest(text, fallbackRef, out var interestResult))
        {
            return interestResult;
        }

        if (NarrationSplitterCommon.TrySplitCharge(text, fallbackRef, out var chargeResult))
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
        var kind = parts.Length > 1 ? NarrationSplitterCommon.NormalizeUpiKind(parts[1]) : null;
        var rawRef = parts.Length > 2 ? NarrationSplitterCommon.TrimToMax(parts[2], NarrationSplitterCommon.MaxReferenceLength) : null;
        var name = parts.Length > 3 ? NarrationSplitterCommon.TrimToMax(parts[3], NarrationSplitterCommon.MaxNameLength) : null;
        var bank = parts.Length > 4 ? NarrationSplitterCommon.TrimToMax(parts[4], NarrationSplitterCommon.MaxBankLength) : null;
        var vpa = parts.Length > 5 ? NarrationSplitterCommon.TrimToMax(parts[5], NarrationSplitterCommon.MaxVpaLength) : null;

        result = new ParsedNarration(
            Channel: Channels.Upi,
            UpiKind: kind,
            Reference: rawRef,
            CounterpartyName: name,
            CounterpartyVpa: vpa,
            CounterpartyBank: bank);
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
                || NarrationSplitterCommon.IfscRegex().IsMatch(token))
            {
                continue;
            }

            if (rawRef is null && NarrationSplitterCommon.MandateOrRefTokenRegex().IsMatch(token) && token.Length >= 6)
            {
                rawRef = NarrationSplitterCommon.TrimToMax(token, NarrationSplitterCommon.MaxReferenceLength);
                continue;
            }

            nameTokens.Add(token);
        }

        var name = nameTokens.Count > 0 ? NarrationSplitterCommon.TrimToMax(string.Join(' ', nameTokens), NarrationSplitterCommon.MaxNameLength) : null;
        result = new ParsedNarration(channel, null, rawRef, name, null, null);
        return true;
    }
}
