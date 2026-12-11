using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Ledger;

public sealed record SearchClause(string Term, string? Join);

public sealed record StatementLineFilter(
    IReadOnlyList<int> AccountIds,
    DateOnly? From,
    DateOnly? To,
    Money? MinAmount,
    Money? MaxAmount,
    string? Direction,
    IReadOnlyList<SearchClause> SearchClauses);

internal static class StatementLineFilterHelper
{
    private const int MaxClauses = 20;

    private static readonly PropertyInfo DescriptionProp =
        typeof(StatementLineEntity).GetProperty(nameof(StatementLineEntity.Description))!;
    private static readonly PropertyInfo CounterpartyNameProp =
        typeof(StatementLineEntity).GetProperty(nameof(StatementLineEntity.CounterpartyName))!;
    private static readonly PropertyInfo CounterpartyVpaProp =
        typeof(StatementLineEntity).GetProperty(nameof(StatementLineEntity.CounterpartyVpa))!;
    private static readonly PropertyInfo ReferenceProp =
        typeof(StatementLineEntity).GetProperty(nameof(StatementLineEntity.Reference))!;
    private static readonly MethodInfo StringContainsMethod =
        typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;
    private static readonly PropertyInfo TermBoxValueProp =
        typeof(TermBox).GetProperty(nameof(TermBox.Value))!;

    private sealed record TermBox(string Value);

    public static IReadOnlyList<int> ParseAccountIds(int? accountId, string? accountIdsCsv)
    {
        var ids = new List<int>();

        if (accountId is int single)
        {
            if (single <= 0)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please select a valid account filter.");
            }

            ids.Add(single);
        }

        if (!string.IsNullOrWhiteSpace(accountIdsCsv))
        {
            if (accountIdsCsv.Length > 500)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Too many accounts selected in filter.");
            }

