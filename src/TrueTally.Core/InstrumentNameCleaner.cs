using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TrueTally.Core;

/// <summary>
/// Normalizes noisy CDSL/NSDL CAS security names (such as corporate-action sub-division suffixes
/// or line-wrapped prefixes) into legible holding names while preserving market acronyms.
/// </summary>
public static partial class InstrumentNameCleaner
{
    private static readonly Regex MultiWhitespaceRegex = CreateMultiWhitespaceRegex();
    private static readonly Regex LeadingCorporateActionPrefixRegex = CreateLeadingCorporateActionPrefixRegex();
    private static readonly Regex LeadingFaceValuePrefixRegex = CreateLeadingFaceValuePrefixRegex();
    private static readonly Regex TrailingHashActionRegex = CreateTrailingHashActionRegex();
    private static readonly Regex TrailingEquityActionRegex = CreateTrailingEquityActionRegex();
    private static readonly Regex TrailingFaceValueRegex = CreateTrailingFaceValueRegex();
    private static readonly Regex TrailingCorporateEventRegex = CreateTrailingCorporateEventRegex();
    private static readonly Regex TrailingParenTagRegex = CreateTrailingParenTagRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, 2000)]
    private static partial Regex CreateMultiWhitespaceRegex();

    // Matches wrapped second lines that pdfplumber/casparser occasionally prepends ahead of the company name.
    [GeneratedRegex(
        @"^(?:(?:NEW|OLD)\s+)?EQUITY\s+SHARES(?:\s+(?:(?:WITH|OF)\s+)?FACE\s+VALUE|\s+OF\s+(?:FACE\s+VALUE|(?:RS|RE|INR)\.?\s*[\d.,]+(?:\s*/-)?)|\s+(?:WITH|AFTER|POST)\b)(?:\s+(?:FACE\s+VALUE|OF|EACH|(?:RS|RE|INR)\.?\s*[\d.,]+(?:\s*/-)?|AFTER|POST|ON|SUB[\s-]*DIVISION|SUB|DIVISION|SPLIT|BONUS|CONSOLIDATION|MERGER|DEMERGER|#))*\s*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        2000)]
    private static partial Regex CreateLeadingCorporateActionPrefixRegex();

    [GeneratedRegex(
        @"^(?:WITH\s+)?FACE\s+VALUE\s+(?:OF\s+)?(?:RS|RE|INR)\.?\s*[\d.,]+(?:\s*/-)?(?:\s+EACH)?(?:\s+(?:AFTER|POST|ON)\b(?:\s+(?:SUB[\s-]*DIVISION|SUB|DIVISION|SPLIT|BONUS|CONSOLIDATION|MERGER|DEMERGER))?)?[\s:,-]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        2000)]
    private static partial Regex CreateLeadingFaceValuePrefixRegex();

    [GeneratedRegex(
        @"\s*#\s*(?:NEW|OLD|EQ(?:UITY)?|SHARES|FACE\s+VALUE|FV\b|RS\.|RE\.|SUB[\s-]*DIV|SPLIT|BONUS|CONSOLIDAT|$).*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        2000)]
    private static partial Regex CreateTrailingHashActionRegex();

    [GeneratedRegex(
        @"\s*[-–,]?\s*(?:(?:NEW|OLD)\s+)?EQUITY\s+SHARES\s+(?:(?:WITH|OF)\s+(?:FACE\s+VALUE|(?:RS|RE|INR)\.)|(?:RS|RE|INR)\.?\s*[\d.,]+|AFTER\b|POST\b|EACH\b).*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        2000)]
    private static partial Regex CreateTrailingEquityActionRegex();

    [GeneratedRegex(
        @"\s*[-–,]?\s*(?:(?:WITH|OF)\s+)?FACE\s+VALUE\s+(?:OF\s+)?(?:RS|RE|INR)\.?\s*[\d.,]+\s*(?:/-)?(?:\s+EACH)?(?:\s+(?:AFTER|POST)\b.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        2000)]
    private static partial Regex CreateTrailingFaceValueRegex();

    [GeneratedRegex(
        @"\s*[-–,]?\s*(?:AFTER|POST)\s+(?:SUB[\s-]*DIVISION|SPLIT|CONSOLIDATION|BONUS|MERGER|DEMERGER|NAME\s+CHANGE)\b.*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        2000)]
    private static partial Regex CreateTrailingCorporateEventRegex();

    [GeneratedRegex(
        @"\s*\((?:NEW|OLD|AFTER\s+SUB[\s-]*DIVISION|AFTER\s+SPLIT)\)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        2000)]
    private static partial Regex CreateTrailingParenTagRegex();

    private static readonly HashSet<string> PreservedUpperAcronyms = new(StringComparer.OrdinalIgnoreCase)
    {
        "ABB", "AI", "AMC", "APL", "AU", "BEL", "BEML", "BHEL", "BOB", "BOI", "BPCL", "BSE",
        "BSNL", "CAMS", "CDSL", "CEAT", "CG", "DCB", "DLF", "ELSS", "ETF", "EV", "FV", "GAIL",
        "GE", "GIC", "GOI", "HAL", "HCL", "HDFC", "HPCL", "HUDCO", "ICICI", "IDBI", "IDFC",
        "IIFL", "INOX", "INVIT", "IOB", "IOC", "IOCL", "IPO", "IRCTC", "IRFC", "IT", "ITC",
        "JSW", "KEI", "KPIT", "KVB", "LIC", "LTIM", "MCX", "MOIL", "MRF", "MTAR", "MTNL",
        "NBCC", "NCD", "NHAI", "NHPC", "NIIT", "NMDC", "NPS", "NSDL", "NSE", "NTPC", "ONGC",
        "PFC", "PG", "PI", "PNB", "PSU", "PVR", "RBL", "REC", "REIT", "RVNL", "SAIL", "SBI",
        "SJVN", "SRF", "TCS", "TVS", "UCO", "UK", "UPL", "US", "UTI",
    };

    private static readonly HashSet<string> LowerConnectorWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "and", "at", "by", "for", "in", "of", "on", "or", "the", "to", "with",
    };

    public static string CleanDisplayName(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        var normalized = MultiWhitespaceRegex.Replace(rawName.Trim(), " ");

        normalized = StripIfNonEmpty(normalized, LeadingCorporateActionPrefixRegex);
        normalized = StripIfNonEmpty(normalized, LeadingFaceValuePrefixRegex);
        normalized = StripIfNonEmpty(normalized, TrailingHashActionRegex);
        normalized = StripIfNonEmpty(normalized, TrailingEquityActionRegex);
        normalized = StripIfNonEmpty(normalized, TrailingFaceValueRegex);
        normalized = StripIfNonEmpty(normalized, TrailingCorporateEventRegex);
        normalized = StripIfNonEmpty(normalized, TrailingParenTagRegex);

        normalized = MultiWhitespaceRegex.Replace(normalized, " ")
            .Trim(' ', '-', '–', ',', '#', '/', ':');

        if (normalized.Length == 0)
        {
            return MultiWhitespaceRegex.Replace(rawName.Trim(), " ");
        }

        return FormatAllCapsWords(normalized);
    }

    private static string StripIfNonEmpty(string value, Regex pattern)
    {
        var stripped = pattern.Replace(value, string.Empty).Trim();
        return stripped.Length >= 2 ? stripped : value;
    }

    private static string FormatAllCapsWords(string value)
    {
        // Only apply smart casing when text is completely uppercase and longer than a single short ticker.
        var hasLower = false;
        var longUpperRun = 0;
        var maxUpperRun = 0;
        foreach (var ch in value)
        {
            if (ch is >= 'a' and <= 'z')
            {
                hasLower = true;
                break;
            }

            if (ch is >= 'A' and <= 'Z')
            {
                longUpperRun++;
                if (longUpperRun > maxUpperRun)
                {
                    maxUpperRun = longUpperRun;
                }
            }
            else
            {
                longUpperRun = 0;
            }
        }

        if (hasLower || maxUpperRun < 4 || (!value.Contains(' ', StringComparison.Ordinal) && value.Length <= 5))
        {
            return value;
        }

        var tokens = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>(tokens.Length);
        for (var i = 0; i < tokens.Length; i++)
        {
            result.Add(FormatUpperToken(tokens[i], isFirstToken: i == 0));
        }

        return string.Join(' ', result);
    }

    private static string FormatUpperToken(string token, bool isFirstToken)
    {
        var core = token.Trim('.', ',', '(', ')');
        if (core.Length == 0)
        {
            return token;
        }

        if (core.Contains('&', StringComparison.Ordinal) && core.Length <= 5)
        {
            return token;
        }

        if (PreservedUpperAcronyms.Contains(core))
        {
            return token;
        }

        if (!isFirstToken && LowerConnectorWords.Contains(core) && token == core)
        {
            return core.ToLowerInvariant();
        }

        // Preserve consonant-only acronyms (e.g., DLF/HDFC/TCS) unless punctuated like an honorific ("DR.", "ST.").
        if (core.Length <= 4 && IsAllLetters(core) && !ContainsVowel(core) && !token.EndsWith('.'))
        {
            return token;
        }

        var sb = new StringBuilder(token.Length);
        var capitalizeNext = true;
        var prevWasApostrophe = false;

        foreach (var ch in token)
        {
            if (char.IsLetter(ch))
            {
                if (prevWasApostrophe)
                {
                    sb.Append(char.ToLowerInvariant(ch));
                }
                else
                {
                    sb.Append(capitalizeNext ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch));
                }

                capitalizeNext = false;
                prevWasApostrophe = false;
            }
            else
            {
                sb.Append(ch);
                prevWasApostrophe = ch is '\'' or '\u2019';
                capitalizeNext = !prevWasApostrophe && ch is '-' or '/' or '(' or '.';
            }
        }

        return sb.ToString();
    }

    private static bool IsAllLetters(string text)
    {
        foreach (var ch in text)
        {
            if (!char.IsLetter(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsVowel(string text)
    {
        foreach (var ch in text)
        {
            if (ch is 'A' or 'E' or 'I' or 'O' or 'U' or 'a' or 'e' or 'i' or 'o' or 'u')
            {
                return true;
            }
        }

        return false;
    }
}
