using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Data.Import;

namespace TrueTally.Api.Ledger;

public sealed class LineLabelProblemException(
    int statusCode,
    string code,
    string title,
    string? detail = null) : Exception(title)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
}

public sealed record ListLinesQuery(
    StatementLineFilter Filter,
    string LabelState,
    string SortBy,
    string SortDir,
    string? Cursor,
    int Limit,
    string? EntryKind = null,
    int? CategoryId = null,
    string? Bucket = null,
    int? Page = null);

public sealed record ListEntriesQuery(
    int? AccountId,
    int? CategoryId,
    string? Kind,
    DateOnly? From,
    DateOnly? To,
    string? Cursor,
    int Limit,
    string? Origin = null,
    string? Search = null,
    string SortBy = "date",
    string SortDir = "desc",
    int? Page = null);

public sealed partial class LineLabelService(
    IDbContextFactory<TrueTallyDbContext> dbFactory,
    TransferMatchingService transferMatchingService,
    TimeProvider timeProvider,
    Serilog.ILogger logger)
{
    public sealed record ParsedSplit(
        int? CategoryId,
        int? AccountId,
        Money Amount,
        string? Bucket);

    public sealed record ParsedLabelInput(
        string? EntryKind,
        int? CounterpartyId,
        int? CategoryId,
        string? Bucket,
        string? Note,
        bool DecideLater,
        IReadOnlyList<ParsedSplit> Splits,
        int? TargetAccountId = null);

    public async Task<LinesPagedResultDto> ListLinesAsync(
        ListLinesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var isDefaultSort = query.SortBy == "date" && query.SortDir == "desc";
        var ascending = query.SortDir == "asc";
        DateOnly? cursorDate = null;
        long cursorId = 0;
        var cursorOffset = 0;

        if (query.Page is null && !string.IsNullOrWhiteSpace(query.Cursor))
        {
            if (isDefaultSort)
            {
                if (!LineDtoMapper.TryDecodeDateIdCursor(query.Cursor, out var d, out var id))
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Could not load that page position. Refresh the list and try again.");
                }

                cursorDate = d;
                cursorId = id;
            }
            else if (!LineDtoMapper.TryDecodeOffsetCursor(query.Cursor, out cursorOffset))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Could not load that page position. Refresh the list and try again.");
            }
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        IQueryable<StatementLineEntity> linesQuery = StatementLineFilterHelper.ApplyFilters(
            db.StatementLines.AsNoTracking(),
            query.Filter);

        linesQuery = query.LabelState switch
        {
            "any" => linesQuery,
            "manual" => linesQuery.Where(l => db.Labels.Any(lb =>
                lb.AccountId == l.AccountId && lb.LineKey == l.LineKey && lb.Source == LabelSources.Manual)),
            "decide_later" => linesQuery.Where(l => db.Labels.Any(lb =>
                lb.AccountId == l.AccountId && lb.LineKey == l.LineKey && lb.Source == LabelSources.Manual && lb.DecideLater)),
            "unlabelled" => linesQuery.Where(l =>
                !db.Labels.Any(lb => lb.AccountId == l.AccountId && lb.LineKey == l.LineKey && lb.Source == LabelSources.Manual)
                || db.Labels.Any(lb =>
                    lb.AccountId == l.AccountId
                    && lb.LineKey == l.LineKey
                    && lb.Source == LabelSources.Manual
                    && (lb.EntryKind == EntryKinds.Unclassified || (lb.EntryKind == null && lb.CategoryId == null))
                    && !db.LabelSplits.Any(sp => sp.LabelId == lb.Id))),
            "ruled" => linesQuery.Where(l =>
                !db.Labels.Any(lb => lb.AccountId == l.AccountId && lb.LineKey == l.LineKey && lb.Source == LabelSources.Manual)),
            _ => throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose a valid label state filter."),
        };

        var needsClassificationFilter = query.EntryKind is not null
            || query.CategoryId is not null
            || query.Bucket is not null;
        var needsRuledFilter = query.LabelState is "ruled" or "unlabelled";
        var needsMappedSort = query.SortBy is "account" or "classification";

        // Fast SQL path when neither rule evaluation, classification filtering, nor mapped sorting is needed.
        if (!needsClassificationFilter && !needsRuledFilter && !needsMappedSort && isDefaultSort)
        {
            var totalCount = await linesQuery.CountAsync(cancellationToken).ConfigureAwait(false);
            var orderedQuery = linesQuery
                .OrderByDescending(static l => l.PostingDate)
                .ThenByDescending(static l => l.Id);

            List<StatementLineEntity> pageEntities;
            if (query.Page is int fastPage)
            {
                pageEntities = await orderedQuery
                    .Skip((fastPage - 1) * query.Limit)
                    .Take(query.Limit + 1)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var cursorFiltered = cursorDate is DateOnly cDate
                    ? linesQuery
                        .Where(l => l.PostingDate < cDate || (l.PostingDate == cDate && l.Id < cursorId))
                        .OrderByDescending(static l => l.PostingDate)
                        .ThenByDescending(static l => l.Id)
                    : orderedQuery;

                pageEntities = await cursorFiltered
                    .Take(query.Limit + 1)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            var fastHasMore = pageEntities.Count > query.Limit;
            if (fastHasMore)
            {
                pageEntities = pageEntities.Take(query.Limit).ToList();
            }

            var fastNextCursor = fastHasMore && pageEntities.Count > 0
                ? LineDtoMapper.EncodeDateIdCursor(pageEntities[^1].PostingDate, pageEntities[^1].Id)
                : null;

            var fastItems = await MapLineDtosAsync(db, pageEntities, cancellationToken).ConfigureAwait(false);
            var resolvedPage = query.Page ?? (query.Cursor is null ? 1 : (int?)null);
            return new LinesPagedResultDto(fastItems, fastNextCursor, totalCount, resolvedPage, query.Limit);
        }

        var candidates = await linesQuery
            .OrderByDescending(static l => l.PostingDate)
            .ThenByDescending(static l => l.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (needsRuledFilter)
        {
            var ctx = await EffectiveClassificationResolver.LoadContextAsync(db, cancellationToken).ConfigureAwait(false);
            candidates = candidates
                .Where(row =>
                {
                    var isAutoClassified = EffectiveClassificationResolver.IsAutoClassifiedByRuleOrParser(row, ctx);
                    return query.LabelState == "ruled" ? isAutoClassified : !isAutoClassified;
                })
                .ToList();
        }

        if (!needsClassificationFilter && !needsMappedSort)
        {
            var sortedEntities = SortEntities(candidates, query.SortBy, ascending);
            var entityTotal = sortedEntities.Count;
            var offset = query.Page is int p ? (p - 1) * query.Limit : cursorOffset;

            IEnumerable<StatementLineEntity> window = isDefaultSort && query.Page is null && cursorDate is DateOnly cDate
                ? sortedEntities.Where(l => l.PostingDate < cDate || (l.PostingDate == cDate && l.Id < cursorId))
                : sortedEntities.Skip(offset);

            var pageSlice = window.Take(query.Limit + 1).ToList();
            var hasMore = pageSlice.Count > query.Limit;
            if (hasMore)
            {
                pageSlice = pageSlice.Take(query.Limit).ToList();
            }

            string? entityNextCursor = null;
            if (hasMore && pageSlice.Count > 0)
            {
                entityNextCursor = isDefaultSort
                    ? LineDtoMapper.EncodeDateIdCursor(pageSlice[^1].PostingDate, pageSlice[^1].Id)
                    : LineDtoMapper.EncodeOffsetCursor(offset + query.Limit);
            }

            var pageDtos = await MapLineDtosAsync(db, pageSlice, cancellationToken).ConfigureAwait(false);
            var resolvedPage = query.Page ?? (query.Cursor is null ? 1 : (int?)null);
            return new LinesPagedResultDto(pageDtos, entityNextCursor, entityTotal, resolvedPage, query.Limit);
        }

        // Full classification filter and/or mapped sort path.
        var entityLookup = candidates.ToDictionary(static l => (l.AccountId, l.LineKey), static l => (l.PostingDate, l.Id));
        var allMapped = await MapLineDtosAsync(db, candidates, cancellationToken).ConfigureAwait(false);
        if (needsClassificationFilter)
        {
            allMapped = allMapped.Where(d => MatchesClassificationFilter(d, query)).ToList();
        }

        var mappedTotal = allMapped.Count;
        IReadOnlyDictionary<int, string> accountNames = query.SortBy == "account"
            ? await db.Accounts.AsNoTracking().ToDictionaryAsync(static a => a.Id, static a => a.Name, cancellationToken).ConfigureAwait(false)
            : new Dictionary<int, string>();
        IReadOnlyDictionary<int, string> categoryNames = query.SortBy == "classification"
            ? await db.Categories.AsNoTracking().ToDictionaryAsync(static c => c.Id, static c => c.Name, cancellationToken).ConfigureAwait(false)
            : new Dictionary<int, string>();

        var sortedMapped = SortMappedDtos(allMapped, query.SortBy, ascending, accountNames, categoryNames);
        var mappedOffset = query.Page is int mappedPage ? (mappedPage - 1) * query.Limit : cursorOffset;

        IEnumerable<LineDto> mappedWindow = isDefaultSort && query.Page is null && cursorDate is DateOnly mappedCursorDate
            ? sortedMapped.Where(d =>
            {
                var meta = entityLookup[(d.AccountId, d.LineKey)];
                return meta.PostingDate < mappedCursorDate || (meta.PostingDate == mappedCursorDate && meta.Id < cursorId);
            })
            : sortedMapped.Skip(mappedOffset);

        var mappedSlice = mappedWindow.Take(query.Limit + 1).ToList();
        var mappedHasMore = mappedSlice.Count > query.Limit;
        if (mappedHasMore)
        {
            mappedSlice = mappedSlice.Take(query.Limit).ToList();
        }

        string? mappedNextCursor = null;
        if (mappedHasMore && mappedSlice.Count > 0)
        {
            if (isDefaultSort)
            {
                var lastMeta = entityLookup[(mappedSlice[^1].AccountId, mappedSlice[^1].LineKey)];
                mappedNextCursor = LineDtoMapper.EncodeDateIdCursor(lastMeta.PostingDate, lastMeta.Id);
            }
            else
            {
                mappedNextCursor = LineDtoMapper.EncodeOffsetCursor(mappedOffset + query.Limit);
            }
        }

        var finalPage = query.Page ?? (query.Cursor is null ? 1 : (int?)null);
        return new LinesPagedResultDto(mappedSlice, mappedNextCursor, mappedTotal, finalPage, query.Limit);
    }

    private static bool MatchesClassificationFilter(LineDto dto, ListLinesQuery query)
    {
        if (query.EntryKind is not null
            && !string.Equals(dto.EntryKind, query.EntryKind, StringComparison.Ordinal))
        {
            return false;
        }

        if (query.CategoryId is int catId
            && dto.CategoryId != catId
            && !dto.Splits.Any(s => s.CategoryId == catId))
        {
            return false;
        }

        if (query.Bucket is not null
            && !string.Equals(dto.Bucket, query.Bucket, StringComparison.Ordinal)
            && !dto.Splits.Any(s => string.Equals(s.Bucket, query.Bucket, StringComparison.Ordinal)))
        {
            return false;
        }

        return true;
    }

    private static List<StatementLineEntity> SortEntities(
        List<StatementLineEntity> candidates,
        string sortBy,
        bool ascending) =>
        (sortBy switch
        {
            "date" => ascending
                ? candidates.OrderBy(static l => l.PostingDate).ThenBy(static l => l.Id)
                : candidates.OrderByDescending(static l => l.PostingDate).ThenByDescending(static l => l.Id),
            "description" => ascending
                ? candidates.OrderBy(static l => l.Description, StringComparer.OrdinalIgnoreCase).ThenByDescending(static l => l.PostingDate).ThenByDescending(static l => l.Id)
                : candidates.OrderByDescending(static l => l.Description, StringComparer.OrdinalIgnoreCase).ThenByDescending(static l => l.PostingDate).ThenByDescending(static l => l.Id),
            "amount" => ascending
                ? candidates.OrderBy(static l => l.Direction == LineDirections.Debit ? -l.Amount : l.Amount).ThenByDescending(static l => l.PostingDate).ThenByDescending(static l => l.Id)
                : candidates.OrderByDescending(static l => l.Direction == LineDirections.Debit ? -l.Amount : l.Amount).ThenByDescending(static l => l.PostingDate).ThenByDescending(static l => l.Id),
            _ => candidates.AsEnumerable(),
        }).ToList();

    private static List<LineDto> SortMappedDtos(
        List<LineDto> items,
        string sortBy,
        bool ascending,
        IReadOnlyDictionary<int, string> accountNames,
        IReadOnlyDictionary<int, string> categoryNames) =>
        (sortBy switch
        {
            "date" => ascending
                ? items.OrderBy(static l => l.PostingDate, StringComparer.Ordinal)
                : items.OrderByDescending(static l => l.PostingDate, StringComparer.Ordinal),
            "description" => ascending
                ? items.OrderBy(static l => l.Description, StringComparer.OrdinalIgnoreCase)
                : items.OrderByDescending(static l => l.Description, StringComparer.OrdinalIgnoreCase),
            "amount" => ascending
                ? items.OrderBy(static l =>
                {
                    var amt = Money.Parse(l.Amount).Amount;
                    return l.Direction == LineDirections.Debit ? -amt : amt;
                })
                : items.OrderByDescending(static l =>
                {
                    var amt = Money.Parse(l.Amount).Amount;
                    return l.Direction == LineDirections.Debit ? -amt : amt;
                }),
            "account" => ascending
                ? items.OrderBy(l => accountNames.GetValueOrDefault(l.AccountId, string.Empty), StringComparer.OrdinalIgnoreCase)
                : items.OrderByDescending(l => accountNames.GetValueOrDefault(l.AccountId, string.Empty), StringComparer.OrdinalIgnoreCase),
            "classification" => ascending
                ? items.OrderBy(l => FormatClassificationSortKey(l, categoryNames), StringComparer.OrdinalIgnoreCase)
                : items.OrderByDescending(l => FormatClassificationSortKey(l, categoryNames), StringComparer.OrdinalIgnoreCase),
            _ => items.AsEnumerable(),
        }).ToList();

    private static string FormatClassificationSortKey(LineDto line, IReadOnlyDictionary<int, string> categoryNames)
    {
        var categoryPart = line.Splits.Count > 0
            ? $"split {line.Splits.Count}"
            : line.CategoryId is int catId
                ? categoryNames.GetValueOrDefault(catId, string.Empty)
                : string.Empty;
        return $"{line.EntryKind} {categoryPart}".Trim();
    }

    public async Task<LineDto> SetLabelAsync(
        int accountId,
        string lineKey,
        JsonElement body,
        CancellationToken cancellationToken)
    {
        ValidateLineKeyFormat(lineKey);
        var parsed = ParseLabelInput(body);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var line = await db.StatementLines
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.AccountId == accountId && l.LineKey == lineKey, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(404, "not_found", "Statement line not found");

        var categoriesById = await db.Categories
            .AsNoTracking()
            .ToDictionaryAsync(static c => c.Id, cancellationToken)
            .ConfigureAwait(false);
        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);
        var counterpartiesById = await db.Counterparties
            .AsNoTracking()
            .ToDictionaryAsync(static cp => cp.Id, cancellationToken)
            .ConfigureAwait(false);
        var systemContext = await StatementImportDataOperations
            .LoadDerivedSystemContextAsync(db, cancellationToken)
            .ConfigureAwait(false);

        var preservedSplitAccountIds = await LoadPreservedSplitAccountIdsAsync(
                db,
                line.AccountId,
                line.LineKey,
                cancellationToken)
            .ConfigureAwait(false);

        var resolved = ValidateAndResolveForLine(
            line,
            parsed,
            categoriesById,
            accountsById,
            counterpartiesById,
            systemContext,
            preservedSplitAccountIds);

        var now = timeProvider.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var (oldEntryId, newEntryId, derivedKind) = await ApplyLabelAndRederiveAsync(
            db,
            line,
            parsed,
            resolved,
            now,
            cancellationToken).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        await transferMatchingService.ReconcileAsync(cancellationToken).ConfigureAwait(false);

        LogLabelAndDerivation(line, oldEntryId, newEntryId, derivedKind);

        var mapped = await MapLineDtosAsync(db, [line], cancellationToken).ConfigureAwait(false);
        return mapped[0];
    }

    public async Task<LineDto> ClearLabelAsync(
        int accountId,
        string lineKey,
        CancellationToken cancellationToken)
    {
        ValidateLineKeyFormat(lineKey);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var line = await db.StatementLines
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.AccountId == accountId && l.LineKey == lineKey, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(404, "not_found", "Statement line not found");

        var classificationContext = await EffectiveClassificationResolver
            .LoadContextAsync(db, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        long? oldEntryId = null;
        long? newEntryId = null;
        string derivedKind = EntryKinds.Unclassified;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var existingLabel = await db.Labels
            .FirstOrDefaultAsync(
                l => l.AccountId == accountId && l.LineKey == lineKey && l.Source == LabelSources.Manual,
                cancellationToken)
            .ConfigureAwait(false);

        if (existingLabel is not null)
        {
            var existingSplits = await db.LabelSplits
                .Where(s => s.LabelId == existingLabel.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            db.LabelSplits.RemoveRange(existingSplits);
            db.Labels.Remove(existingLabel);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "label.clear",
                SubjectTable = "labels",
                SubjectId = $"{accountId}:{lineKey}",
                BeforeJson = JsonSerializer.Serialize(new
                {
                    existingLabel.Id,
                    existingLabel.EntryKind,
                    existingLabel.CategoryId,
                    existingLabel.CounterpartyId,
                    existingLabel.Bucket,
                    existingLabel.DecideLater,
                    SplitCount = existingSplits.Count,
                }),
                AfterJson = null,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var resolved = EffectiveClassificationResolver.Resolve(
            line,
            manualLabel: null,
            manualSplits: [],
            classificationContext);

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

        derivedKind = built.Kind;

        if (existingLabel is not null
            || !EffectiveClassificationResolver.DerivedEntriesMatch(currentEntry, currentPostings, built))
        {
            (oldEntryId, newEntryId) = await StatementImportDataOperations
                .ReplaceDerivedEntryAsync(db, built, now, cancellationToken)
                .ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        await transferMatchingService.ReconcileAsync(cancellationToken).ConfigureAwait(false);

        if (existingLabel is not null || newEntryId is not null)
        {
            LogLabelAndDerivation(line, oldEntryId, newEntryId, derivedKind);
        }

        var mapped = await MapLineDtosAsync(db, [line], cancellationToken).ConfigureAwait(false);
        return mapped[0];
    }

    public async Task<BulkLabelResultDto> BulkLabelAsync(
        JsonElement body,
        CancellationToken cancellationToken)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.InvalidRequestFormat);
        }

        if (!body.TryGetProperty("lines", out var linesEl) || linesEl.ValueKind != JsonValueKind.Array)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Select at least one transaction to update.");
        }

        var lineCount = linesEl.GetArrayLength();
        if (lineCount is < 1 or > 1000)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Select between 1 and 1,000 transactions to update at once.");
        }

        if (!body.TryGetProperty("label", out var labelEl) || labelEl.ValueKind != JsonValueKind.Object)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please provide label details.");
        }

        var refs = new List<(int AccountId, string LineKey)>(lineCount);
        var seen = new HashSet<(int AccountId, string LineKey)>();
        foreach (var item in linesEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("accountId", out var accEl)
                || accEl.ValueKind != JsonValueKind.Number
                || !accEl.TryGetInt32(out var accountId)
                || accountId <= 0
                || !item.TryGetProperty("lineKey", out var keyEl)
                || keyEl.ValueKind != JsonValueKind.String
                || keyEl.GetString() is not { } lineKey
                || !LineKeyRegex().IsMatch(lineKey))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "One of the selected transaction references is invalid.");
            }

            if (seen.Add((accountId, lineKey)))
            {
                refs.Add((accountId, lineKey));
            }
        }

        var parsed = ParseLabelInput(labelEl);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var accountIds = refs.Select(static r => r.AccountId).Distinct().ToList();
        var lineKeys = refs.Select(static r => r.LineKey).Distinct(StringComparer.Ordinal).ToList();

        var candidateLines = await db.StatementLines
            .AsNoTracking()
            .Where(l => accountIds.Contains(l.AccountId) && lineKeys.Contains(l.LineKey))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var lineByRef = candidateLines.ToDictionary(static l => (l.AccountId, l.LineKey));
        var targetLines = new List<StatementLineEntity>(refs.Count);
        foreach (var r in refs)
        {
            if (!lineByRef.TryGetValue(r, out var line))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "One or more selected transactions could not be found. Refresh the list and try again.");
            }

            targetLines.Add(line);
        }

        var categoriesById = await db.Categories
            .AsNoTracking()
            .ToDictionaryAsync(static c => c.Id, cancellationToken)
            .ConfigureAwait(false);
        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);
        var counterpartiesById = await db.Counterparties
            .AsNoTracking()
            .ToDictionaryAsync(static cp => cp.Id, cancellationToken)
            .ConfigureAwait(false);
        var systemContext = await StatementImportDataOperations
            .LoadDerivedSystemContextAsync(db, cancellationToken)
            .ConfigureAwait(false);

        var targetAccountIds = targetLines.Select(static l => l.AccountId).Distinct().ToList();
        var targetLineKeys = targetLines.Select(static l => l.LineKey).Distinct(StringComparer.Ordinal).ToList();
        var existingLabels = await db.Labels
            .AsNoTracking()
            .Where(l => targetAccountIds.Contains(l.AccountId)
                && targetLineKeys.Contains(l.LineKey)
                && l.Source == LabelSources.Manual)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var existingLabelIds = existingLabels.Select(static l => l.Id).ToList();
        var splitsByLabelId = existingLabelIds.Count == 0
            ? new Dictionary<int, HashSet<int>>()
            : (await db.LabelSplits
                    .AsNoTracking()
                    .Where(s => existingLabelIds.Contains(s.LabelId) && s.AccountId != null)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static s => s.LabelId)
                .ToDictionary(static g => g.Key, static g => g.Select(static s => s.AccountId!.Value).ToHashSet());
        var preservedByLine = existingLabels.ToDictionary(
            static l => (l.AccountId, l.LineKey),
            l => splitsByLabelId.GetValueOrDefault(l.Id) ?? []);

        var resolvedInputs = new List<StatementLineDeriveInput>(targetLines.Count);
        foreach (var line in targetLines)
        {
            resolvedInputs.Add(ValidateAndResolveForLine(
                line,
                parsed,
                categoriesById,
                accountsById,
                counterpartiesById,
                systemContext,
                preservedByLine.GetValueOrDefault((line.AccountId, line.LineKey))));
        }

        var now = timeProvider.GetUtcNow();
        var logRecords = new List<(StatementLineEntity Line, long? OldEntryId, long NewEntryId, string Kind)>(targetLines.Count);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        for (var i = 0; i < targetLines.Count; i++)
        {
            var line = targetLines[i];
            var (oldEntryId, newEntryId, derivedKind) = await ApplyLabelAndRederiveAsync(
                db,
                line,
                parsed,
                resolvedInputs[i],
                now,
                cancellationToken).ConfigureAwait(false);

            logRecords.Add((line, oldEntryId, newEntryId, derivedKind));
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        await transferMatchingService.ReconcileAsync(cancellationToken).ConfigureAwait(false);

        foreach (var record in logRecords)
        {
            LogLabelAndDerivation(record.Line, record.OldEntryId, record.NewEntryId, record.Kind);
        }

        var mapped = await MapLineDtosAsync(db, targetLines, cancellationToken).ConfigureAwait(false);
        return new BulkLabelResultDto(targetLines.Count, mapped);
    }

    public async Task<EntriesPagedResultDto> ListEntriesAsync(
        ListEntriesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var isDefaultSort = query.SortBy == "date" && query.SortDir == "desc";
        var ascending = query.SortDir == "asc";
        DateOnly? cursorDate = null;
        long cursorId = 0;
        var cursorOffset = 0;

        if (query.Page is null && !string.IsNullOrWhiteSpace(query.Cursor))
        {
            if (isDefaultSort)
            {
                if (!LineDtoMapper.TryDecodeDateIdCursor(query.Cursor, out var d, out var id))
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Could not load that page position. Refresh the list and try again.");
                }

                cursorDate = d;
                cursorId = id;
            }
            else if (!LineDtoMapper.TryDecodeOffsetCursor(query.Cursor, out cursorOffset))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Could not load that page position. Refresh the list and try again.");
            }
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        IQueryable<EntryEntity> entriesQuery = db.Entries.AsNoTracking().Where(static e => e.Posted);

        if (query.AccountId is int accountId)
        {
            entriesQuery = entriesQuery.Where(e =>
                db.Postings.Any(p => p.EntryId == e.Id && p.AccountId == accountId));
        }

        if (query.CategoryId is int categoryId)
        {
            entriesQuery = entriesQuery.Where(e =>
                db.Postings.Any(p => p.EntryId == e.Id && p.CategoryId == categoryId));
        }

        if (!string.IsNullOrWhiteSpace(query.Kind))
        {
            entriesQuery = entriesQuery.Where(e => e.Kind == query.Kind);
        }

        if (!string.IsNullOrWhiteSpace(query.Origin))
        {
            entriesQuery = entriesQuery.Where(e => e.Origin == query.Origin);
        }

        if (query.From is DateOnly fromDate)
        {
            entriesQuery = entriesQuery.Where(e => e.EntryDate >= fromDate);
        }

        if (query.To is DateOnly toDate)
        {
            entriesQuery = entriesQuery.Where(e => e.EntryDate <= toDate);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            entriesQuery = entriesQuery.Where(e =>
                e.Description.Contains(term)
                || db.Postings.Any(p => p.EntryId == e.Id && p.Memo != null && p.Memo.Contains(term)));
        }

        var totalCount = await entriesQuery.CountAsync(cancellationToken).ConfigureAwait(false);

        if (query.SortBy == "amount")
        {
            var allMatching = await entriesQuery
                .OrderByDescending(static e => e.EntryDate)
                .ThenByDescending(static e => e.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var allMapped = await MapEntryDtosAsync(db, allMatching, cancellationToken).ConfigureAwait(false);
            var sortedMapped = (ascending
                ? allMapped.OrderBy(static e => ComputeEntryHeadlineAmount(e))
                : allMapped.OrderByDescending(static e => ComputeEntryHeadlineAmount(e)))
                .ThenByDescending(static e => e.EntryDate, StringComparer.Ordinal)
                .ThenByDescending(static e => e.Id)
                .ToList();

            var offset = query.Page is int pAmt ? (pAmt - 1) * query.Limit : cursorOffset;
            var slice = sortedMapped.Skip(offset).Take(query.Limit + 1).ToList();
            var hasMoreAmt = slice.Count > query.Limit;
            if (hasMoreAmt)
            {
                slice = slice.Take(query.Limit).ToList();
            }

            var nextCursorAmt = hasMoreAmt ? LineDtoMapper.EncodeOffsetCursor(offset + query.Limit) : null;
            var resolvedPageAmt = query.Page ?? (query.Cursor is null ? 1 : (int?)null);
            return new EntriesPagedResultDto(slice, nextCursorAmt, totalCount, resolvedPageAmt, query.Limit);
        }

        IOrderedQueryable<EntryEntity> orderedQuery = query.SortBy switch
        {
            "description" => ascending
                ? entriesQuery.OrderBy(static e => e.Description).ThenByDescending(static e => e.EntryDate).ThenByDescending(static e => e.Id)
                : entriesQuery.OrderByDescending(static e => e.Description).ThenByDescending(static e => e.EntryDate).ThenByDescending(static e => e.Id),
            "kind" => ascending
                ? entriesQuery.OrderBy(static e => e.Kind).ThenByDescending(static e => e.EntryDate).ThenByDescending(static e => e.Id)
                : entriesQuery.OrderByDescending(static e => e.Kind).ThenByDescending(static e => e.EntryDate).ThenByDescending(static e => e.Id),
            _ => ascending
                ? entriesQuery.OrderBy(static e => e.EntryDate).ThenBy(static e => e.Id)
                : entriesQuery.OrderByDescending(static e => e.EntryDate).ThenByDescending(static e => e.Id),
        };

        List<EntryEntity> entries;
        if (query.Page is int pageNum)
        {
            entries = await orderedQuery
                .Skip((pageNum - 1) * query.Limit)
                .Take(query.Limit + 1)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        else if (isDefaultSort && cursorDate is DateOnly cDate)
        {
            entries = await entriesQuery
                .Where(e => e.EntryDate < cDate || (e.EntryDate == cDate && e.Id < cursorId))
                .OrderByDescending(static e => e.EntryDate)
                .ThenByDescending(static e => e.Id)
                .Take(query.Limit + 1)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            entries = await orderedQuery
                .Skip(cursorOffset)
                .Take(query.Limit + 1)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        string? nextCursor = null;
        if (entries.Count > query.Limit)
        {
            entries = entries.Take(query.Limit).ToList();
            if (isDefaultSort && query.Page is null)
            {
                var last = entries[^1];
                nextCursor = LineDtoMapper.EncodeDateIdCursor(last.EntryDate, last.Id);
            }
            else
            {
                var offsetUsed = query.Page is int p ? (p - 1) * query.Limit : cursorOffset;
                nextCursor = LineDtoMapper.EncodeOffsetCursor(offsetUsed + query.Limit);
            }
        }

        var dtos = await MapEntryDtosAsync(db, entries, cancellationToken).ConfigureAwait(false);
        var resolvedPage = query.Page ?? (query.Cursor is null ? 1 : (int?)null);
        return new EntriesPagedResultDto(dtos, nextCursor, totalCount, resolvedPage, query.Limit);
    }

    private static decimal ComputeEntryHeadlineAmount(EntryDto entry)
    {
        decimal total = 0m;
        foreach (var posting in entry.Postings)
        {
            var amt = Money.Parse(posting.Amount).Amount;
            if (amt > 0m)
            {
                total += amt;
            }
        }
        return total;
    }

    public async Task<EntryDto?> GetEntryAsync(long entryId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var entry = await db.Entries
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == entryId && e.Posted, cancellationToken)
            .ConfigureAwait(false);

        if (entry is null)
        {
            return null;
        }

        var dtos = await MapEntryDtosAsync(db, [entry], cancellationToken).ConfigureAwait(false);
        return dtos[0];
    }

    public async Task<EntryDto> CreateManualEntryAsync(
        JsonElement body,
        CancellationToken cancellationToken)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.InvalidRequestFormat);
        }

        if (!body.TryGetProperty("entryDate", out var dateEl)
            || dateEl.ValueKind != JsonValueKind.String
            || !DateOnly.TryParseExact(dateEl.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var entryDate))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please enter a valid date (YYYY-MM-DD).");
        }

        if (!body.TryGetProperty("kind", out var kindEl)
            || kindEl.ValueKind != JsonValueKind.String
            || kindEl.GetString() is not { } kind
            || kind is not (EntryKinds.Adjustment or EntryKinds.OpeningBalance or EntryKinds.Transfer or EntryKinds.Spend or EntryKinds.Income))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose Adjustment, Opening balance, Transfer, Spend, or Income.");
        }

        if (!body.TryGetProperty("description", out var descEl)
            || descEl.ValueKind != JsonValueKind.String
            || descEl.GetString()?.Trim() is not { } description
            || description.Length is < 1 or > 200)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Description must be between 1 and 200 characters.");
        }

        long? reversesEntryId = null;
        if (body.TryGetProperty("reversesEntryId", out var revEl) && revEl.ValueKind != JsonValueKind.Null)
        {
            if (revEl.ValueKind != JsonValueKind.Number || !revEl.TryGetInt64(out var revId) || revId <= 0)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Entry ID to reverse must be a positive whole number.");
            }

            reversesEntryId = revId;
        }

        if (!body.TryGetProperty("postings", out var postingsEl)
            || postingsEl.ValueKind != JsonValueKind.Array
            || postingsEl.GetArrayLength() < 2)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "A manual entry needs at least 2 posting rows.");
        }

        var parsedPostings = new List<(int? AccountId, int? CategoryId, Money Amount, string? Bucket, string? Memo)>();
        foreach (var pEl in postingsEl.EnumerateArray())
        {
            if (pEl.ValueKind != JsonValueKind.Object)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.InvalidRequestFormat);
            }

            var accId = ParseNullableInt(pEl, "accountId");
            var catId = ParseNullableInt(pEl, "categoryId");
            if ((accId is null) == (catId is null))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each posting row must choose either an account or a category.");
            }

            if (!pEl.TryGetProperty("amount", out var amtEl)
                || amtEl.ValueKind != JsonValueKind.String
                || !Money.TryParse(amtEl.GetString(), out var amount)
                || amount.IsZero)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each posting row needs a non-zero amount (for example, 500.00 or -500.00).");
            }

            string? bucket = null;
            if (pEl.TryGetProperty("bucket", out var bEl) && bEl.ValueKind != JsonValueKind.Null)
            {
                if (bEl.ValueKind != JsonValueKind.String
                    || bEl.GetString() is not { } b
                    || !Buckets.All.Contains(b))
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Bucket must be Need, Want, or Category default.");
                }

                bucket = b;
            }

            string? memo = null;
            if (pEl.TryGetProperty("memo", out var mEl) && mEl.ValueKind != JsonValueKind.Null)
            {
                if (mEl.ValueKind != JsonValueKind.String)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Memo must be text.");
                }

                memo = mEl.GetString();
                if (memo is { Length: > 200 })
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Memo cannot be longer than 200 characters.");
                }
            }

            parsedPostings.Add((accId, catId, amount, bucket, memo));
        }

        var sum = Money.Sum(parsedPostings.Select(static p => p.Amount));
        if (!sum.IsZero)
        {
            throw new LineLabelProblemException(
                400,
                "unbalanced_entry",
                "Entry postings must sum to zero",
                "The sum of all posting amounts must equal 0.00.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        if (reversesEntryId is long revTargetId)
        {
            var targetExists = await db.Entries
                .AsNoTracking()
                .AnyAsync(e => e.Id == revTargetId && e.Posted, cancellationToken)
                .ConfigureAwait(false);

            if (!targetExists)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The entry you tried to reverse could not be found.");
            }
        }

        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);

        var categoriesById = await db.Categories
            .AsNoTracking()
            .ToDictionaryAsync(static c => c.Id, cancellationToken)
            .ConfigureAwait(false);

        var builder = EntryBuilder.Create(entryDate, kind, EntryOrigins.Manual, description);
        if (reversesEntryId is long revIdVal)
        {
            builder.Reverses(revIdVal);
        }

        foreach (var p in parsedPostings)
        {
            if (p.AccountId is int aid)
            {
                if (!accountsById.TryGetValue(aid, out var acc) || acc.ArchivedAt is not null)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "One of the selected accounts was not found or has been archived.");
                }

                builder.AddAccountPosting(acc.Id, acc.Kind, p.Amount, p.Bucket, memo: p.Memo);
            }
            else if (p.CategoryId is int cid)
            {
                if (!categoriesById.TryGetValue(cid, out var cat) || cat.ArchivedAt is not null)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "One of the selected categories was not found or has been archived.");
                }

                builder.AddCategoryPosting(cat.Id, cat.Kind, cat.Name, p.Amount, p.Bucket, p.Memo);
            }
        }

        BuiltEntry built;
        try
        {
            built = builder.Build();
        }
        catch (InvalidOperationException ex)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.DescribeManualEntryBuilderError(ex.Message));
        }

        var now = timeProvider.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var entryId = await StatementImportDataOperations
            .InsertPostedDerivedEntryAsync(db, built, now, cancellationToken)
            .ConfigureAwait(false);

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "entry.manual_created",
            SubjectTable = "entries",
            SubjectId = entryId.ToString(CultureInfo.InvariantCulture),
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new
            {
                Id = entryId,
                built.Kind,
                EntryDate = built.EntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                built.ReversesEntryId,
                PostingCount = built.Postings.Count,
            }),
            CreatedAt = now,
        });

        var yearMonth = MonthCoverageService.FormatYearMonth(entryDate);
        var closedMonth = await db.MonthCloses
            .FirstOrDefaultAsync(m => m.YearMonth == yearMonth && m.State == MonthCloseStates.Closed, cancellationToken)
            .ConfigureAwait(false);

        var reopened = false;
        if (closedMonth is not null)
        {
            closedMonth.State = MonthCloseStates.ChangedAfterClose;
            closedMonth.ReopenedAt = now;
            reopened = true;

            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.System,
                Action = "month.reopen",
                SubjectTable = "month_closes",
                SubjectId = yearMonth,
                BeforeJson = JsonSerializer.Serialize(new { State = MonthCloseStates.Closed }),
                AfterJson = JsonSerializer.Serialize(new { State = MonthCloseStates.ChangedAfterClose, EntryId = entryId }),
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (reopened)
        {
            logger.Warning("Event {EventCode} month {YearMonth} entry {EntryId}", LogEvents.MonthReopened, yearMonth, entryId);
        }

        logger.Information("Event {EventCode} entry {EntryId} kind {Kind}", LogEvents.EntryManualCreated, entryId, built.Kind);

        return (await GetEntryAsync(entryId, cancellationToken).ConfigureAwait(false))!;
    }

    public static StatementLineDeriveInput BuildDeriveInputFromLabel(
        StatementLineEntity line,
        string accountKind,
        LabelEntity? label,
        IReadOnlyList<LabelSplitEntity> splits,
        IReadOnlyDictionary<int, CategoryEntity> categoriesById,
        IReadOnlyDictionary<int, AccountEntity> accountsById,
        IReadOnlyDictionary<int, CounterpartyEntity> counterpartiesById,
        DerivedSystemContext systemContext)
    {
        if (label is null)
        {
            return new StatementLineDeriveInput(
                StatementLineId: line.Id,
                AccountId: line.AccountId,
                AccountKind: accountKind,
                PostingDate: line.PostingDate,
                LineAmount: Money.FromDecimal(line.Amount),
                Direction: line.Direction,
                LineDescription: line.Description,
                EffectiveEntryKind: EntryKinds.Unclassified,
                Category: null,
                BucketOverride: null,
                Splits: [],
                System: systemContext);
        }

        CounterpartyEntity? counterparty = null;
        if (label.CounterpartyId is int cpId)
        {
            counterpartiesById.TryGetValue(cpId, out counterparty);
        }

        var effectiveEntryKind = label.EntryKind ?? counterparty?.DefaultEntryKind;
        var effectiveCategoryId = label.CategoryId ?? (splits.Count == 0 ? counterparty?.DefaultCategoryId : null);
        var effectiveBucket = label.Bucket ?? counterparty?.DefaultBucket;

        DerivedCategoryRef? categoryRef = null;
        if (effectiveCategoryId is int catId && categoriesById.TryGetValue(catId, out var cat))
        {
            categoryRef = new DerivedCategoryRef(cat.Id, cat.Kind, cat.Name, cat.DefaultBucket);
        }

        var splitInputs = splits
            .OrderBy(static s => s.Id)
            .Select(s =>
            {
                DerivedCategoryRef? splitCat = null;
                if (s.CategoryId is int scId && categoriesById.TryGetValue(scId, out var sc))
                {
                    splitCat = new DerivedCategoryRef(sc.Id, sc.Kind, sc.Name, sc.DefaultBucket);
                }

                DerivedAccountRef? splitAcc = null;
                if (s.AccountId is int saId && accountsById.TryGetValue(saId, out var sa))
                {
                    splitAcc = new DerivedAccountRef(sa.Id, sa.Kind);
                }

                return new DerivedSplitInput(
                    Category: splitCat,
                    Account: splitAcc,
                    Amount: Money.FromDecimal(s.Amount),
                    BucketOverride: s.Bucket);
            })
            .ToList();

        var useSalaryClearing = counterparty?.Kind == CounterpartyKinds.Employer
            && effectiveEntryKind == EntryKinds.Income
            && line.Direction == LineDirections.Credit
            && label.CategoryId is null
            && splits.Count == 0;

        return new StatementLineDeriveInput(
            StatementLineId: line.Id,
            AccountId: line.AccountId,
            AccountKind: accountKind,
            PostingDate: line.PostingDate,
            LineAmount: Money.FromDecimal(line.Amount),
            Direction: line.Direction,
            LineDescription: line.Description,
            EffectiveEntryKind: effectiveEntryKind,
            Category: categoryRef,
            BucketOverride: effectiveBucket,
            Splits: splitInputs,
            System: systemContext,
            UseSalaryClearing: useSalaryClearing);
    }

    internal static async Task<List<LineDto>> MapLineDtosAsync(
        TrueTallyDbContext db,
        IReadOnlyList<StatementLineEntity> lines,
        CancellationToken cancellationToken)
    {
        if (lines.Count == 0)
        {
            return [];
        }

        var accountIds = lines.Select(static l => l.AccountId).Distinct().ToList();
        var lineKeys = lines.Select(static l => l.LineKey).Distinct(StringComparer.Ordinal).ToList();
        var lineIds = lines.Select(static l => l.Id).ToList();

        var labels = await db.Labels
            .AsNoTracking()
            .Where(lb => accountIds.Contains(lb.AccountId)
                && lineKeys.Contains(lb.LineKey)
                && lb.Source == LabelSources.Manual)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var labelMap = labels.ToDictionary(static lb => (lb.AccountId, lb.LineKey));

        var labelIds = labels.Select(static lb => lb.Id).ToList();
        var splitsByLabelId = labelIds.Count == 0
            ? new Dictionary<int, List<LabelSplitEntity>>()
            : (await db.LabelSplits
                    .AsNoTracking()
                    .Where(s => labelIds.Contains(s.LabelId))
                    .OrderBy(static s => s.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static s => s.LabelId)
                .ToDictionary(static g => g.Key, static g => g.ToList());

        var entryMap = await db.Entries
            .AsNoTracking()
            .Where(e => e.StatementLineId != null && lineIds.Contains(e.StatementLineId.Value))
            .ToDictionaryAsync(static e => e.StatementLineId!.Value, cancellationToken)
            .ConfigureAwait(false);

        var classificationContext = await EffectiveClassificationResolver
            .LoadContextAsync(db, cancellationToken)
            .ConfigureAwait(false);

        var sourceFilenames = await LineDtoMapper
            .LoadSourceFilenamesAsync(db, lines, cancellationToken)
            .ConfigureAwait(false);

        var transferLinks = await db.TransferLinks
            .AsNoTracking()
            .Where(tl =>
                (accountIds.Contains(tl.FromAccountId) && lineKeys.Contains(tl.FromLineKey))
                || (tl.ToAccountId != null && tl.ToLineKey != null && accountIds.Contains(tl.ToAccountId.Value) && lineKeys.Contains(tl.ToLineKey)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var transferStateMap = new Dictionary<(int AccountId, string LineKey), string>();
        foreach (var link in transferLinks.OrderBy(static l => LinkStateRank(l.State)))
        {
            transferStateMap[(link.FromAccountId, link.FromLineKey)] = link.State;
            if (link.ToAccountId is int toAcc && link.ToLineKey is { } toKey)
            {
                transferStateMap[(toAcc, toKey)] = link.State;
            }
        }

        var result = new List<LineDto>(lines.Count);
        foreach (var line in lines)
        {
            var label = labelMap.GetValueOrDefault((line.AccountId, line.LineKey));
            IReadOnlyList<LabelSplitEntity> splits = label is not null && splitsByLabelId.TryGetValue(label.Id, out var list)
                ? list
                : [];
            var entry = entryMap.GetValueOrDefault(line.Id);
            var transferState = transferStateMap.GetValueOrDefault((line.AccountId, line.LineKey));
            var ruleClassification = label is null
                ? EffectiveClassificationResolver.Resolve(line, null, [], classificationContext)
                : null;
            result.Add(LineDtoMapper.ToLineDto(
                line,
                label,
                splits,
                entry,
                classificationContext.CategoriesById,
                transferState,
                ruleClassification,
                sourceFilenames.GetValueOrDefault(line.FirstDocumentId)));
        }

        return result;
    }

    private static int LinkStateRank(string state) => state switch
    {
        TransferStates.Rejected => 0,
        TransferStates.Unmatched => 1,
        TransferStates.Suggested => 2,
        TransferStates.Confirmed => 3,
        _ => 0,
    };

    private static async Task<List<EntryDto>> MapEntryDtosAsync(
        TrueTallyDbContext db,
        IReadOnlyList<EntryEntity> entries,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var entryIds = entries.Select(static e => e.Id).ToList();
        var lineIds = entries
            .Where(static e => e.StatementLineId is not null)
            .Select(static e => e.StatementLineId!.Value)
            .Distinct()
            .ToList();

        var postingsByEntryId = (await db.Postings
                .AsNoTracking()
                .Where(p => entryIds.Contains(p.EntryId))
                .OrderBy(static p => p.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .GroupBy(static p => p.EntryId)
            .ToDictionary(static g => g.Key, static g => (IReadOnlyList<PostingEntity>)g.ToList());

        var lineById = lineIds.Count == 0
            ? new Dictionary<long, StatementLineEntity>()
            : await db.StatementLines
                .AsNoTracking()
                .Where(l => lineIds.Contains(l.Id))
                .ToDictionaryAsync(static l => l.Id, cancellationToken)
                .ConfigureAwait(false);

        var categoriesById = await db.Categories
            .AsNoTracking()
            .ToDictionaryAsync(static c => c.Id, cancellationToken)
            .ConfigureAwait(false);

        return entries.Select(entry =>
        {
            var sourceLine = entry.StatementLineId is long slId ? lineById.GetValueOrDefault(slId) : null;
            var postings = postingsByEntryId.GetValueOrDefault(entry.Id) ?? [];
            return LineDtoMapper.ToEntryDto(entry, sourceLine, postings, categoriesById);
        }).ToList();
    }

    private static async Task<(long? OldEntryId, long NewEntryId, string DerivedKind)> ApplyLabelAndRederiveAsync(
        TrueTallyDbContext db,
        StatementLineEntity line,
        ParsedLabelInput parsed,
        StatementLineDeriveInput deriveInput,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var label = await db.Labels
            .FirstOrDefaultAsync(
                l => l.AccountId == line.AccountId && l.LineKey == line.LineKey && l.Source == LabelSources.Manual,
                cancellationToken)
            .ConfigureAwait(false);

        var resolvedEntryKind = StatementLineDeriver.ResolveEntryKind(deriveInput);

        if (label is null)
        {
            label = new LabelEntity
            {
                AccountId = line.AccountId,
                LineKey = line.LineKey,
                EntryKind = parsed.EntryKind ?? resolvedEntryKind,
                CounterpartyId = parsed.CounterpartyId,
                CategoryId = parsed.CategoryId,
                Bucket = parsed.Bucket,
                Note = parsed.Note,
                DecideLater = parsed.DecideLater,
                Source = LabelSources.Manual,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Labels.Add(label);
        }
        else
        {
            label.EntryKind = parsed.EntryKind ?? resolvedEntryKind;
            label.CounterpartyId = parsed.CounterpartyId;
            label.CategoryId = parsed.CategoryId;
            label.Bucket = parsed.Bucket;
            label.Note = parsed.Note;
            label.DecideLater = parsed.DecideLater;
            label.UpdatedAt = now;

            var oldSplits = await db.LabelSplits
                .Where(s => s.LabelId == label.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (oldSplits.Count > 0)
            {
                db.LabelSplits.RemoveRange(oldSplits);
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        foreach (var split in parsed.Splits)
        {
            db.LabelSplits.Add(new LabelSplitEntity
            {
                LabelId = label.Id,
                CategoryId = split.CategoryId,
                AccountId = split.AccountId,
                Amount = split.Amount.Amount,
                Bucket = split.Bucket,
                CreatedAt = now,
            });
        }

        if (parsed.Splits.Count == 0 && parsed.TargetAccountId is int targetAccId)
        {
            db.LabelSplits.Add(new LabelSplitEntity
            {
                LabelId = label.Id,
                CategoryId = null,
                AccountId = targetAccId,
                Amount = line.Amount,
                Bucket = null,
                CreatedAt = now,
            });
        }

        var persistedSplitCount = parsed.Splits.Count > 0
            ? parsed.Splits.Count
            : parsed.TargetAccountId is not null
                ? 1
                : 0;

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "label.set",
            SubjectTable = "labels",
            SubjectId = $"{line.AccountId}:{line.LineKey}",
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new
            {
                label.Id,
                label.EntryKind,
                label.CategoryId,
                label.CounterpartyId,
                label.Bucket,
                label.DecideLater,
                SplitCount = persistedSplitCount,
            }),
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var fxAwareInput = await EffectiveClassificationResolver
            .WithExistingForeignFxAsync(db, line, deriveInput, cancellationToken)
            .ConfigureAwait(false);
        var built = StatementLineDeriver.Derive(fxAwareInput);
        var (oldEntryId, newEntryId) = await StatementImportDataOperations
            .ReplaceDerivedEntryAsync(db, built, now, cancellationToken)
            .ConfigureAwait(false);

        return (oldEntryId, newEntryId, built.Kind);
    }

    private void LogLabelAndDerivation(
        StatementLineEntity line,
        long? oldEntryId,
        long? newEntryId,
        string derivedKind)
    {
        logger.Information(
            "Event {EventCode} account {AccountId} line {LineId}",
            LogEvents.LabelUpdated,
            line.AccountId,
            line.Id);

        if (oldEntryId is long replaced && newEntryId is long replacement)
        {
            logger.Information(
                "Event {EventCode} line {LineId} oldEntry {OldEntryId} newEntry {NewEntryId} kind {EntryKind}",
                LogEvents.DeriverEntryReplaced,
                line.Id,
                replaced,
                replacement,
                derivedKind);
        }
    }

    private static async Task<HashSet<int>> LoadPreservedSplitAccountIdsAsync(
        TrueTallyDbContext db,
        int accountId,
        string lineKey,
        CancellationToken cancellationToken)
    {
        var existingLabelId = await db.Labels
            .AsNoTracking()
            .Where(l => l.AccountId == accountId && l.LineKey == lineKey && l.Source == LabelSources.Manual)
            .Select(static l => (int?)l.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (existingLabelId is null)
        {
            return [];
        }

        return (await db.LabelSplits
                .AsNoTracking()
                .Where(s => s.LabelId == existingLabelId.Value && s.AccountId != null)
                .Select(static s => s.AccountId!.Value)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToHashSet();
    }

    private static StatementLineDeriveInput ValidateAndResolveForLine(
        StatementLineEntity line,
        ParsedLabelInput parsed,
        IReadOnlyDictionary<int, CategoryEntity> categoriesById,
        IReadOnlyDictionary<int, AccountEntity> accountsById,
        IReadOnlyDictionary<int, CounterpartyEntity> counterpartiesById,
        DerivedSystemContext systemContext,
        IReadOnlySet<int>? preservedSplitAccountIds = null)
    {
        if (!accountsById.TryGetValue(line.AccountId, out var lineAccount))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The account for this transaction could not be found.");
        }

        CounterpartyEntity? counterparty = null;
        if (parsed.CounterpartyId is int cpId && !counterpartiesById.TryGetValue(cpId, out counterparty))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected counterparty could not be found.");
        }

        if (parsed.Splits.Count > 0 && parsed.CategoryId is not null)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Choose either a single category or split rows, not both.");
        }

        if (parsed.TargetAccountId is not null && (parsed.Splits.Count > 0 || parsed.CategoryId is not null))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Choose either a target account, a category, or split rows.");
        }

        CategoryEntity? topCategory = null;
        if (parsed.CategoryId is int catId)
        {
            if (!categoriesById.TryGetValue(catId, out topCategory) || topCategory.ArchivedAt is not null)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected category was not found or has been archived.");
            }
        }

        var lineMoney = Money.FromDecimal(line.Amount);

        if (parsed.Splits.Count > 0)
        {
            var splitTotal = Money.Sum(parsed.Splits.Select(static s => s.Amount));
            if (splitTotal != lineMoney)
            {
                throw new LineLabelProblemException(
                    400,
                    "splits_do_not_sum",
                    "Splits do not add up",
                    "The split amounts must add up exactly to the transaction amount.");
            }

            if (parsed.EntryKind is EntryKinds.Unclassified or EntryKinds.CardPayment)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"{ApiMessages.FormatEntryKind(parsed.EntryKind)} entries cannot be split into multiple rows.");
            }
        }

        var effectiveEntryKind = parsed.EntryKind;
        if (effectiveEntryKind is null)
        {
            if (parsed.Splits.Count > 0)
            {
                var hasAccountSplit = parsed.Splits.Any(static s => s.AccountId is not null);
                var hasCategorySplit = parsed.Splits.Any(static s => s.CategoryId is not null);
                var allCategoriesAreIncome = hasCategorySplit && parsed.Splits.All(s =>
                    s.AccountId is not null
                    || (s.CategoryId is int scId
                        && categoriesById.TryGetValue(scId, out var sc)
                        && sc.Kind == CategoryKinds.Income));

                if (line.Direction == LineDirections.Credit && hasAccountSplit && allCategoriesAreIncome)
                {
                    effectiveEntryKind = EntryKinds.Transfer;
                }
                else
                {
                    var firstCategoryId = parsed.Splits.FirstOrDefault(static s => s.CategoryId is not null)?.CategoryId;
                    if (firstCategoryId is int firstCatId && categoriesById.TryGetValue(firstCatId, out var firstCat))
                    {
                        effectiveEntryKind = (line.Direction, firstCat.Kind) switch
                        {
                            (LineDirections.Debit, CategoryKinds.Expense or CategoryKinds.Tax) => EntryKinds.Spend,
                            (LineDirections.Credit, CategoryKinds.Income) => EntryKinds.Income,
                            (LineDirections.Credit, CategoryKinds.Expense) => EntryKinds.Refund,
                            _ => throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.DescribeCategoryForDirectionMismatch(line.Direction, firstCat.Kind)),
                        };
                    }
                    else
                    {
                        effectiveEntryKind = EntryKinds.Transfer;
                    }
                }
            }
            else if (topCategory is not null)
            {
                effectiveEntryKind = (line.Direction, topCategory.Kind) switch
                {
                    (LineDirections.Debit, CategoryKinds.Expense or CategoryKinds.Tax) => EntryKinds.Spend,
                    (LineDirections.Credit, CategoryKinds.Income) => EntryKinds.Income,
                    (LineDirections.Credit, CategoryKinds.Expense) => EntryKinds.Refund,
                    (_, CategoryKinds.Suspense) => EntryKinds.Unclassified,
                    _ => throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.DescribeCategoryForDirectionMismatch(line.Direction, topCategory.Kind)),
                };
            }
            else if (parsed.TargetAccountId is not null)
            {
                effectiveEntryKind = EntryKinds.Transfer;
            }
            else if (parsed.DecideLater)
            {
                effectiveEntryKind = EntryKinds.Unclassified;
            }
            else if (!string.IsNullOrWhiteSpace(counterparty?.DefaultEntryKind))
            {
                effectiveEntryKind = counterparty.DefaultEntryKind;
            }
            else
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose an entry kind, a category, split rows, or Decide later.");
            }
        }

        // Validate bucket compatibility against target categories/entryKind.
        if (parsed.Splits.Count > 0)
        {
            var derivedSplits = new List<DerivedSplitInput>(parsed.Splits.Count);
            foreach (var split in parsed.Splits)
            {
                if (split.CategoryId is int splitCatId)
                {
                    if (!categoriesById.TryGetValue(splitCatId, out var sc) || sc.ArchivedAt is not null)
                    {
                        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "One of the split categories was not found or has been archived.");
                    }

                    if (effectiveEntryKind == EntryKinds.Transfer)
                    {
                        if (line.Direction != LineDirections.Credit || sc.Kind != CategoryKinds.Income)
                        {
                            throw new LineLabelProblemException(
                                400,
                                "validation_failed",
                                "Validation failed",
                                "In a Transfer, only money coming in can be split to an income category such as Interest.");
                        }
                    }
                    else
                    {
                        ValidateCategoryForEntryKindAndDirection(sc, effectiveEntryKind, line.Direction);
                    }

                    ValidateBucketForCategory(sc, split.Bucket);

                    derivedSplits.Add(new DerivedSplitInput(
                        new DerivedCategoryRef(sc.Id, sc.Kind, sc.Name, sc.DefaultBucket),
                        null,
                        split.Amount,
                        split.Bucket));
                }
                else if (split.AccountId is int splitAccId)
                {
                    if (!accountsById.TryGetValue(splitAccId, out var sa)
                        || sa.Kind == AccountKinds.Clearing
                        || (sa.ArchivedAt is not null && !(preservedSplitAccountIds?.Contains(splitAccId) ?? false)))
                    {
                        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "One of the split accounts was not found, has been archived, or cannot be selected.");
                    }

                    if (split.Bucket is not null && split.Bucket != Buckets.None)
                    {
                        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Account split rows cannot have a Need or Want bucket.");
                    }

                    if (effectiveEntryKind == EntryKinds.Spend)
                    {
                        if (line.Direction != LineDirections.Debit || sa.Kind != AccountKinds.MoneyLent)
                        {
                            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Splitting part of a Spend to an account only works for money going out (debit) to a Money lent account.");
                        }
                    }
                    else if (effectiveEntryKind is not (EntryKinds.Transfer or EntryKinds.Investment))
                    {
                        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"{ApiMessages.FormatEntryKind(effectiveEntryKind)} splits cannot target an account.");
                    }

                    derivedSplits.Add(new DerivedSplitInput(
                        null,
                        new DerivedAccountRef(sa.Id, sa.Kind),
                        split.Amount,
                        null));
                }
            }

            if (effectiveEntryKind == EntryKinds.Spend && !derivedSplits.Any(static s => s.Category is not null))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "A Spend split must include at least one expense or tax category row.");
            }

            if (effectiveEntryKind == EntryKinds.Transfer && !derivedSplits.Any(static s => s.Account is not null))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "A Transfer split needs at least one account row.");
            }

            return new StatementLineDeriveInput(
                StatementLineId: line.Id,
                AccountId: line.AccountId,
                AccountKind: lineAccount.Kind,
                PostingDate: line.PostingDate,
                LineAmount: lineMoney,
                Direction: line.Direction,
                LineDescription: line.Description,
                EffectiveEntryKind: effectiveEntryKind,
                Category: null,
                BucketOverride: null,
                Splits: derivedSplits,
                System: systemContext);
        }

        // Single-target label validation.
        if (parsed.TargetAccountId is int targetAccId)
        {
            if (effectiveEntryKind is not (EntryKinds.Transfer or EntryKinds.Investment))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Target account can only be chosen for Transfer or Investment entries.");
            }

            if (!accountsById.TryGetValue(targetAccId, out var targetAcc)
                || targetAcc.Kind == AccountKinds.Clearing
                || (targetAcc.ArchivedAt is not null && !(preservedSplitAccountIds?.Contains(targetAccId) ?? false)))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected target account was not found, has been archived, or cannot be selected.");
            }

            if (targetAccId == line.AccountId)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Target account cannot be the same as the transaction's own account.");
            }

            if (parsed.Bucket is not null && parsed.Bucket != Buckets.None)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"{ApiMessages.FormatEntryKind(effectiveEntryKind)} entries cannot have a Need or Want bucket.");
            }

            return new StatementLineDeriveInput(
                StatementLineId: line.Id,
                AccountId: line.AccountId,
                AccountKind: lineAccount.Kind,
                PostingDate: line.PostingDate,
                LineAmount: lineMoney,
                Direction: line.Direction,
                LineDescription: line.Description,
                EffectiveEntryKind: effectiveEntryKind,
                Category: null,
                BucketOverride: null,
                Splits: [new DerivedSplitInput(null, new DerivedAccountRef(targetAcc.Id, targetAcc.Kind), lineMoney, null)],
                System: systemContext);
        }

        DerivedCategoryRef? resolvedCategory = null;
        if (effectiveEntryKind is EntryKinds.Spend or EntryKinds.Income or EntryKinds.Refund)
        {
            var effectiveCategory = topCategory ?? (counterparty?.DefaultCategoryId is int cpCatId
                ? categoriesById.GetValueOrDefault(cpCatId)
                : null);

            if (effectiveCategory is null)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"Please select a category (or split rows) for {ApiMessages.FormatEntryKind(effectiveEntryKind)}.");
            }

            ValidateCategoryForEntryKindAndDirection(effectiveCategory, effectiveEntryKind, line.Direction);
            ValidateBucketForCategory(effectiveCategory, parsed.Bucket);
            resolvedCategory = new DerivedCategoryRef(
                effectiveCategory.Id,
                effectiveCategory.Kind,
                effectiveCategory.Name,
                effectiveCategory.DefaultBucket);
        }
        else
        {
            if (topCategory is not null && !(effectiveEntryKind == EntryKinds.Unclassified && topCategory.Kind == CategoryKinds.Suspense))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"{ApiMessages.FormatEntryKind(effectiveEntryKind)} entries do not use a category.");
            }

            if (parsed.Bucket is not null && parsed.Bucket != Buckets.None)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"{ApiMessages.FormatEntryKind(effectiveEntryKind)} entries cannot have a Need or Want bucket.");
            }
        }

        return new StatementLineDeriveInput(
            StatementLineId: line.Id,
            AccountId: line.AccountId,
            AccountKind: lineAccount.Kind,
            PostingDate: line.PostingDate,
            LineAmount: lineMoney,
            Direction: line.Direction,
            LineDescription: line.Description,
            EffectiveEntryKind: effectiveEntryKind,
            Category: resolvedCategory,
            BucketOverride: parsed.Bucket,
            Splits: [],
            System: systemContext);
    }

    private static void ValidateCategoryForEntryKindAndDirection(
        CategoryEntity category,
        string entryKind,
        string direction)
    {
        var valid = (entryKind, direction, category.Kind) switch
        {
            (EntryKinds.Spend, LineDirections.Debit, CategoryKinds.Expense or CategoryKinds.Tax) => true,
            (EntryKinds.Income, LineDirections.Credit, CategoryKinds.Income) => true,
            (EntryKinds.Refund, LineDirections.Credit, CategoryKinds.Expense) => true,
            _ => false,
        };

        if (!valid)
        {
            throw new LineLabelProblemException(
                400,
                "validation_failed",
                "Validation failed",
                ApiMessages.DescribeDirectionCategoryMismatch(entryKind, direction, category.Kind));
        }
    }

    private static void ValidateBucketForCategory(CategoryEntity category, string? bucket)
    {
        if (string.IsNullOrWhiteSpace(bucket))
        {
            return;
        }

        if (category.Kind != CategoryKinds.Expense && bucket != Buckets.None)
        {
            throw new LineLabelProblemException(
                400,
                "validation_failed",
                "Validation failed",
                "Only expense categories can use a Need or Want bucket.");
        }

        if (category.Kind == CategoryKinds.Expense && bucket == Buckets.None)
        {
            throw new LineLabelProblemException(
                400,
                "validation_failed",
                "Validation failed",
                "Expense bucket override must be Need or Want.");
        }
    }

    private static void ValidateLineKeyFormat(string lineKey)
    {
        if (string.IsNullOrWhiteSpace(lineKey) || !LineKeyRegex().IsMatch(lineKey))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected transaction reference is invalid.");
        }
    }

    private static ParsedLabelInput ParseLabelInput(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.InvalidRequestFormat);
        }

        string? entryKind = null;
        if (root.TryGetProperty("entryKind", out var kindEl) && kindEl.ValueKind != JsonValueKind.Null)
        {
            if (kindEl.ValueKind != JsonValueKind.String
                || kindEl.GetString() is not { } kind
                || !EntryKinds.All.Contains(kind)
                || kind is EntryKinds.OpeningBalance or EntryKinds.Adjustment)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose a valid entry kind.");
            }

            entryKind = kind;
        }

        int? counterpartyId = ParseNullableInt(root, "counterpartyId");
        int? categoryId = ParseNullableInt(root, "categoryId");
        int? targetAccountId = ParseNullableInt(root, "targetAccountId");

        string? bucket = null;
        if (root.TryGetProperty("bucket", out var bucketEl) && bucketEl.ValueKind != JsonValueKind.Null)
        {
            if (bucketEl.ValueKind != JsonValueKind.String
                || bucketEl.GetString() is not { } b
                || !Buckets.All.Contains(b))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Bucket must be Need, Want, or Category default.");
            }

            bucket = b;
        }

        string? note = null;
        if (root.TryGetProperty("note", out var noteEl) && noteEl.ValueKind != JsonValueKind.Null)
        {
            if (noteEl.ValueKind != JsonValueKind.String)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Note must be text.");
            }

            note = noteEl.GetString();
            if (note is not null && note.Length > 400)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Note cannot be longer than 400 characters.");
            }
        }

        var decideLater = false;
        if (root.TryGetProperty("decideLater", out var dlEl) && dlEl.ValueKind != JsonValueKind.Null)
        {
            if (dlEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Decide later must be true or false.");
            }

            decideLater = dlEl.GetBoolean();
        }

        var splits = new List<ParsedSplit>();
        if (root.TryGetProperty("splits", out var splitsEl) && splitsEl.ValueKind != JsonValueKind.Null)
        {
            if (splitsEl.ValueKind != JsonValueKind.Array)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Split rows must be a valid list.");
            }

            foreach (var splitEl in splitsEl.EnumerateArray())
            {
                if (splitEl.ValueKind != JsonValueKind.Object)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each split row is invalid.");
                }

                var splitCatId = ParseNullableInt(splitEl, "categoryId");
                var splitAccId = ParseNullableInt(splitEl, "accountId");
                if ((splitCatId is null) == (splitAccId is null))
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each split row must choose either a category or an account.");
                }

                if (!splitEl.TryGetProperty("amount", out var amountEl)
                    || amountEl.ValueKind != JsonValueKind.String
                    || !Money.TryParse(amountEl.GetString(), out var splitAmount)
                    || !splitAmount.IsPositive)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each split row amount must be greater than zero (for example, 250.00).");
                }

                string? splitBucket = null;
                if (splitEl.TryGetProperty("bucket", out var sbEl) && sbEl.ValueKind != JsonValueKind.Null)
                {
                    if (sbEl.ValueKind != JsonValueKind.String
                        || sbEl.GetString() is not { } sb
                        || !Buckets.All.Contains(sb))
                    {
                        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Split bucket must be Need, Want, or Default.");
                    }

                    splitBucket = sb;
                }

                splits.Add(new ParsedSplit(splitCatId, splitAccId, splitAmount, splitBucket));
            }
        }

        return new ParsedLabelInput(entryKind, counterpartyId, categoryId, bucket, note, decideLater, splits, targetAccountId);
    }

    private static int? ParseNullableInt(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out var value) || value <= 0)
        {
            var friendlyTarget = propertyName switch
            {
                "categoryId" => "category",
                "accountId" => "account",
                "targetAccountId" => "target account",
                "counterpartyId" => "counterparty",
                _ => propertyName,
            };
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"Please select a valid {friendlyTarget}.");
        }

        return value;
    }

    [GeneratedRegex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex LineKeyRegex();
}
