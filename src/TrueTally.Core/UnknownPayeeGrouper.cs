namespace TrueTally.Core;

public sealed record UnknownPayeeLine(
    long LineId,
    int AccountId,
    string LineKey,
    DateOnly PostingDate,
    Money Amount,
    string Direction,
    string Description,
    string Channel,
    string? UpiKind,
    string? Reference,
    string? CounterpartyName,
    string? CounterpartyVpa);

public sealed record UnknownPayeeSuggestion(
    string GroupKey,
    string MatchField,
    string Pattern,
    string DisplayGuess,
    int LineCount,
    Money TotalOut,
    Money TotalIn,
    string? UpiKind,
    int? SuggestedCounterpartyId,
    IReadOnlyList<UnknownPayeeLine> SampleLines);

/// <summary>
/// Groups unlabelled statement lines by VPA prefix, truncated name prefix, or mandate reference (S3-05).
/// </summary>
public static class UnknownPayeeGrouper
{
    public const int NamePrefixLength = 10;
    public const int MaxFallbackPatternLength = 24;
    public const int MaxSampleLines = 5;

    public static IReadOnlyList<UnknownPayeeSuggestion> Group(
        IEnumerable<UnknownPayeeLine> lines,
        IReadOnlyList<(int Id, string DisplayName)> existingCounterparties)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(existingCounterparties);

        var buckets = new Dictionary<string, GroupAccumulator>(StringComparer.Ordinal);

        foreach (var line in lines)
        {
            var (groupKey, matchField, pattern, candidateDisplay) = ClassifyLine(line);
            if (!buckets.TryGetValue(groupKey, out var acc))
            {
                acc = new GroupAccumulator(groupKey, matchField, pattern, candidateDisplay);
                buckets[groupKey] = acc;
            }

            acc.Add(line, candidateDisplay);
        }