            foreach (var rawPart in accountIdsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!int.TryParse(rawPart, out var parsed) || parsed <= 0)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Selected account filter is invalid.");
                }

                if (!ids.Contains(parsed))
                {
                    ids.Add(parsed);
                }
            }
        }

        return ids;
    }

    public static (Money? MinAmount, Money? MaxAmount) ParseAmountRange(string? minRaw, string? maxRaw)
    {
        var min = ParseOptionalNonNegativeMoney(minRaw, "minAmount");
        var max = ParseOptionalNonNegativeMoney(maxRaw, "maxAmount");
        if (min is Money minVal && max is Money maxVal && minVal > maxVal)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Minimum amount cannot be higher than maximum amount.");
        }

        return (min, max);
    }

    private static Money? ParseOptionalNonNegativeMoney(string? raw, string paramName)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!Money.TryParse(raw.Trim(), out var parsed) || parsed.IsNegative)
        {
            var label = paramName == "minAmount" ? "Minimum amount" : "Maximum amount";
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"{label} must be zero or a positive amount (for example, 500.00).");
        }

        return parsed;
    }

    public static string? ParseDirection(string? direction)
    {
        if (string.IsNullOrWhiteSpace(direction) || string.Equals(direction, "any", StringComparison.Ordinal))
        {
            return null;
        }

        if (direction is LineDirections.Debit or LineDirections.Credit)
        {
            return direction;
        }

        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Polarity filter must be All, Debit (out), or Credit (in).");
    }

    public static IReadOnlyList<SearchClause> ParseSearchClauses(string? search, string? searchClausesJson)
    {
        if (!string.IsNullOrWhiteSpace(searchClausesJson))
        {
            if (searchClausesJson.Length > 2000)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Search filter is too long.");
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(searchClausesJson);
            }
            catch (JsonException)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Search filter is invalid.");
            }

            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Search filter is invalid.");
                }

                var clauses = new List<SearchClause>();
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Search filter is invalid.");
                    }

                    if (!item.TryGetProperty("term", out var termEl) || termEl.ValueKind != JsonValueKind.String)
                    {
                        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each search term must be text.");
                    }

                    var term = termEl.GetString()?.Trim() ?? string.Empty;
                    if (term.Length == 0)
                    {
                        continue;
                    }

                    if (term.Length > 100)
                    {
                        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each search term cannot be longer than 100 characters.");
                    }

                    string? join = null;
                    if (item.TryGetProperty("join", out var joinEl) && joinEl.ValueKind != JsonValueKind.Null)
                    {
                        if (joinEl.ValueKind != JsonValueKind.String
                            || joinEl.GetString() is not { } j
                            || j is not ("and" or "or"))
                        {
                            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Search term connector must be AND or OR.");
                        }

                        join = j;
                    }

                    clauses.Add(new SearchClause(term, clauses.Count == 0 ? null : join ?? "and"));
                    if (clauses.Count > MaxClauses)
                    {
                        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"You can add at most {MaxClauses} search terms.");
                    }
                }

                return clauses;
            }
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var trimmed = search.Trim();
            if (trimmed.Length > 500)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Search text cannot be longer than 500 characters.");
            }

            return [new SearchClause(trimmed, null)];
        }

        return [];
    }

    public static IQueryable<StatementLineEntity> ApplyFilters(
        IQueryable<StatementLineEntity> query,
        StatementLineFilter filter)
    {
        if (filter.AccountIds.Count > 0)
        {
            var accountIds = filter.AccountIds;
            query = query.Where(l => accountIds.Contains(l.AccountId));
        }

        if (filter.From is DateOnly fromDate)
        {
            query = query.Where(l => l.PostingDate >= fromDate);
        }

        if (filter.To is DateOnly toDate)
        {
            query = query.Where(l => l.PostingDate <= toDate);
        }

        if (filter.MinAmount is Money minAmount)
        {
            var minDecimal = minAmount.Amount;
            query = query.Where(l => l.Amount >= minDecimal);
        }

        if (filter.MaxAmount is Money maxAmount)
        {
            var maxDecimal = maxAmount.Amount;
            query = query.Where(l => l.Amount <= maxDecimal);
        }

        if (filter.Direction is { } direction)
        {
            query = query.Where(l => l.Direction == direction);
        }

        if (filter.SearchClauses.Count > 0)
        {
            var predicate = BuildSearchPredicate(filter.SearchClauses);
            if (predicate is not null)
            {
                query = query.Where(predicate);
            }
        }

        return query;
    }

    private static Expression<Func<StatementLineEntity, bool>>? BuildSearchPredicate(
        IReadOnlyList<SearchClause> clauses)
    {
        // Standard boolean precedence: 'and' binds tighter than 'or'.
        var orGroups = new List<List<string>>();
        foreach (var clause in clauses)
        {
            if (orGroups.Count == 0 || string.Equals(clause.Join, "or", StringComparison.Ordinal))
            {
                orGroups.Add([clause.Term]);
            }
            else
            {
                orGroups[^1].Add(clause.Term);
            }
        }

        var param = Expression.Parameter(typeof(StatementLineEntity), "l");
        Expression? combinedOr = null;

        foreach (var andGroup in orGroups)
        {
            Expression? combinedAnd = null;
            foreach (var term in andGroup)
            {
                var termExpr = BuildContainsTermExpression(param, term);
                combinedAnd = combinedAnd is null ? termExpr : Expression.AndAlso(combinedAnd, termExpr);
            }

            if (combinedAnd is not null)
            {
                combinedOr = combinedOr is null ? combinedAnd : Expression.OrElse(combinedOr, combinedAnd);
            }
        }

        return combinedOr is null ? null : Expression.Lambda<Func<StatementLineEntity, bool>>(combinedOr, param);
    }

    private static Expression BuildContainsTermExpression(ParameterExpression param, string term)
    {
        var boxExpr = Expression.Property(Expression.Constant(new TermBox(term)), TermBoxValueProp);

        var descMatch = Expression.Call(Expression.Property(param, DescriptionProp), StringContainsMethod, boxExpr);
        var nameMatch = NullableContains(Expression.Property(param, CounterpartyNameProp), boxExpr);
        var vpaMatch = NullableContains(Expression.Property(param, CounterpartyVpaProp), boxExpr);
        var refMatch = NullableContains(Expression.Property(param, ReferenceProp), boxExpr);

        return Expression.OrElse(
            Expression.OrElse(descMatch, nameMatch),
            Expression.OrElse(vpaMatch, refMatch));
    }

    private static Expression NullableContains(MemberExpression member, Expression termExpr)
    {
        var notNull = Expression.NotEqual(member, Expression.Constant(null, typeof(string)));
        var contains = Expression.Call(member, StringContainsMethod, termExpr);
        return Expression.AndAlso(notNull, contains);
    }
}
