using System.Text.RegularExpressions;
using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Extracts structured channel, UPI kind, reference, and counterparty fields from Axis Bank narrations (D-071, architecture §4.2).
/// Unmatched patterns fall back cleanly to <see cref="Channels.Other"/> (or <see cref="Channels.Cheque"/> when a cheque number is present).
/// </summary>
public static partial class AxisNarrationSplitter
{
    private static readonly HashSet<string> KnownBankPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "UTIB", "SBIN", "HDFC", "ICIC", "KKBK", "YESB", "CNRB", "BARB",
        "PUNB", "IDIB", "INDB", "FDRL", "RATN", "AIRP", "PYTM", "UBIN",
        "BKID", "IOBA", "CBIN", "MAHB", "SCBL", "CITI", "HSBC", "DBSS",
    };

    public static ParsedNarration Split(string? narration, string? chqNumber = null)
    {
        var text = NarrationSplitterCommon.NormalizeSpaces(narration);
        var fallbackRef = NarrationSplitterCommon.NormalizeTableRef(chqNumber);

        if (string.IsNullOrEmpty(text))
        {
            return new ParsedNarration(
                fallbackRef is not null ? Channels.Cheque : Channels.Other,
                null,
                fallbackRef,
                null,
                null,
                null);
        }

        if (TrySplitUpi(text, out var upiResult))
        {
            return upiResult;
        }

        if (TrySplitRd(text, out var rdResult))
        {
            return rdResult;
        }

        if (TrySplitNeftOrRtgs(text, out var wireResult))
        {
            return wireResult;
        }

        if (NarrationSplitterCommon.TrySplitImps(text, out var impsResult))
        {
            return impsResult;
        }

        if (NarrationSplitterCommon.TrySplitAchOrNach(text, out var achResult))
        {
            return achResult;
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

        if (fallbackRef is not null || ChequePrefixRegex().IsMatch(text))
        {
            return new ParsedNarration(Channels.Cheque, null, fallbackRef, null, null, null);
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

        string? vpa = null;
        for (var i = 4; i < parts.Length; i++)
        {
            var seg = parts[i].Trim();
            if (seg.Contains('@', StringComparison.Ordinal))
            {
                vpa = NarrationSplitterCommon.TrimToMax(seg, NarrationSplitterCommon.MaxVpaLength);
                break;
            }
        }

        // Axis prints either UPI/P2A/<ref>/<name>/<note>/<bank> or UPI/P2A/<ref>/<name>/<bank>/UPI/.
        string? bank = null;
        if (parts.Length > 4)
        {
            var part4 = NarrationSplitterCommon.TrimToMax(parts[4], NarrationSplitterCommon.MaxBankLength);
            var part5 = parts.Length > 5 ? NarrationSplitterCommon.TrimToMax(parts[5], NarrationSplitterCommon.MaxBankLength) : null;

            if (LooksLikeBankOrIfsc(part4))
            {
                bank = part4;
            }
            else if (part5 is not null
                && !part5.Equals("UPI", StringComparison.OrdinalIgnoreCase)
                && !part5.Contains('@', StringComparison.Ordinal))
            {
                bank = part5;
            }
            else if (part5 is not null && part5.Equals("UPI", StringComparison.OrdinalIgnoreCase))
            {
                bank = part4;
            }
        }

        result = new ParsedNarration(
            Channel: Channels.Upi,
            UpiKind: kind,
            Reference: rawRef,
            CounterpartyName: name,
            CounterpartyVpa: vpa,
            CounterpartyBank: bank);
        return true;
    }

    private static bool TrySplitRd(string text, out ParsedNarration result)
    {
        var match = RdPatternRegex().Match(text);
        if (!match.Success)
        {
            result = null!;
            return false;
        }

        var reference = NarrationSplitterCommon.TrimToMax(match.Groups["ref"].Value, NarrationSplitterCommon.MaxReferenceLength);
        var name = NarrationSplitterCommon.TrimToMax(match.Groups["name"].Value, NarrationSplitterCommon.MaxNameLength);
        result = new ParsedNarration(Channels.Rd, null, reference, name, null, null);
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

        if (text.Contains('/', StringComparison.Ordinal))
        {
            var parts = text.Split('/');
            var rawRef = parts.Length > 1 ? NarrationSplitterCommon.TrimToMax(parts[1], NarrationSplitterCommon.MaxReferenceLength) : null;
            var name = parts.Length > 2 ? NarrationSplitterCommon.TrimToMax(parts[2], NarrationSplitterCommon.MaxNameLength) : null;
            var bank = parts.Length > 3 ? NarrationSplitterCommon.TrimToMax(parts[3], NarrationSplitterCommon.MaxBankLength) : null;
            result = new ParsedNarration(channel, null, rawRef, name, null, bank);
            return true;
        }

        var tokens = text.Split([' ', '-', '*'], StringSplitOptions.RemoveEmptyEntries);
        string? fallbackRef = null;
        var nameTokens = new List<string>();
        for (var i = 1; i < tokens.Length; i++)
        {
            var tok = tokens[i];
            if (tok.Equals("CR", StringComparison.OrdinalIgnoreCase)
                || tok.Equals("DR", StringComparison.OrdinalIgnoreCase)
                || NarrationSplitterCommon.IfscRegex().IsMatch(tok))
            {
                continue;
            }

            if (fallbackRef is null && NarrationSplitterCommon.MandateOrRefTokenRegex().IsMatch(tok) && tok.Length >= 6)
            {
                fallbackRef = NarrationSplitterCommon.TrimToMax(tok, NarrationSplitterCommon.MaxReferenceLength);
                continue;
            }

            nameTokens.Add(tok);
        }

        var fallbackName = nameTokens.Count > 0
            ? NarrationSplitterCommon.TrimToMax(string.Join(' ', nameTokens), NarrationSplitterCommon.MaxNameLength)
            : null;
        result = new ParsedNarration(channel, null, fallbackRef, fallbackName, null, null);
        return true;
    }

    private static bool LooksLikeBankOrIfsc(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        return KnownBankPrefixes.Contains(trimmed)
            || trimmed.Contains("BANK", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^(?:[A-Z0-9]{1,8}-)?RD/(?<ref>[^/]+)/(?<name>.+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RdPatternRegex();

    [GeneratedRegex(@"^(?:CHQ|CHEQUE|CLG)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ChequePrefixRegex();
}
