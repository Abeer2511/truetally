using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Endpoints;
using TrueTally.Core;
using TrueTally.Data;

namespace TrueTally.Api.Ledger;

public sealed record UnknownPayeeGroupDto(
    [property: JsonPropertyName("groupKey")] string GroupKey,
    [property: JsonPropertyName("matchField")] string MatchField,
    [property: JsonPropertyName("pattern")] string Pattern,
    [property: JsonPropertyName("displayGuess")] string DisplayGuess,
    [property: JsonPropertyName("lineCount")] int LineCount,
    [property: JsonPropertyName("totalOut")] string TotalOut,
    [property: JsonPropertyName("totalIn")] string TotalIn,
    [property: JsonPropertyName("upiKind")] string? UpiKind,
    [property: JsonPropertyName("suggestedCounterpartyId")] int? SuggestedCounterpartyId,
    [property: JsonPropertyName("sample")] IReadOnlyList<LineDto> Sample);

public sealed class UnknownPayeesService(IDbContextFactory<TrueTallyDbContext> dbFactory)
{
    public async Task<IReadOnlyList<UnknownPayeeGroupDto>> ListUnknownPayeesAsync(
        DateOnly? from,
        DateOnly? to,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var ctx = await EffectiveClassificationResolver.LoadContextAsync(db, cancellationToken).ConfigureAwait(false);

        var linesQuery = db.StatementLines.AsNoTracking();
        if (from is DateOnly fromDate)
        {
            linesQuery = linesQuery.Where(l => l.PostingDate >= fromDate);
        }

        if (to is DateOnly toDate)
        {
            linesQuery = linesQuery.Where(l => l.PostingDate <= toDate);
        }

        var candidateLines = await linesQuery
            .Where(l => !db.Labels.Any(lb =>
                lb.AccountId == l.AccountId
                && lb.LineKey == l.LineKey
                && lb.Source == LabelSources.Manual))
            .OrderByDescending(static l => l.PostingDate)
            .ThenByDescending(static l => l.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (candidateLines.Count == 0)
        {
            return [];
        }

        var lineIds = candidateLines.Select(static l => l.Id).ToList();
        var confirmedTransferLineKeys = (await db.TransferLinks
                .AsNoTracking()
                .Where(static tl => tl.State == TransferStates.Confirmed)
                .Select(static tl => new
                {
                    tl.FromAccountId,
                    tl.FromLineKey,
                    tl.ToAccountId,
                    tl.ToLineKey,
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .SelectMany(static tl => tl.ToAccountId is int toAcc && tl.ToLineKey is { } toKey
                ? new[] { (tl.FromAccountId, tl.FromLineKey), (toAcc, toKey) }
                : new[] { (tl.FromAccountId, tl.FromLineKey) })
            .ToHashSet();

        var unlabelledLines = candidateLines
            .Where(l =>
                !confirmedTransferLineKeys.Contains((l.AccountId, l.LineKey))
                && CounterpartyRuleMatcher.FindWinningRule(
                    EffectiveClassificationResolver.ToMatchableLine(l),
                    ctx.MatchableRules) is null)
            .ToList();

        if (unlabelledLines.Count == 0)
        {
            return [];
        }

        var existingCounterparties = ctx.CounterpartiesById.Values
            .Where(static c => c.ArchivedAt is null)
            .OrderBy(static c => c.Id)
            .Select(static c => (c.Id, c.DisplayName))
            .ToList();

        var unknownInputs = unlabelledLines
            .Select(static l => new UnknownPayeeLine(
                LineId: l.Id,
                AccountId: l.AccountId,
                LineKey: l.LineKey,
                PostingDate: l.PostingDate,
                Amount: Money.FromDecimal(l.Amount),
                Direction: l.Direction,
                Description: l.Description,
                Channel: l.Channel,
                UpiKind: l.UpiKind,
                Reference: l.Reference,
                CounterpartyName: l.CounterpartyName,
                CounterpartyVpa: l.CounterpartyVpa))
            .ToList();

        var groups = UnknownPayeeGrouper.Group(unknownInputs, existingCounterparties);
        if (groups.Count == 0)
        {
            return [];
        }

        var lineById = unlabelledLines.ToDictionary(static l => l.Id);
        var sampleEntities = groups
            .SelectMany(static g => g.SampleLines)
            .Select(s => lineById[s.LineId])
            .DistinctBy(static l => l.Id)
            .ToList();

        var sampleDtos = (await LineLabelService
                .MapLineDtosAsync(db, sampleEntities, cancellationToken)
                .ConfigureAwait(false))
            .ToDictionary(static d => (d.AccountId, d.LineKey));

        return groups.Select(g => new UnknownPayeeGroupDto(
            GroupKey: g.GroupKey,
            MatchField: g.MatchField,
            Pattern: g.Pattern,
            DisplayGuess: g.DisplayGuess,
            LineCount: g.LineCount,
            TotalOut: g.TotalOut.ToApiString(),
            TotalIn: g.TotalIn.ToApiString(),
            UpiKind: g.UpiKind,
            SuggestedCounterpartyId: g.SuggestedCounterpartyId,
            Sample: g.SampleLines
                .Select(s => sampleDtos[(s.AccountId, s.LineKey)])
                .ToList()))
            .ToList();
    }
}
