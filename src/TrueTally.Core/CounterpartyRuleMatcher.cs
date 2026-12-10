using System.Text;

namespace TrueTally.Core;

public sealed record MatchableStatementLine(
    long LineId,
    int AccountId,
    DateOnly PostingDate,
    string Direction,
    string Description,
    string Channel,
    string? Reference,
    string? CounterpartyName,
    string? CounterpartyVpa,
    Money Amount = default);

public sealed record MatchableCounterpartyRule(
    int Id,
    int CounterpartyId,
    string MatchField,
    string Pattern,
    int? AccountId,
    string? Direction,
    int Priority,
    DateOnly? EffectiveFrom,
    bool Retired,
    bool CounterpartyArchived,
    Money? Amount = null);

/// <summary>
/// Matches statement lines against active counterparty rules (architecture §4.4, schema.md).
/// </summary>
public static class CounterpartyRuleMatcher
{
    public static string NormalizeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        var inWhitespace = true;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!inWhitespace)
                {
                    sb.Append(' ');
                    inWhitespace = true;
                }
            }
            else
            {
                sb.Append(ch);
                inWhitespace = false;
            }
        }

        if (sb.Length > 0 && sb[^1] == ' ')
        {
            sb.Length -= 1;
        }

        return sb.ToString();
    }

    public static bool Matches(MatchableStatementLine line, MatchableCounterpartyRule rule)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(rule);

        if (rule.Retired || rule.CounterpartyArchived)
        {
            return false;
        }

        if (rule.AccountId is int requiredAccountId && requiredAccountId != line.AccountId)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(rule.Direction)
            && !string.Equals(rule.Direction, line.Direction, StringComparison.Ordinal))
        {
            return false;
        }

        if (rule.EffectiveFrom is DateOnly effectiveFrom && line.PostingDate < effectiveFrom)
        {
            return false;
        }

        if (rule.Amount is Money requiredAmount && line.Amount != requiredAmount)
        {
            return false;
        }

        var pattern = NormalizeText(rule.Pattern);
        if (pattern.Length == 0)
        {
            return false;
        }

        return rule.MatchField switch
        {
            RuleMatchFields.VpaPrefix =>
                NormalizeText(line.CounterpartyVpa).StartsWith(pattern, StringComparison.OrdinalIgnoreCase),
            RuleMatchFields.VpaExact =>
                string.Equals(NormalizeText(line.CounterpartyVpa), pattern, StringComparison.OrdinalIgnoreCase),
            RuleMatchFields.NamePrefix =>
                NormalizeText(line.CounterpartyName).StartsWith(pattern, StringComparison.OrdinalIgnoreCase),
            RuleMatchFields.NameContains =>
                NormalizeText(line.CounterpartyName).Contains(pattern, StringComparison.OrdinalIgnoreCase),
            RuleMatchFields.DescriptorContains =>
                NormalizeText(line.Description).Contains(pattern, StringComparison.OrdinalIgnoreCase),
            RuleMatchFields.ReferenceExact =>
                string.Equals(NormalizeText(line.Reference), pattern, StringComparison.OrdinalIgnoreCase),
            RuleMatchFields.Channel =>
                string.Equals(NormalizeText(line.Channel), pattern, StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    public static MatchableCounterpartyRule? FindWinningRule(
        MatchableStatementLine line,
        IEnumerable<MatchableCounterpartyRule> rules)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(rules);

        MatchableCounterpartyRule? best = null;
        foreach (var rule in rules)
        {
            if (!Matches(line, rule))
            {
                continue;
            }

            if (best is null
                || rule.Priority < best.Priority
                || (rule.Priority == best.Priority && rule.Id > best.Id))
            {
                best = rule;
            }
        }

        return best;
    }
}
