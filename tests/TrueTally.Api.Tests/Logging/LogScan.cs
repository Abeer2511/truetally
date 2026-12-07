using System.Text.Json;
using System.Text.RegularExpressions;

namespace TrueTally.Api.Tests.Logging;

public sealed record LogScanViolation(int LineIndex, string Rule, string? EventCode);

public sealed record LogScanResult(bool IsClean, IReadOnlyList<LogScanViolation> Violations)
{
    public string DescribeViolations() =>
        string.Join(
            "; ",
            Violations.Select(static v =>
                v.EventCode is null
                    ? $"line {v.LineIndex}: matched {v.Rule}"
                    : $"line {v.LineIndex} ({v.EventCode}): matched {v.Rule}"));
}

public static partial class LogScan
{
    private static readonly (string Rule, Func<Regex> Pattern)[] Rules =
    [
        ("Pan", PanRegex),
        ("Phone", PhoneRegex),
        ("AccountOrCardNumber", UnseparatedNumberRegex),
        ("AccountOrCardNumber", GroupedCardRegex),
        ("Email", EmailRegex),
        ("Vpa", VpaRegex),
    ];

    public static LogScanResult Scan(
        IEnumerable<string> logLines,
        IEnumerable<string>? forbiddenLiterals = null)
    {
        ArgumentNullException.ThrowIfNull(logLines);
        var literals = NormalizeLiterals(forbiddenLiterals);
        var violations = new List<LogScanViolation>();

        var index = 0;
        foreach (var line in logLines)
        {
            var eventCode = TryExtractEventCode(line);
            ScanText(index, line, eventCode, literals, violations);
            index++;
        }

        return new LogScanResult(violations.Count == 0, violations);
    }

    public static LogScanResult Scan(
        CapturingLogSink sink,
        IEnumerable<string>? forbiddenLiterals = null)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var literals = NormalizeLiterals(forbiddenLiterals);
        var violations = new List<LogScanViolation>();

        var entries = sink.Entries;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var foundRules = new HashSet<string>(StringComparer.Ordinal);

            ScanTextIntoSet(i, entry.JsonLine, entry.EventCode, literals, foundRules, violations);
            ScanTextIntoSet(i, entry.RawText, entry.EventCode, literals, foundRules, violations);
        }

        return new LogScanResult(violations.Count == 0, violations);
    }

    public static void AssertClean(
        CapturingLogSink sink,
        IEnumerable<string>? forbiddenLiterals = null)
    {
        var result = Scan(sink, forbiddenLiterals);
        if (!result.IsClean)
        {
            throw new InvalidOperationException($"Log scan failed: {result.DescribeViolations()}");
        }
    }

    public static void AssertClean(
        IEnumerable<string> logLines,
        IEnumerable<string>? forbiddenLiterals = null)
    {
        var result = Scan(logLines, forbiddenLiterals);
        if (!result.IsClean)
        {
            throw new InvalidOperationException($"Log scan failed: {result.DescribeViolations()}");
        }
    }

    private static string[] NormalizeLiterals(IEnumerable<string>? forbiddenLiterals) =>
        forbiddenLiterals?
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()
        ?? [];

    private static void ScanText(
        int lineIndex,
        string text,
        string? eventCode,
        string[] literals,
        List<LogScanViolation> violations)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        ScanTextIntoSet(lineIndex, text, eventCode, literals, seen, violations);
    }

    private static void ScanTextIntoSet(
        int lineIndex,
        string text,
        string? eventCode,
        string[] literals,
        HashSet<string> seenRules,
        List<LogScanViolation> violations)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        foreach (var (rule, patternFactory) in Rules)
        {
            if (patternFactory().IsMatch(text) && seenRules.Add(rule))
            {
                violations.Add(new LogScanViolation(lineIndex, rule, eventCode));
            }
        }

        foreach (var literal in literals)
        {
            if (text.Contains(literal, StringComparison.OrdinalIgnoreCase) && seenRules.Add("ForbiddenLiteral"))
            {
                violations.Add(new LogScanViolation(lineIndex, "ForbiddenLiteral", eventCode));
            }
        }
    }

    private static string? TryExtractEventCode(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("EventCode", out var prop)
                && prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString();
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    [GeneratedRegex(@"\b[A-Z]{5}[0-9]{4}[A-Z]\b", RegexOptions.CultureInvariant)]
    private static partial Regex PanRegex();

    [GeneratedRegex(@"(?<![0-9A-Za-z])(?:\+?91[\s-]?)?[6-9]\d{4}[\s-]?\d{5}(?![0-9A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"\b\d{9,18}\b", RegexOptions.CultureInvariant)]
    private static partial Regex UnseparatedNumberRegex();

    [GeneratedRegex(@"\b(?:\d{4}[\s-]){3}\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex GroupedCardRegex();

    [GeneratedRegex(@"[\w.\-+%]{2,}@[\w\-]+(?:\.[\w\-]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"[\w.\-]{2,}@[a-zA-Z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex VpaRegex();
}
