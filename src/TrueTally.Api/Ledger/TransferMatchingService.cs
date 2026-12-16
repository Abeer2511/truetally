using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Data.Import;

namespace TrueTally.Api.Ledger;

public sealed record TransferLinkDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("matchedOn")] string? MatchedOn,
    [property: JsonPropertyName("matchedAmount")] string? MatchedAmount,
    [property: JsonPropertyName("from")] LineDto From,
    [property: JsonPropertyName("to")] LineDto? To,
    [property: JsonPropertyName("waitingDays")] int? WaitingDays);

public sealed partial class TransferMatchingService(
    IDbContextFactory<TrueTallyDbContext> dbFactory,
    TimeProvider timeProvider,
    Serilog.ILogger logger)
{
    public async Task<IReadOnlyList<TransferLinkDto>> ListTransfersAsync(
        string? state,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var query = db.TransferLinks.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(state))
        {
            query = query.Where(tl => tl.State == state);
        }

        var links = await query
            .OrderByDescending(static tl => tl.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return await MapLinkDtosAsync(db, links, cancellationToken).ConfigureAwait(false);
    }

    public async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await ReconcileInTransactionAsync(db, timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TransferLinkDto> CreateTransferLinkAsync(
        JsonElement body,
        CancellationToken cancellationToken)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.InvalidRequestFormat);
        }

        if (!body.TryGetProperty("kind", out var kindEl)
            || kindEl.ValueKind != JsonValueKind.String
            || kindEl.GetString() is not { } kind
            || !TransferKinds.All.Contains(kind))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose a valid transfer or loan type.");
        }

        var (fromAccountId, fromLineKey) = ParseLineRef(body, "from");
        var (toAccountId, toLineKey) = ParseLineRef(body, "to");

        if (fromAccountId == toAccountId && string.Equals(fromLineKey, toLineKey, StringComparison.Ordinal))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose two different transactions to pair (an outflow and an inflow).");
        }

        Money? requestedMatchedAmount = null;
        if (body.TryGetProperty("matchedAmount", out var amtEl) && amtEl.ValueKind != JsonValueKind.Null)
        {
            if (amtEl.ValueKind != JsonValueKind.String
                || !Money.TryParse(amtEl.GetString(), out var parsedAmt)
                || !parsedAmt.IsPositive)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Matched amount must be greater than zero (for example, 500.00), or leave it blank to match the full amount.");
            }

            requestedMatchedAmount = parsedAmt;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var fromLine = await db.StatementLines
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.AccountId == fromAccountId && l.LineKey == fromLineKey, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected outflow transaction could not be found.");

        var toLine = await db.StatementLines
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.AccountId == toAccountId && l.LineKey == toLineKey, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected inflow transaction could not be found.");

        await EnsureLinesClassifiedBeforePairingAsync(db, fromLine, toLine, cancellationToken)
            .ConfigureAwait(false);

        var isLoanKind = kind is TransferKinds.LoanGiven or TransferKinds.LoanRepaid;
        var fromMoney = Money.FromDecimal(fromLine.Amount);
        var toMoney = Money.FromDecimal(toLine.Amount);

        if (requestedMatchedAmount is Money explicitMatched)
        {
            if (explicitMatched > fromMoney || explicitMatched > toMoney)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Matched amount cannot be larger than either transaction's amount.");
            }
        }

        var existingExact = await db.TransferLinks
            .FirstOrDefaultAsync(tl =>
                tl.FromAccountId == fromAccountId
                && tl.FromLineKey == fromLineKey
                && tl.ToAccountId == toAccountId
                && tl.ToLineKey == toLineKey,
                cancellationToken)
            .ConfigureAwait(false);

        if (existingExact is { State: TransferStates.Confirmed })
        {
            throw new LineLabelProblemException(409, "conflict", "These lines are already linked.");
        }

        if (!isLoanKind)
        {
            var conflictExists = await db.TransferLinks
                .AsNoTracking()
                .AnyAsync(tl =>
                    tl.State == TransferStates.Confirmed
                    && ((tl.FromAccountId == fromAccountId && tl.FromLineKey == fromLineKey)
                        || (tl.ToAccountId == fromAccountId && tl.ToLineKey == fromLineKey)
                        || (tl.FromAccountId == toAccountId && tl.FromLineKey == toLineKey)
                        || (tl.ToAccountId == toAccountId && tl.ToLineKey == toLineKey)),
                    cancellationToken)
                .ConfigureAwait(false);

            if (conflictExists)
            {
                throw new LineLabelProblemException(409, "conflict", "One of these lines is already confirmed in another transfer link.");
            }
        }
        else
        {
            var existingFromMatched = (await db.TransferLinks
                    .AsNoTracking()
                    .Where(tl => tl.State == TransferStates.Confirmed
                        && tl.FromAccountId == fromAccountId
                        && tl.FromLineKey == fromLineKey)
                    .Select(static tl => tl.MatchedAmount ?? 0m)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .Sum();

            var existingToMatched = (await db.TransferLinks
                    .AsNoTracking()
                    .Where(tl => tl.State == TransferStates.Confirmed
                        && tl.ToAccountId == toAccountId
                        && tl.ToLineKey == toLineKey)
                    .Select(static tl => tl.MatchedAmount ?? 0m)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .Sum();

            var checkAmount = requestedMatchedAmount?.Amount ?? Math.Min(fromLine.Amount, toLine.Amount);
            if (existingFromMatched + checkAmount > fromLine.Amount || existingToMatched + checkAmount > toLine.Amount)
            {
                throw new LineLabelProblemException(409, "conflict", "Matched settlement exceeds the remaining unsettled amount on one of the lines.");
            }
        }

        var effectiveMatchedAmount = requestedMatchedAmount?.Amount
            ?? (isLoanKind ? Math.Min(fromLine.Amount, toLine.Amount) : (decimal?)null);

        var now = timeProvider.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        TransferLinkEntity savedLink;
        if (existingExact is not null)
        {
            existingExact.Kind = kind;
            existingExact.State = TransferStates.Confirmed;
            existingExact.MatchedOn = TransferMatchedOn.Manual;
            existingExact.MatchedAmount = effectiveMatchedAmount;
            existingExact.DecidedAt = now;
            existingExact.UpdatedAt = now;
            savedLink = existingExact;
        }
        else
        {
            savedLink = new TransferLinkEntity
            {
                Kind = kind,
                FromAccountId = fromAccountId,
                FromLineKey = fromLineKey,
                ToAccountId = toAccountId,
                ToLineKey = toLineKey,
                State = TransferStates.Confirmed,
                MatchedOn = TransferMatchedOn.Manual,
                MatchedAmount = effectiveMatchedAmount,
                DecidedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.TransferLinks.Add(savedLink);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await CleanupAfterConfirmAsync(db, savedLink, rejectCompetingSuggestions: !isLoanKind, now, cancellationToken)
            .ConfigureAwait(false);

        await RederiveConfirmedPairAsync(db, savedLink, now, cancellationToken).ConfigureAwait(false);

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "transfer.create",
            SubjectTable = "transfer_links",
            SubjectId = savedLink.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new
            {
                savedLink.Id,
                savedLink.Kind,
                savedLink.FromAccountId,
                savedLink.ToAccountId,
                savedLink.MatchedAmount,
            }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} transfer {TransferId} kind {Kind}",
            LogEvents.TransferCreated,
            savedLink.Id,
            savedLink.Kind);

        var mapped = await MapLinkDtosAsync(db, [savedLink], cancellationToken).ConfigureAwait(false);
        return mapped[0];
    }

    private static async Task EnsureLinesClassifiedBeforePairingAsync(
        TrueTallyDbContext db,
        StatementLineEntity fromLine,
        StatementLineEntity toLine,
        CancellationToken cancellationToken)
    {
        var lineIds = new[] { fromLine.Id, toLine.Id };
        var entriesByLineId = await db.Entries
            .AsNoTracking()
            .Where(e => e.StatementLineId != null && lineIds.Contains(e.StatementLineId.Value))
            .ToDictionaryAsync(static e => e.StatementLineId!.Value, cancellationToken)
            .ConfigureAwait(false);

        if (!entriesByLineId.TryGetValue(fromLine.Id, out var fromEntry)
            || fromEntry.Kind == EntryKinds.Unclassified
            || !entriesByLineId.TryGetValue(toLine.Id, out var toEntry)
            || toEntry.Kind == EntryKinds.Unclassified)
        {
            throw new LineLabelProblemException(
                400,
                "validation_failed",
                "Validation failed",
                "Both lines must be classified before pairing.");
        }
    }

    public async Task<TransferLinkDto> ConfirmTransferAsync(
        int transferId,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var link = await db.TransferLinks
            .FirstOrDefaultAsync(tl => tl.Id == transferId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(404, "not_found", "Transfer link not found");

        if (link.ToAccountId is null || link.ToLineKey is null)
        {
            throw new LineLabelProblemException(409, "conflict", "This transfer has no matching inflow transaction yet. Use Pair by hand once the other statement is imported.");
        }

        if (link.State == TransferStates.Rejected)
        {
            throw new LineLabelProblemException(409, "conflict", "This suggestion was already rejected. Use Pair by hand to link these lines now.");
        }

        if (link.State == TransferStates.Confirmed)
        {
            var existingDtos = await MapLinkDtosAsync(db, [link], cancellationToken).ConfigureAwait(false);
            return existingDtos[0];
        }

        var now = timeProvider.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        link.State = TransferStates.Confirmed;
        link.DecidedAt = now;
        link.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var isLoanKind = link.Kind is TransferKinds.LoanGiven or TransferKinds.LoanRepaid;
        await CleanupAfterConfirmAsync(db, link, rejectCompetingSuggestions: !isLoanKind, now, cancellationToken)
            .ConfigureAwait(false);

        await RederiveConfirmedPairAsync(db, link, now, cancellationToken).ConfigureAwait(false);

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "transfer.confirm",
            SubjectTable = "transfer_links",
            SubjectId = link.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = JsonSerializer.Serialize(new { State = TransferStates.Suggested }),
            AfterJson = JsonSerializer.Serialize(new { State = TransferStates.Confirmed }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} transfer {TransferId} kind {Kind}",
            LogEvents.TransferConfirmed,
            link.Id,
            link.Kind);

        var mapped = await MapLinkDtosAsync(db, [link], cancellationToken).ConfigureAwait(false);
        return mapped[0];
    }

    public async Task<TransferLinkDto> RejectTransferAsync(
        int transferId,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var link = await db.TransferLinks
            .FirstOrDefaultAsync(tl => tl.Id == transferId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(404, "not_found", "Transfer link not found");

        var now = timeProvider.GetUtcNow();
        var priorState = link.State;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        link.State = TransferStates.Rejected;
        link.DecidedAt = now;
        link.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (priorState == TransferStates.Confirmed)
        {
            await RederiveLinesWithoutTransferLinkAsync(db, link, now, cancellationToken).ConfigureAwait(false);
        }

        await ReconcileInTransactionAsync(db, now, cancellationToken).ConfigureAwait(false);

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "transfer.reject",
            SubjectTable = "transfer_links",
            SubjectId = link.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = JsonSerializer.Serialize(new { State = priorState }),
            AfterJson = JsonSerializer.Serialize(new { State = TransferStates.Rejected }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Information(
            "Event {EventCode} transfer {TransferId}",
            LogEvents.TransferRejected,
            link.Id);

        var mapped = await MapLinkDtosAsync(db, [link], cancellationToken).ConfigureAwait(false);
        return mapped[0];
    }

    private async Task ReconcileInTransactionAsync(
        TrueTallyDbContext db,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var lines = await db.StatementLines
            .AsNoTracking()
            .OrderBy(static l => l.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (lines.Count == 0)
        {
            return;
        }

        var ctx = await EffectiveClassificationResolver.LoadContextAsync(db, cancellationToken).ConfigureAwait(false);
        var manualLabels = (await db.Labels
                .AsNoTracking()
                .Where(static lb => lb.Source == LabelSources.Manual)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToDictionary(static lb => (lb.AccountId, lb.LineKey));

        var manualLabelIds = manualLabels.Values.Select(static lb => lb.Id).ToList();
        var splitsByLabelId = manualLabelIds.Count == 0
            ? new Dictionary<int, List<LabelSplitEntity>>()
            : (await db.LabelSplits
                    .AsNoTracking()
                    .Where(s => manualLabelIds.Contains(s.LabelId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static s => s.LabelId)
                .ToDictionary(static g => g.Key, static g => g.ToList());

        var entriesByLineId = await db.Entries
            .AsNoTracking()
            .Where(static e => e.StatementLineId != null)
            .ToDictionaryAsync(static e => e.StatementLineId!.Value, cancellationToken)
            .ConfigureAwait(false);

        var entryIds = entriesByLineId.Values.Select(static e => e.Id).ToList();
        var postingsByEntryId = entryIds.Count == 0
            ? new Dictionary<long, List<PostingEntity>>()
            : (await db.Postings
                    .AsNoTracking()
                    .Where(p => entryIds.Contains(p.EntryId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static p => p.EntryId)
                .ToDictionary(static g => g.Key, static g => g.ToList());

        var lrsFeeEntries = await db.Entries
            .AsNoTracking()
            .Where(e => e.RoundingKey != null && e.RoundingKey.StartsWith("lrs_fee|"))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var lrsFeeAmountByKey = new Dictionary<string, decimal>(StringComparer.Ordinal);
        if (lrsFeeEntries.Count > 0)
        {
            var feeEntryIds = lrsFeeEntries.Select(static e => e.Id).ToList();
            var feePostings = await db.Postings
                .AsNoTracking()
                .Where(p => feeEntryIds.Contains(p.EntryId) && p.AccountId == ctx.SystemContext.TransfersInTransitAccountId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var feeByEntryId = feePostings.ToDictionary(static p => p.EntryId, static p => Math.Abs(p.Amount));
            foreach (var feeEntry in lrsFeeEntries)
            {
                if (feeEntry.RoundingKey is { } rk && feeByEntryId.TryGetValue(feeEntry.Id, out var amt))
                {
                    lrsFeeAmountByKey[rk] = amt;
                }
            }
        }

        var existingLinks = await db.TransferLinks
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var confirmedByLine = new Dictionary<(int AccountId, string LineKey), TransferLinkEntity>();
        foreach (var cl in existingLinks.Where(static l => l.State == TransferStates.Confirmed))
        {
            confirmedByLine.TryAdd((cl.FromAccountId, cl.FromLineKey), cl);
            if (cl.ToAccountId is int toAcc && cl.ToLineKey is { } toKey)
            {
                confirmedByLine.TryAdd((toAcc, toKey), cl);
            }
        }

        var candidates = new List<TransferCandidateLine>(lines.Count);
        foreach (var line in lines)
        {
            var manualLabel = manualLabels.GetValueOrDefault((line.AccountId, line.LineKey));
            IReadOnlyList<LabelSplitEntity> splits = manualLabel is not null
                && splitsByLabelId.TryGetValue(manualLabel.Id, out var list)
                    ? list
                    : [];

            var confirmed = confirmedByLine.GetValueOrDefault((line.AccountId, line.LineKey));
            var resolved = EffectiveClassificationResolver.Resolve(line, manualLabel, splits, ctx, confirmed);
            var entry = entriesByLineId.GetValueOrDefault(line.Id);
            var effectiveKind = entry?.Kind ?? resolved.EffectiveEntryKind;

            var hasManualSpendOrIncome = manualLabel is not null
                && effectiveKind is EntryKinds.Spend or EntryKinds.Income or EntryKinds.Refund;

            var hasDirectAccountTarget = false;
            List<PostingEntity>? linePostings = null;
            if (entry is not null
                && effectiveKind is EntryKinds.Transfer or EntryKinds.CardPayment or EntryKinds.Investment
                && postingsByEntryId.TryGetValue(entry.Id, out var entryPostings))
            {
                linePostings = entryPostings;
                var usesClearing = entryPostings.Any(p =>
                    p.AccountId == ctx.SystemContext.TransfersInTransitAccountId
                    || p.AccountId == ctx.SystemContext.CardPaymentsInTransitAccountId);
                hasDirectAccountTarget = !usesClearing;
            }

            var isLrsAccount = ctx.AccountsById.TryGetValue(line.AccountId, out var lineAcc)
                && lineAcc.Kind == AccountKinds.UsBroker;
            var candidateAmount = Money.FromDecimal(line.Amount);
            if (isLrsAccount && linePostings is not null)
            {
                var transitPosting = linePostings.FirstOrDefault(p =>
                    p.AccountId == ctx.SystemContext.TransfersInTransitAccountId);
                if (transitPosting is not null)
                {
                    var feeKey = $"lrs_fee|{line.AccountId}|{line.LineKey}";
                    var feeInr = lrsFeeAmountByKey.GetValueOrDefault(feeKey, 0m);
                    candidateAmount = Money.FromDecimal(Math.Abs(transitPosting.Amount) + feeInr);
                }
            }

            candidates.Add(new TransferCandidateLine(
                LineId: line.Id,
                AccountId: line.AccountId,
                LineKey: line.LineKey,
                PostingDate: line.PostingDate,
                Amount: candidateAmount,
                Direction: line.Direction,
                Channel: line.Channel,
                Reference: line.Reference,
                EffectiveEntryKind: effectiveKind,
                HasManualSpendOrIncomeLabel: hasManualSpendOrIncome,
                HasDirectAccountTarget: hasDirectAccountTarget,
                IsLrsAccount: isLrsAccount));
        }

        var existingPairs = existingLinks
            .Select(static tl => new ExistingTransferLinkPair(
                tl.FromAccountId,
                tl.FromLineKey,
                tl.ToAccountId,
                tl.ToLineKey,
                tl.State))
            .ToList();

        var proposals = TransferMatcher.Match(candidates, existingPairs);

        // Remove stale unmatched/suggested rows before applying current deterministic proposals.
        var staleTransient = existingLinks
            .Where(static tl => tl.State is TransferStates.Unmatched or TransferStates.Suggested)
            .ToList();
        if (staleTransient.Count > 0)
        {
            db.TransferLinks.RemoveRange(staleTransient);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var newlyConfirmed = new List<TransferLinkEntity>();
        foreach (var proposal in proposals)
        {
            var entity = new TransferLinkEntity
            {
                Kind = proposal.Kind,
                FromAccountId = proposal.FromAccountId,
                FromLineKey = proposal.FromLineKey,
                ToAccountId = proposal.ToAccountId,
                ToLineKey = proposal.ToLineKey,
                State = proposal.State,
                MatchedOn = proposal.MatchedOn,
                DecidedAt = proposal.State == TransferStates.Confirmed ? now : null,
                CreatedAt = now,
                UpdatedAt = now,
            };

            db.TransferLinks.Add(entity);
            if (proposal.State == TransferStates.Confirmed)
            {
                newlyConfirmed.Add(entity);
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        foreach (var confirmedLink in newlyConfirmed)
        {
            await CleanupAfterConfirmAsync(db, confirmedLink, rejectCompetingSuggestions: true, now, cancellationToken)
                .ConfigureAwait(false);
            await RederiveConfirmedPairAsync(db, confirmedLink, now, cancellationToken).ConfigureAwait(false);

            logger.Information(
                "Event {EventCode} transfer {TransferId} kind {Kind} matchedOn {MatchedOn}",
                LogEvents.TransferMatched,
                confirmedLink.Id,
                confirmedLink.Kind,
                confirmedLink.MatchedOn ?? "upi_ref");
        }
    }

    private static async Task CleanupAfterConfirmAsync(
        TrueTallyDbContext db,
        TransferLinkEntity confirmedLink,
        bool rejectCompetingSuggestions,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var unmatchedToRemove = await db.TransferLinks
            .Where(tl =>
                tl.Id != confirmedLink.Id
                && tl.State == TransferStates.Unmatched
                && ((tl.FromAccountId == confirmedLink.FromAccountId && tl.FromLineKey == confirmedLink.FromLineKey)
                    || (confirmedLink.ToAccountId != null
                        && confirmedLink.ToLineKey != null
                        && tl.FromAccountId == confirmedLink.ToAccountId.Value
                        && tl.FromLineKey == confirmedLink.ToLineKey)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (unmatchedToRemove.Count > 0)
        {
            db.TransferLinks.RemoveRange(unmatchedToRemove);
        }

        if (rejectCompetingSuggestions && confirmedLink.ToAccountId is int toAcc && confirmedLink.ToLineKey is { } toKey)
        {
            var competing = await db.TransferLinks
                .Where(tl =>
                    tl.Id != confirmedLink.Id
                    && tl.State == TransferStates.Suggested
                    && ((tl.FromAccountId == confirmedLink.FromAccountId && tl.FromLineKey == confirmedLink.FromLineKey)
                        || (tl.ToAccountId == confirmedLink.FromAccountId && tl.ToLineKey == confirmedLink.FromLineKey)
                        || (tl.FromAccountId == toAcc && tl.FromLineKey == toKey)
                        || (tl.ToAccountId == toAcc && tl.ToLineKey == toKey)))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var item in competing)
            {
                item.State = TransferStates.Rejected;
                item.DecidedAt = now;
                item.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RederiveConfirmedPairAsync(
        TrueTallyDbContext db,
        TransferLinkEntity link,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var ctx = await EffectiveClassificationResolver.LoadContextAsync(db, cancellationToken).ConfigureAwait(false);
        var isLoan = link.Kind is TransferKinds.LoanGiven or TransferKinds.LoanRepaid;

        var targets = new List<(int AccountId, string LineKey)>
        {
            (link.FromAccountId, link.FromLineKey),
        };
        if (link.ToAccountId is int toAcc && link.ToLineKey is { } toKey)
        {
            targets.Add((toAcc, toKey));
        }

        AccountEntity? loanTargetAccount = null;
        if (isLoan)
        {
            loanTargetAccount = await FindLoanTargetAccountAsync(db, link, ctx, cancellationToken).ConfigureAwait(false);
        }

        foreach (var (accId, lineKey) in targets)
        {
            var line = await db.StatementLines
                .AsNoTracking()
                .FirstOrDefaultAsync(l => l.AccountId == accId && l.LineKey == lineKey, cancellationToken)
                .ConfigureAwait(false);
            if (line is null)
            {
                continue;
            }

            var manualLabel = await db.Labels
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    lb => lb.AccountId == accId && lb.LineKey == lineKey && lb.Source == LabelSources.Manual,
                    cancellationToken)
                .ConfigureAwait(false);

            var isToLine = link.ToAccountId == accId && string.Equals(link.ToLineKey, lineKey, StringComparison.Ordinal);
            var hasSplits = manualLabel is not null && await db.LabelSplits
                .AsNoTracking()
                .AnyAsync(sp => sp.LabelId == manualLabel.Id, cancellationToken)
                .ConfigureAwait(false);

            var allowLoanRepayOverride = isLoan
                && isToLine
                && loanTargetAccount is not null
                && manualLabel is not null
                && manualLabel.EntryKind == EntryKinds.Transfer
                && !hasSplits;

            if (manualLabel is not null && manualLabel.EntryKind != EntryKinds.Unclassified && !allowLoanRepayOverride)
            {
                // Preserve explicit manual classification (e.g. spend+money_lent split or manual transfer).
                continue;
            }

            var resolved = EffectiveClassificationResolver.Resolve(
                line,
                manualLabel: null,
                manualSplits: [],
                ctx,
                confirmedTransfer: link,
                confirmedLoanTargetAccount: loanTargetAccount);

            var currentEntry = await db.Entries
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.StatementLineId == line.Id, cancellationToken)
                .ConfigureAwait(false);
            var currentPostings = currentEntry is null
                ? []
                : await db.Postings
                    .AsNoTracking()
                    .Where(p => p.EntryId == currentEntry.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

            var deriveInput = EffectiveClassificationResolver.WithExistingForeignFx(
                line,
                resolved.DeriveInput,
                currentPostings);
            var built = StatementLineDeriver.Derive(deriveInput);

            if (!EffectiveClassificationResolver.DerivedEntriesMatch(currentEntry, currentPostings, built))
            {
                var (oldId, newId) = await StatementImportDataOperations
                    .ReplaceDerivedEntryAsync(db, built, now, cancellationToken)
                    .ConfigureAwait(false);
                if (oldId is long replaced)
                {
                    logger.Information(
                        "Event {EventCode} line {LineId} oldEntry {OldEntryId} newEntry {NewEntryId} kind {EntryKind}",
                        LogEvents.DeriverEntryReplaced,
                        line.Id,
                        replaced,
                        newId,
                        built.Kind);
                }
            }
        }
    }

    private async Task RederiveLinesWithoutTransferLinkAsync(
        TrueTallyDbContext db,
        TransferLinkEntity link,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var ctx = await EffectiveClassificationResolver.LoadContextAsync(db, cancellationToken).ConfigureAwait(false);
        var targets = new List<(int AccountId, string LineKey)>
        {
            (link.FromAccountId, link.FromLineKey),
        };
        if (link.ToAccountId is int toAcc && link.ToLineKey is { } toKey)
        {
            targets.Add((toAcc, toKey));
        }

        foreach (var (accId, lineKey) in targets)
        {
            var line = await db.StatementLines
                .AsNoTracking()
                .FirstOrDefaultAsync(l => l.AccountId == accId && l.LineKey == lineKey, cancellationToken)
                .ConfigureAwait(false);
            if (line is null)
            {
                continue;
            }

            var manualLabel = await db.Labels
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    lb => lb.AccountId == accId && lb.LineKey == lineKey && lb.Source == LabelSources.Manual,
                    cancellationToken)
                .ConfigureAwait(false);

            if (manualLabel is not null)
            {
                continue;
            }

            var resolved = EffectiveClassificationResolver.Resolve(line, null, [], ctx, confirmedTransfer: null);
            var currentEntry = await db.Entries
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.StatementLineId == line.Id, cancellationToken)
                .ConfigureAwait(false);
            var currentPostings = currentEntry is null
                ? []
                : await db.Postings
                    .AsNoTracking()
                    .Where(p => p.EntryId == currentEntry.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

            var deriveInput = EffectiveClassificationResolver.WithExistingForeignFx(
                line,
                resolved.DeriveInput,
                currentPostings);
            var built = StatementLineDeriver.Derive(deriveInput);

            if (!EffectiveClassificationResolver.DerivedEntriesMatch(currentEntry, currentPostings, built))
            {
                await StatementImportDataOperations
                    .ReplaceDerivedEntryAsync(db, built, now, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async Task<AccountEntity?> FindLoanTargetAccountAsync(
        TrueTallyDbContext db,
        TransferLinkEntity link,
        ClassificationContext ctx,
        CancellationToken cancellationToken)
    {
        var fromLine = await db.StatementLines
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.AccountId == link.FromAccountId && l.LineKey == link.FromLineKey, cancellationToken)
            .ConfigureAwait(false);
        if (fromLine is null)
        {
            return null;
        }

        var entry = await db.Entries
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.StatementLineId == fromLine.Id, cancellationToken)
            .ConfigureAwait(false);
        if (entry is null)
        {
            return null;
        }

        var accountIds = await db.Postings
            .AsNoTracking()
            .Where(p => p.EntryId == entry.Id && p.AccountId != null)
            .Select(static p => p.AccountId!.Value)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var id in accountIds)
        {
            if (ctx.AccountsById.TryGetValue(id, out var acc) && acc.Kind == AccountKinds.MoneyLent)
            {
                return acc;
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<TransferLinkDto>> MapLinkDtosAsync(
        TrueTallyDbContext db,
        IReadOnlyList<TransferLinkEntity> links,
        CancellationToken cancellationToken)
    {
        if (links.Count == 0)
        {
            return [];
        }

        var accountIds = new HashSet<int>();
        var lineKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in links)
        {
            accountIds.Add(link.FromAccountId);
            lineKeys.Add(link.FromLineKey);
            if (link.ToAccountId is int toAcc && link.ToLineKey is { } toKey)
            {
                accountIds.Add(toAcc);
                lineKeys.Add(toKey);
            }
        }

        var accList = accountIds.ToList();
        var keyList = lineKeys.ToList();

        var lines = await db.StatementLines
            .AsNoTracking()
            .Where(l => accList.Contains(l.AccountId) && keyList.Contains(l.LineKey))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var lineDtos = await LineLabelService.MapLineDtosAsync(db, lines, cancellationToken).ConfigureAwait(false);
        var dtoByRef = lineDtos.ToDictionary(static d => (d.AccountId, d.LineKey));
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        var result = new List<TransferLinkDto>(links.Count);
        foreach (var link in links)
        {
            if (!dtoByRef.TryGetValue((link.FromAccountId, link.FromLineKey), out var fromDto))
            {
                continue;
            }

            LineDto? toDto = null;
            if (link.ToAccountId is int toAcc && link.ToLineKey is { } toKey)
            {
                dtoByRef.TryGetValue((toAcc, toKey), out toDto);
            }

            int? waitingDays = null;
            if (link.State == TransferStates.Unmatched
                && DateOnly.TryParseExact(fromDto.PostingDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fromDate))
            {
                waitingDays = Math.Max(0, today.DayNumber - fromDate.DayNumber);
            }

            result.Add(new TransferLinkDto(
                Id: link.Id,
                Kind: link.Kind,
                State: link.State,
                MatchedOn: link.MatchedOn,
                MatchedAmount: link.MatchedAmount is decimal m ? Money.FromDecimal(m).ToApiString() : null,
                From: fromDto,
                To: toDto,
                WaitingDays: waitingDays));
        }

        return result;
    }

    private static (int AccountId, string LineKey) ParseLineRef(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var refEl)
            || refEl.ValueKind != JsonValueKind.Object
            || !refEl.TryGetProperty("accountId", out var accEl)
            || accEl.ValueKind != JsonValueKind.Number
            || !accEl.TryGetInt32(out var accountId)
            || accountId <= 0
            || !refEl.TryGetProperty("lineKey", out var keyEl)
            || keyEl.ValueKind != JsonValueKind.String
            || keyEl.GetString() is not { } lineKey
            || !LineKeyRegex().IsMatch(lineKey))
        {
            var side = propertyName == "from" ? "outflow" : "inflow";
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"Please choose a valid {side} transaction.");
        }

        return (accountId, lineKey);
    }

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex LineKeyRegex();
}