        return buckets.Values
            .Select(acc => acc.ToSuggestion(existingCounterparties))
            .OrderByDescending(static g => g.TotalOut + g.TotalIn)
            .ThenByDescending(static g => g.LineCount)
            .ThenBy(static g => g.GroupKey, StringComparer.Ordinal)
            .ToList();
    }

    public static (string GroupKey, string MatchField, string Pattern, string DisplayGuess) ClassifyLine(
        UnknownPayeeLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var normVpa = CounterpartyRuleMatcher.NormalizeText(line.CounterpartyVpa);
        var normName = CounterpartyRuleMatcher.NormalizeText(line.CounterpartyName);
        var normRef = CounterpartyRuleMatcher.NormalizeText(line.Reference);

        if (normVpa.Length > 0)
        {
            var vpaLower = normVpa.ToLowerInvariant();
            var atIndex = vpaLower.IndexOf('@', StringComparison.Ordinal);
            var pattern = atIndex > 0
                ? vpaLower[..(atIndex + 1)]
                : vpaLower[..Math.Min(vpaLower.Length, 12)];

            var display = normName.Length > 0
                ? normName
                : atIndex > 0
                    ? vpaLower[..atIndex]
                    : pattern;

            return ($"vpa:{pattern}", RuleMatchFields.VpaPrefix, pattern, display);
        }

        // ACH/NACH mandates share a fixed mandate reference even when printed name lengths vary across statements.
        if (line.Channel == Channels.Ach && normRef.Length > 0)
        {
            var upperRef = normRef.ToUpperInvariant();
            var display = normName.Length > 0 ? normName : upperRef;
            return ($"ref:{upperRef}", RuleMatchFields.ReferenceExact, upperRef, display);
        }

        if (normName.Length > 0)
        {
            var prefixLen = Math.Min(normName.Length, NamePrefixLength);
            var pattern = normName[..prefixLen].TrimEnd();
            if (pattern.Length == 0)
            {
                pattern = normName;
            }

            return ($"name:{pattern.ToLowerInvariant()}", RuleMatchFields.NamePrefix, pattern, normName);
        }

        if (normRef.Length > 0 && line.Channel == Channels.Rd)
        {
            var upperRef = normRef.ToUpperInvariant();
            return ($"ref:{upperRef}", RuleMatchFields.ReferenceExact, upperRef, upperRef);
        }

        var normDesc = CounterpartyRuleMatcher.NormalizeText(line.Description);
        var fallbackPattern = normDesc.Length > MaxFallbackPatternLength
            ? normDesc[..MaxFallbackPatternLength].TrimEnd()
            : normDesc;
        if (fallbackPattern.Length == 0)
        {
            fallbackPattern = line.Channel;
        }

        return ($"desc:{fallbackPattern.ToLowerInvariant()}", RuleMatchFields.DescriptorContains, fallbackPattern, fallbackPattern);
    }

    private sealed class GroupAccumulator(
        string groupKey,
        string matchField,
        string pattern,
        string initialDisplay)
    {
        private readonly List<UnknownPayeeLine> _lines = [];
        private Money _totalOut = Money.Zero;
        private Money _totalIn = Money.Zero;
        private string? _upiKind;
        private string _bestDisplay = initialDisplay;

        public void Add(UnknownPayeeLine line, string candidateDisplay)
        {
            _lines.Add(line);

            if (line.Direction == LineDirections.Debit)
            {
                _totalOut += line.Amount;
            }
            else if (line.Direction == LineDirections.Credit)
            {
                _totalIn += line.Amount;
            }

            _upiKind ??= line.UpiKind;

            if (!string.IsNullOrWhiteSpace(line.CounterpartyName))
            {
                var trimmed = CounterpartyRuleMatcher.NormalizeText(line.CounterpartyName);
                if (trimmed.Length > _bestDisplay.Length
                    || (_bestDisplay == pattern && trimmed.Length > 0))
                {
                    _bestDisplay = trimmed;
                }
            }
            else if (candidateDisplay.Length > _bestDisplay.Length)
            {
                _bestDisplay = candidateDisplay;
            }
        }

        public UnknownPayeeSuggestion ToSuggestion(
            IReadOnlyList<(int Id, string DisplayName)> existingCounterparties)
        {
            var sample = _lines
                .OrderByDescending(static l => l.PostingDate)
                .ThenByDescending(static l => l.LineId)
                .Take(MaxSampleLines)
                .ToList();

            var suggestedCounterpartyId = FindSuggestedCounterpartyId(_bestDisplay, existingCounterparties);

            return new UnknownPayeeSuggestion(
                GroupKey: groupKey,
                MatchField: matchField,
                Pattern: pattern,
                DisplayGuess: _bestDisplay,
                LineCount: _lines.Count,
                TotalOut: _totalOut,
                TotalIn: _totalIn,
                UpiKind: _upiKind,
                SuggestedCounterpartyId: suggestedCounterpartyId,
                SampleLines: sample);
        }

        private static int? FindSuggestedCounterpartyId(
            string displayGuess,
            IReadOnlyList<(int Id, string DisplayName)> existingCounterparties)
        {
            var normalizedGuess = CounterpartyRuleMatcher.NormalizeText(displayGuess);
            if (normalizedGuess.Length == 0)
            {
                return null;
            }

            foreach (var (id, displayName) in existingCounterparties)
            {
                var normalizedExisting = CounterpartyRuleMatcher.NormalizeText(displayName);
                if (string.Equals(normalizedExisting, normalizedGuess, StringComparison.OrdinalIgnoreCase))
                {
                    return id;
                }
            }

            foreach (var (id, displayName) in existingCounterparties)
            {
                var normalizedExisting = CounterpartyRuleMatcher.NormalizeText(displayName);
                if (normalizedExisting.Length >= 4
                    && (normalizedGuess.StartsWith(normalizedExisting, StringComparison.OrdinalIgnoreCase)
                        || normalizedExisting.StartsWith(normalizedGuess, StringComparison.OrdinalIgnoreCase)))
                {
                    return id;
                }
            }

            return null;
        }
    }
}
