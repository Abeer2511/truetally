using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Data.Import;

namespace TrueTally.Api.Ledger;

public sealed record CounterpartyDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("ownAccountId")] int? OwnAccountId,
    [property: JsonPropertyName("defaultCategoryId")] int? DefaultCategoryId,
    [property: JsonPropertyName("defaultBucket")] string? DefaultBucket,
    [property: JsonPropertyName("defaultEntryKind")] string? DefaultEntryKind,
    [property: JsonPropertyName("archived")] bool Archived);

public sealed record CounterpartyRuleSplitDto(
    [property: JsonPropertyName("categoryId")] int? CategoryId,
    [property: JsonPropertyName("accountId")] int? AccountId,
    [property: JsonPropertyName("amount")] string? Amount,
    [property: JsonPropertyName("percent")] string? Percent,
    [property: JsonPropertyName("bucket")] string? Bucket);

public sealed record CounterpartyRuleDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("counterpartyId")] int CounterpartyId,
    [property: JsonPropertyName("matchField")] string MatchField,
    [property: JsonPropertyName("pattern")] string Pattern,
    [property: JsonPropertyName("accountId")] int? AccountId,
    [property: JsonPropertyName("direction")] string? Direction,
    [property: JsonPropertyName("amount")] string? Amount,
    [property: JsonPropertyName("priority")] int Priority,
    [property: JsonPropertyName("effectiveFrom")] string? EffectiveFrom,
    [property: JsonPropertyName("retired")] bool Retired,
    [property: JsonPropertyName("isSystem")] bool IsSystem,
    [property: JsonPropertyName("splitMode")] string? SplitMode,
    [property: JsonPropertyName("splits")] IReadOnlyList<CounterpartyRuleSplitDto> Splits);

public sealed record RulePreviewDto(
    [property: JsonPropertyName("matchedLines")] int MatchedLines,
    [property: JsonPropertyName("matchedAmount")] string MatchedAmount,
    [property: JsonPropertyName("overriddenByManual")] int OverriddenByManual,
    [property: JsonPropertyName("sample")] IReadOnlyList<Endpoints.LineDto> Sample);

public sealed class CounterpartyService(
    IDbContextFactory<TrueTallyDbContext> dbFactory,
    TimeProvider timeProvider,
    Serilog.ILogger logger,
    IServiceProvider serviceProvider)
{
    private static readonly HashSet<string> AllowedDefaultEntryKinds = new(StringComparer.Ordinal)
    {
        EntryKinds.Spend,
        EntryKinds.Income,
        EntryKinds.Transfer,
        EntryKinds.CardPayment,
        EntryKinds.Investment,
        EntryKinds.Refund,
    };

    private sealed record ParsedRuleSplitInput(
        int? CategoryId,
        int? AccountId,
        Money? Amount,
        decimal? Percent,
        string? Bucket);

    private sealed record ParsedRuleInput(
        int CounterpartyId,
        string MatchField,
        string Pattern,
        int? AccountId,
        string? Direction,
        Money? Amount,
        int Priority,
        DateOnly? AppliesFrom,
        string? SplitMode,
        IReadOnlyList<ParsedRuleSplitInput> Splits);

    public async Task<IReadOnlyList<CounterpartyDto>> ListCounterpartiesAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var items = await db.Counterparties
            .AsNoTracking()
            .OrderBy(static c => c.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return items.Select(ToDto).ToList();
    }

    public async Task<CounterpartyDto> CreateCounterpartyAsync(
        JsonElement body,
        CancellationToken cancellationToken)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.InvalidRequestFormat);
        }

        if (!body.TryGetProperty("displayName", out var nameEl)
            || nameEl.ValueKind != JsonValueKind.String
            || nameEl.GetString()?.Trim() is not { } displayName
            || displayName.Length is < 1 or > 100)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Counterparty name must be between 1 and 100 characters.");
        }

        if (!body.TryGetProperty("kind", out var kindEl)
            || kindEl.ValueKind != JsonValueKind.String
            || kindEl.GetString() is not { } kind
            || !CounterpartyKinds.All.Contains(kind))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose a valid counterparty kind.");
        }

        var ownAccountId = ParseOptionalPositiveInt(body, "ownAccountId");
        var defaultCategoryId = ParseOptionalPositiveInt(body, "defaultCategoryId");
        var defaultBucket = ParseOptionalNullableBucket(body, "defaultBucket");
        var defaultEntryKind = ParseOptionalDefaultEntryKind(body, "defaultEntryKind");

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await ValidateCounterpartyTargetsAsync(db, kind, ownAccountId, defaultCategoryId, defaultBucket, defaultEntryKind, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var entity = new CounterpartyEntity
        {
            DisplayName = displayName,
            Kind = kind,
            OwnAccountId = ownAccountId,
            DefaultCategoryId = defaultCategoryId,
            DefaultBucket = defaultBucket,
            DefaultEntryKind = defaultEntryKind,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        db.Counterparties.Add(entity);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "counterparty.create",
            SubjectTable = "counterparties",
            SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new
            {
                entity.Id,
                entity.Kind,
                entity.OwnAccountId,
                entity.DefaultCategoryId,
                entity.DefaultBucket,
                entity.DefaultEntryKind,
            }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        logger.Information("Event {EventCode} counterparty {CounterpartyId} kind {Kind}", LogEvents.CounterpartyCreated, entity.Id, entity.Kind);
        return ToDto(entity);
    }

    public async Task<CounterpartyDto> UpdateCounterpartyAsync(
        int counterpartyId,
        JsonElement body,
        CancellationToken cancellationToken)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.InvalidRequestFormat);
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var entity = await db.Counterparties
            .FirstOrDefaultAsync(c => c.Id == counterpartyId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(404, "not_found", "Counterparty not found");

        var oldDefaults = (
            entity.Kind,
            entity.OwnAccountId,
            entity.DefaultCategoryId,
            entity.DefaultBucket,
            entity.DefaultEntryKind,
            Archived: entity.ArchivedAt is not null);

        var newDisplayName = entity.DisplayName;
        if (body.TryGetProperty("displayName", out var nameEl))
        {
            if (nameEl.ValueKind != JsonValueKind.String
                || nameEl.GetString()?.Trim() is not { } trimmed
                || trimmed.Length is < 1 or > 100)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Counterparty name must be between 1 and 100 characters.");
            }

            newDisplayName = trimmed;
        }

        var newKind = entity.Kind;
        if (body.TryGetProperty("kind", out var kindEl))
        {
            if (kindEl.ValueKind != JsonValueKind.String
                || kindEl.GetString() is not { } parsedKind
                || !CounterpartyKinds.All.Contains(parsedKind))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose a valid counterparty kind.");
            }

            newKind = parsedKind;
        }

        var newOwnAccountId = body.TryGetProperty("ownAccountId", out _)
            ? ParseOptionalPositiveInt(body, "ownAccountId")
            : entity.OwnAccountId;
        var newDefaultCategoryId = body.TryGetProperty("defaultCategoryId", out _)
            ? ParseOptionalPositiveInt(body, "defaultCategoryId")
            : entity.DefaultCategoryId;
        var newDefaultBucket = body.TryGetProperty("defaultBucket", out _)
            ? ParseOptionalNullableBucket(body, "defaultBucket")
            : entity.DefaultBucket;
        var newDefaultEntryKind = body.TryGetProperty("defaultEntryKind", out _)
            ? ParseOptionalDefaultEntryKind(body, "defaultEntryKind")
            : entity.DefaultEntryKind;

        DateOnly? appliesFrom = null;
        if (body.TryGetProperty("appliesFrom", out _))
        {
            appliesFrom = ParseAppliesFrom(body, required: false);
        }

        var now = timeProvider.GetUtcNow();
        var newArchivedAt = entity.ArchivedAt;
        if (body.TryGetProperty("archived", out var archivedEl))
        {
            if (archivedEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Archived setting must be true or false.");
            }

            newArchivedAt = archivedEl.GetBoolean() ? (entity.ArchivedAt ?? now) : null;
        }

        await ValidateCounterpartyTargetsAsync(
            db,
            newKind,
            newOwnAccountId,
            newDefaultCategoryId,
            newDefaultBucket,
            newDefaultEntryKind,
            cancellationToken).ConfigureAwait(false);

        var defaultsChanged = !string.Equals(oldDefaults.Kind, newKind, StringComparison.Ordinal)
            || oldDefaults.OwnAccountId != newOwnAccountId
            || oldDefaults.DefaultCategoryId != newDefaultCategoryId
            || !string.Equals(oldDefaults.DefaultBucket, newDefaultBucket, StringComparison.Ordinal)
            || !string.Equals(oldDefaults.DefaultEntryKind, newDefaultEntryKind, StringComparison.Ordinal)
            || oldDefaults.Archived != (newArchivedAt is not null);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        entity.DisplayName = newDisplayName;
        entity.Kind = newKind;
        entity.OwnAccountId = newOwnAccountId;
        entity.DefaultCategoryId = newDefaultCategoryId;
        entity.DefaultBucket = newDefaultBucket;
        entity.DefaultEntryKind = newDefaultEntryKind;
        entity.ArchivedAt = newArchivedAt;
        entity.UpdatedAt = now;

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "counterparty.update",
            SubjectTable = "counterparties",
            SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = JsonSerializer.Serialize(new
            {
                oldDefaults.Kind,
                oldDefaults.OwnAccountId,
                oldDefaults.DefaultCategoryId,
                oldDefaults.DefaultBucket,
                oldDefaults.DefaultEntryKind,
                oldDefaults.Archived,
            }),
            AfterJson = JsonSerializer.Serialize(new
            {
                entity.Kind,
                entity.OwnAccountId,
                entity.DefaultCategoryId,
                entity.DefaultBucket,
                entity.DefaultEntryKind,
                Archived = entity.ArchivedAt is not null,
                AppliesFrom = appliesFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var rederivedCount = 0;
        if (defaultsChanged)
        {
            rederivedCount = await RederiveNonManualLinesAsync(db, appliesFrom, now, cancellationToken)
                .ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (rederivedCount > 0)
        {
            await TryReconcileTransfersAsync(cancellationToken).ConfigureAwait(false);
        }

        logger.Information(
            "Event {EventCode} counterparty {CounterpartyId} rederived {RederivedCount}",
            LogEvents.CounterpartyUpdated,
            entity.Id,
            rederivedCount);

        return ToDto(entity);
    }

    public async Task<IReadOnlyList<CounterpartyRuleDto>> ListRulesAsync(
        int? counterpartyId,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var query = db.CounterpartyRules.AsNoTracking();
        if (counterpartyId is int cpId)
        {
            query = query.Where(r => r.CounterpartyId == cpId);
        }

        var rules = await query
            .OrderBy(static r => r.Priority)
            .ThenByDescending(static r => r.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var ruleIds = rules.Select(static r => r.Id).ToList();
        var splitsByRuleId = ruleIds.Count == 0
            ? new Dictionary<int, List<CounterpartyRuleSplitEntity>>()
            : (await db.CounterpartyRuleSplits
                    .AsNoTracking()
                    .Where(s => ruleIds.Contains(s.RuleId))
                    .OrderBy(static s => s.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static s => s.RuleId)
                .ToDictionary(static g => g.Key, static g => g.ToList());

        return rules
            .Select(r => ToDto(r, splitsByRuleId.GetValueOrDefault(r.Id) ?? []))
            .ToList();
    }

    public async Task<RulePreviewDto> PreviewRuleAsync(
        JsonElement body,
        CancellationToken cancellationToken)
    {
        var parsed = ParseRuleInput(body);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await ValidateRuleTargetsAsync(db, parsed, cancellationToken).ConfigureAwait(false);

        var candidateRule = new MatchableCounterpartyRule(
            Id: int.MaxValue,
            CounterpartyId: parsed.CounterpartyId,
            MatchField: parsed.MatchField,
            Pattern: parsed.Pattern,
            AccountId: parsed.AccountId,
            Direction: parsed.Direction,
            Priority: parsed.Priority,
            EffectiveFrom: parsed.AppliesFrom,
            Retired: false,
            CounterpartyArchived: false,
            Amount: parsed.Amount);

        var linesQuery = db.StatementLines.AsNoTracking();
        if (parsed.AccountId is int reqAcc)
        {
            linesQuery = linesQuery.Where(l => l.AccountId == reqAcc);
        }

        if (parsed.Direction is { } reqDir)
        {
            linesQuery = linesQuery.Where(l => l.Direction == reqDir);
        }

        if (parsed.Amount is Money reqAmount)
        {
            linesQuery = linesQuery.Where(l => l.Amount == reqAmount.Amount);
        }

        if (parsed.AppliesFrom is DateOnly fromDate)
        {
            linesQuery = linesQuery.Where(l => l.PostingDate >= fromDate);
        }

        var candidateLines = await linesQuery
            .OrderByDescending(static l => l.PostingDate)
            .ThenByDescending(static l => l.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var matched = candidateLines
            .Where(l => CounterpartyRuleMatcher.Matches(EffectiveClassificationResolver.ToMatchableLine(l), candidateRule))
            .ToList();

        var overriddenByManual = 0;
        if (matched.Count > 0)
        {
            var accountIds = matched.Select(static l => l.AccountId).Distinct().ToList();
            var lineKeys = matched.Select(static l => l.LineKey).Distinct(StringComparer.Ordinal).ToList();

            var manualKeys = (await db.Labels
                    .AsNoTracking()
                    .Where(lb => accountIds.Contains(lb.AccountId)
                        && lineKeys.Contains(lb.LineKey)
                        && lb.Source == LabelSources.Manual)
                    .Select(static lb => new { lb.AccountId, lb.LineKey })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .Select(static x => (x.AccountId, x.LineKey))
                .ToHashSet();

            overriddenByManual = matched.Count(l => manualKeys.Contains((l.AccountId, l.LineKey)));
        }

        var matchedAmount = Money.Sum(matched.Select(static l => Money.FromDecimal(l.Amount)));
        var sampleLines = await LineLabelService
            .MapLineDtosAsync(db, matched, cancellationToken)
            .ConfigureAwait(false);

        return new RulePreviewDto(
            MatchedLines: matched.Count,
            MatchedAmount: matchedAmount.ToApiString(),
            OverriddenByManual: overriddenByManual,
            Sample: sampleLines);
    }

    public async Task<CounterpartyRuleDto> CreateRuleAsync(
        JsonElement body,
        CancellationToken cancellationToken)
    {
        var parsed = ParseRuleInput(body);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await ValidateRuleTargetsAsync(db, parsed, cancellationToken).ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var rule = new CounterpartyRuleEntity
        {
            CounterpartyId = parsed.CounterpartyId,
            MatchField = parsed.MatchField,
            Pattern = parsed.Pattern,
            AccountId = parsed.AccountId,
            Direction = parsed.Direction,
            Amount = parsed.Amount?.Amount,
            SplitMode = parsed.Splits.Count > 0 ? parsed.SplitMode : null,
            Priority = parsed.Priority,
            EffectiveFrom = parsed.AppliesFrom,
            IsSystem = false,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        db.CounterpartyRules.Add(rule);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var createdSplits = new List<CounterpartyRuleSplitEntity>(parsed.Splits.Count);
        foreach (var s in parsed.Splits)
        {
            var splitEntity = new CounterpartyRuleSplitEntity
            {
                RuleId = rule.Id,
                CategoryId = s.CategoryId,
                AccountId = s.AccountId,
                Amount = s.Amount?.Amount,
                Percent = s.Percent,
                Bucket = s.Bucket,
                CreatedAt = now,
            };
            createdSplits.Add(splitEntity);
            db.CounterpartyRuleSplits.Add(splitEntity);
        }

        if (createdSplits.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "rule.create",
            SubjectTable = "counterparty_rules",
            SubjectId = rule.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new
            {
                rule.Id,
                rule.CounterpartyId,
                rule.MatchField,
                rule.AccountId,
                rule.Direction,
                rule.Priority,
                EffectiveFrom = rule.EffectiveFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var rederivedCount = await RederiveNonManualLinesAsync(db, parsed.AppliesFrom, now, cancellationToken)
            .ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (rederivedCount > 0)
        {
            await TryReconcileTransfersAsync(cancellationToken).ConfigureAwait(false);
        }

        logger.Information(
            "Event {EventCode} rule {RuleId} counterparty {CounterpartyId} rederived {RederivedCount}",
            LogEvents.RuleCreated,
            rule.Id,
            rule.CounterpartyId,
            rederivedCount);

        return ToDto(rule, createdSplits);
    }

    public async Task<CounterpartyRuleDto> UpdateRuleAsync(
        int ruleId,
        JsonElement body,
        CancellationToken cancellationToken)
    {
        var parsed = ParseRuleInput(body);

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rule = await db.CounterpartyRules
            .FirstOrDefaultAsync(r => r.Id == ruleId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(404, "not_found", "Counterparty rule not found");

        if (rule.RetiredAt is not null)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Retired rules cannot be edited.");
        }

        await ValidateRuleTargetsAsync(db, parsed, cancellationToken).ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        var oldEffectiveFrom = rule.EffectiveFrom;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var beforeJson = JsonSerializer.Serialize(new
        {
            rule.CounterpartyId,
            rule.MatchField,
            rule.AccountId,
            rule.Direction,
            rule.Priority,
            EffectiveFrom = rule.EffectiveFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        });

        rule.CounterpartyId = parsed.CounterpartyId;
        rule.MatchField = parsed.MatchField;
        rule.Pattern = parsed.Pattern;
        rule.AccountId = parsed.AccountId;
        rule.Direction = parsed.Direction;
        rule.Amount = parsed.Amount?.Amount;
        rule.SplitMode = parsed.Splits.Count > 0 ? parsed.SplitMode : null;
        rule.Priority = parsed.Priority;
        rule.EffectiveFrom = parsed.AppliesFrom;
        rule.UpdatedAt = now;

        var existingSplits = await db.CounterpartyRuleSplits
            .Where(s => s.RuleId == rule.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (existingSplits.Count > 0)
        {
            db.CounterpartyRuleSplits.RemoveRange(existingSplits);
        }

        var newSplits = new List<CounterpartyRuleSplitEntity>(parsed.Splits.Count);
        foreach (var s in parsed.Splits)
        {
            var splitEntity = new CounterpartyRuleSplitEntity
            {
                RuleId = rule.Id,
                CategoryId = s.CategoryId,
                AccountId = s.AccountId,
                Amount = s.Amount?.Amount,
                Percent = s.Percent,
                Bucket = s.Bucket,
                CreatedAt = now,
            };
            newSplits.Add(splitEntity);
            db.CounterpartyRuleSplits.Add(splitEntity);
        }

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "rule.update",
            SubjectTable = "counterparty_rules",
            SubjectId = rule.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = beforeJson,
            AfterJson = JsonSerializer.Serialize(new
            {
                rule.CounterpartyId,
                rule.MatchField,
                rule.AccountId,
                rule.Direction,
                rule.Priority,
                EffectiveFrom = rule.EffectiveFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // D-060: appliesFrom restricts re-derivation to lines on or after that date.
        var rederiveFrom = parsed.AppliesFrom;
        var rederivedCount = await RederiveNonManualLinesAsync(db, rederiveFrom, now, cancellationToken)
            .ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (rederivedCount > 0)
        {
            await TryReconcileTransfersAsync(cancellationToken).ConfigureAwait(false);
        }

        logger.Information(
            "Event {EventCode} rule {RuleId} rederived {RederivedCount}",
            LogEvents.RuleUpdated,
            rule.Id,
            rederivedCount);

        return ToDto(rule, newSplits);
    }

    public async Task RetireRuleAsync(int ruleId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rule = await db.CounterpartyRules
            .FirstOrDefaultAsync(r => r.Id == ruleId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new LineLabelProblemException(404, "not_found", "Counterparty rule not found");

        if (rule.RetiredAt is not null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        rule.RetiredAt = now;
        rule.UpdatedAt = now;

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "rule.retire",
            SubjectTable = "counterparty_rules",
            SubjectId = rule.Id.ToString(CultureInfo.InvariantCulture),
            BeforeJson = JsonSerializer.Serialize(new { Retired = false }),
            AfterJson = JsonSerializer.Serialize(new { Retired = true }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var rederivedCount = await RederiveNonManualLinesAsync(db, rule.EffectiveFrom, now, cancellationToken)
            .ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (rederivedCount > 0)
        {
            await TryReconcileTransfersAsync(cancellationToken).ConfigureAwait(false);
        }

        logger.Information(
            "Event {EventCode} rule {RuleId} rederived {RederivedCount}",
            LogEvents.RuleRetired,
            rule.Id,
            rederivedCount);
    }

    internal async Task<int> RederiveAllLinesInScopeAsync(
        DateOnly? fromDate,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var count = await RederiveNonManualLinesAsync(db, fromDate, timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    private async Task<int> RederiveNonManualLinesAsync(
        TrueTallyDbContext db,
        DateOnly? fromDate,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var ctx = await EffectiveClassificationResolver.LoadContextAsync(db, cancellationToken).ConfigureAwait(false);

        var linesQuery = db.StatementLines.AsNoTracking();
        if (fromDate is DateOnly start)
        {
            linesQuery = linesQuery.Where(l => l.PostingDate >= start);
        }

        var lines = await linesQuery
            .OrderBy(static l => l.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (lines.Count == 0)
        {
            return 0;
        }

        var accountIds = lines.Select(static l => l.AccountId).Distinct().ToList();
        var lineKeys = lines.Select(static l => l.LineKey).Distinct(StringComparer.Ordinal).ToList();
        var lineIds = lines.Select(static l => l.Id).ToList();

        var manualLabelKeys = (await db.Labels
                .AsNoTracking()
                .Where(lb => accountIds.Contains(lb.AccountId)
                    && lineKeys.Contains(lb.LineKey)
                    && lb.Source == LabelSources.Manual)
                .Select(static lb => new { lb.AccountId, lb.LineKey })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Select(static x => (x.AccountId, x.LineKey))
            .ToHashSet();

        var existingEntriesByLineId = await db.Entries
            .AsNoTracking()
            .Where(e => e.StatementLineId != null && lineIds.Contains(e.StatementLineId.Value))
            .ToDictionaryAsync(static e => e.StatementLineId!.Value, cancellationToken)
            .ConfigureAwait(false);

        var entryIds = existingEntriesByLineId.Values.Select(static e => e.Id).ToList();
        var postingsByEntryId = entryIds.Count == 0
            ? new Dictionary<long, List<PostingEntity>>()
            : (await db.Postings
                    .AsNoTracking()
                    .Where(p => entryIds.Contains(p.EntryId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static p => p.EntryId)
                .ToDictionary(static g => g.Key, static g => g.ToList());

        var confirmedLinks = await db.TransferLinks
            .AsNoTracking()
            .Where(tl => tl.State == TransferStates.Confirmed
                && ((accountIds.Contains(tl.FromAccountId) && lineKeys.Contains(tl.FromLineKey))
                    || (tl.ToAccountId != null && tl.ToLineKey != null && accountIds.Contains(tl.ToAccountId.Value) && lineKeys.Contains(tl.ToLineKey))))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var confirmedByLine = new Dictionary<(int AccountId, string LineKey), TransferLinkEntity>();
        foreach (var link in confirmedLinks)
        {
            confirmedByLine.TryAdd((link.FromAccountId, link.FromLineKey), link);
            if (link.ToAccountId is int toAcc && link.ToLineKey is { } toKey)
            {
                confirmedByLine.TryAdd((toAcc, toKey), link);
            }
        }

        var replacedCount = 0;
        foreach (var line in lines)
        {
            // Manual labels always win over rules (S3-04).
            if (manualLabelKeys.Contains((line.AccountId, line.LineKey)))
            {
                continue;
            }

            var confirmedTransfer = confirmedByLine.GetValueOrDefault((line.AccountId, line.LineKey));
            var resolved = EffectiveClassificationResolver.Resolve(
                line,
                manualLabel: null,
                manualSplits: [],
                ctx,
                confirmedTransfer);

            var existingEntry = existingEntriesByLineId.GetValueOrDefault(line.Id);
            IReadOnlyList<PostingEntity> existingPostings = existingEntry is not null
                && postingsByEntryId.TryGetValue(existingEntry.Id, out var list)
                    ? list
                    : [];

            var deriveInput = EffectiveClassificationResolver.WithExistingForeignFx(
                line,
                resolved.DeriveInput,
                existingPostings);
            var built = StatementLineDeriver.Derive(deriveInput);

            if (EffectiveClassificationResolver.DerivedEntriesMatch(existingEntry, existingPostings, built))
            {
                continue;
            }

            var (oldEntryId, newEntryId) = await StatementImportDataOperations
                .ReplaceDerivedEntryAsync(db, built, now, cancellationToken)
                .ConfigureAwait(false);

            replacedCount++;

            if (oldEntryId is long replaced)
            {
                logger.Information(
                    "Event {EventCode} line {LineId} oldEntry {OldEntryId} newEntry {NewEntryId} kind {EntryKind}",
                    LogEvents.DeriverEntryReplaced,
                    line.Id,
                    replaced,
                    newEntryId,
                    built.Kind);
            }
        }

        return replacedCount;
    }

    private async Task TryReconcileTransfersAsync(CancellationToken cancellationToken)
    {
        var matcher = serviceProvider.GetService<TransferMatchingService>();
        if (matcher is not null)
        {
            await matcher.ReconcileAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ValidateCounterpartyTargetsAsync(
        TrueTallyDbContext db,
        string kind,
        int? ownAccountId,
        int? defaultCategoryId,
        string? defaultBucket,
        string? defaultEntryKind,
        CancellationToken cancellationToken)
    {
        if (ownAccountId is int accId)
        {
            var account = await db.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == accId, cancellationToken)
                .ConfigureAwait(false);

            if (account is null || account.ArchivedAt is not null || account.Kind == AccountKinds.Clearing)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected own account was not found, has been archived, or cannot be targeted.");
            }
        }

        if (kind == CounterpartyKinds.OwnAccount && ownAccountId is null)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Select which of your own accounts this counterparty represents.");
        }

        CategoryEntity? category = null;
        if (defaultCategoryId is int catId)
        {
            category = await db.Categories
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == catId, cancellationToken)
                .ConfigureAwait(false);

            if (category is null || category.ArchivedAt is not null)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected default category was not found or has been archived.");
            }
        }

        if (defaultBucket is not null && defaultBucket != Buckets.None)
        {
            if (category is not null && category.Kind != CategoryKinds.Expense)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Only expense categories can have a Need or Want default bucket.");
            }
        }

        if (category is not null && defaultEntryKind is not null)
        {
            var compatible = (defaultEntryKind, category.Kind) switch
            {
                (EntryKinds.Spend, CategoryKinds.Expense or CategoryKinds.Tax) => true,
                (EntryKinds.Income, CategoryKinds.Income) => true,
                (EntryKinds.Refund, CategoryKinds.Expense) => true,
                _ => false,
            };

            if (!compatible)
            {
                throw new LineLabelProblemException(
                    400,
                    "validation_failed",
                    "Validation failed",
                    ApiMessages.DescribeDefaultCategoryMismatch(defaultEntryKind, category.Kind));
            }
        }
    }

    private static async Task ValidateRuleTargetsAsync(
        TrueTallyDbContext db,
        ParsedRuleInput parsed,
        CancellationToken cancellationToken)
    {
        var cpExists = await db.Counterparties
            .AsNoTracking()
            .AnyAsync(c => c.Id == parsed.CounterpartyId && c.ArchivedAt == null, cancellationToken)
            .ConfigureAwait(false);

        if (!cpExists)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected counterparty was not found or has been archived.");
        }

        if (parsed.AccountId is int accId)
        {
            var accExists = await db.Accounts
                .AsNoTracking()
                .AnyAsync(a => a.Id == accId && a.ArchivedAt == null && a.Kind != AccountKinds.Clearing, cancellationToken)
                .ConfigureAwait(false);

            if (!accExists)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected account was not found, has been archived, or cannot be targeted.");
            }
        }

        foreach (var split in parsed.Splits)
        {
            if (split.CategoryId is int catId)
            {
                var catExists = await db.Categories
                    .AsNoTracking()
                    .AnyAsync(c => c.Id == catId && c.ArchivedAt == null, cancellationToken)
                    .ConfigureAwait(false);
                if (!catExists)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "One of the split categories was not found or has been archived.");
                }
            }
            else if (split.AccountId is int splitAccId)
            {
                var splitAcc = await db.Accounts
                    .AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Id == splitAccId && a.ArchivedAt == null, cancellationToken)
                    .ConfigureAwait(false);
                if (splitAcc is null || splitAcc.Kind == AccountKinds.Clearing)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "One of the split target accounts was not found, has been archived, or cannot be targeted.");
                }
            }
        }
    }

    private static ParsedRuleInput ParseRuleInput(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.InvalidRequestFormat);
        }

        if (!root.TryGetProperty("counterpartyId", out var cpEl)
            || cpEl.ValueKind != JsonValueKind.Number
            || !cpEl.TryGetInt32(out var counterpartyId)
            || counterpartyId <= 0)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please select a counterparty.");
        }

        if (!root.TryGetProperty("matchField", out var fieldEl)
            || fieldEl.ValueKind != JsonValueKind.String
            || fieldEl.GetString() is not { } matchField
            || !RuleMatchFields.All.Contains(matchField))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose what field this rule should match on.");
        }

        if (!root.TryGetProperty("pattern", out var patEl)
            || patEl.ValueKind != JsonValueKind.String
            || CounterpartyRuleMatcher.NormalizeText(patEl.GetString()) is not { } pattern
            || pattern.Length is < 1 or > 100)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Match pattern must be between 1 and 100 characters.");
        }

        var accountId = ParseOptionalPositiveInt(root, "accountId");

        string? direction = null;
        if (root.TryGetProperty("direction", out var dirEl) && dirEl.ValueKind != JsonValueKind.Null)
        {
            if (dirEl.ValueKind != JsonValueKind.String
                || dirEl.GetString() is not { } dir
                || !LineDirections.All.Contains(dir))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Direction must be Any, Debit (out), or Credit (in).");
            }

            direction = dir;
        }

        var amount = ParseOptionalPositiveMoney(root, "amount");
        var priority = 100;
        if (root.TryGetProperty("priority", out var prioEl) && prioEl.ValueKind != JsonValueKind.Null)
        {
            if (prioEl.ValueKind != JsonValueKind.Number || !prioEl.TryGetInt32(out priority))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Priority must be a whole number (for example, 100).");
            }
        }

        var appliesFrom = ParseAppliesFrom(root, required: true);
        var (splitMode, splits) = ParseRuleSplits(root, amount);

        return new ParsedRuleInput(counterpartyId, matchField, pattern, accountId, direction, amount, priority, appliesFrom, splitMode, splits);
    }

    private static (string? SplitMode, IReadOnlyList<ParsedRuleSplitInput> Splits) ParseRuleSplits(
        JsonElement root,
        Money? ruleAmount)
    {
        string? splitMode = null;
        if (root.TryGetProperty("splitMode", out var modeEl) && modeEl.ValueKind != JsonValueKind.Null)
        {
            if (modeEl.ValueKind != JsonValueKind.String
                || modeEl.GetString() is not { } modeStr
                || !RuleSplitModes.All.Contains(modeStr))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Split mode must be either Fixed amounts (₹) or Percentages (%).");
            }

            splitMode = modeStr;
        }

        if (!root.TryGetProperty("splits", out var splitsEl) || splitsEl.ValueKind == JsonValueKind.Null)
        {
            return (null, []);
        }

        if (splitsEl.ValueKind != JsonValueKind.Array)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Split lines must be a list.");
        }

        if (splitsEl.GetArrayLength() == 0)
        {
            return (null, []);
        }

        if (splitMode is null)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Choose a split mode (Fixed amounts or Percentages) for your split lines.");
        }

        // Enforce owner rule: without an exact amount lock, splits MUST be by percentage (%).
        if (ruleAmount is null && splitMode == RuleSplitModes.Fixed)
        {
            throw new LineLabelProblemException(
                400,
                "validation_failed",
                "Validation failed",
                "A rule without an exact amount lock can only use percentage splits (%). Set an exact amount above to use fixed ₹ splits.");
        }

        var parsedSplits = new List<ParsedRuleSplitInput>(splitsEl.GetArrayLength());
        foreach (var item in splitsEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each split line must be a valid object.");
            }

            var catId = ParseOptionalPositiveInt(item, "categoryId");
            var accId = ParseOptionalPositiveInt(item, "accountId");
            if ((catId is null) == (accId is null))
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each split line must target either a category or an account (not both).");
            }

            var bucket = ParseOptionalNullableBucket(item, "bucket");
            if (accId is not null && bucket is not null)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Account split lines cannot have a Need or Want bucket.");
            }

            if (splitMode == RuleSplitModes.Fixed)
            {
                var splitAmt = ParseOptionalPositiveMoney(item, "amount")
                    ?? throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each fixed split line needs a positive ₹ amount.");
                if (item.TryGetProperty("percent", out var pEl) && pEl.ValueKind != JsonValueKind.Null)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Fixed ₹ split lines cannot include percentages.");
                }

                parsedSplits.Add(new ParsedRuleSplitInput(catId, accId, splitAmt, null, bucket));
            }
            else
            {
                if (!item.TryGetProperty("percent", out var pctEl)
                    || pctEl.ValueKind != JsonValueKind.String
                    || !decimal.TryParse(pctEl.GetString()?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var pct)
                    || pct <= 0m
                    || pct > 100m
                    || decimal.Round(pct, 2, MidpointRounding.AwayFromZero) != pct)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Each percentage split line must be between 0.01 and 100.00 (up to 2 decimals).");
                }

                if (item.TryGetProperty("amount", out var aEl) && aEl.ValueKind != JsonValueKind.Null)
                {
                    throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Percentage split lines cannot include fixed ₹ amounts.");
                }

                parsedSplits.Add(new ParsedRuleSplitInput(catId, accId, null, pct, bucket));
            }
        }

        if (splitMode == RuleSplitModes.Fixed)
        {
            var sum = Money.Sum(parsedSplits.Select(static s => s.Amount!.Value));
            if (sum != ruleAmount!.Value)
            {
                throw new LineLabelProblemException(
                    400,
                    "validation_failed",
                    "Validation failed",
                    $"Fixed split amounts (₹{sum.ToApiString()}) must add up to the rule's exact amount (₹{ruleAmount.Value.ToApiString()}).");
            }
        }
        else
        {
            var pctSum = parsedSplits.Sum(static s => s.Percent!.Value);
            if (pctSum != CounterpartyRuleSplitAllocator.ExpectedPercentTotal)
            {
                throw new LineLabelProblemException(
                    400,
                    "validation_failed",
                    "Validation failed",
                    $"Percentage splits ({pctSum.ToString("0.00", CultureInfo.InvariantCulture)}%) must add up to 100.00%.");
            }
        }

        return (splitMode, parsedSplits);
    }

    private static DateOnly? ParseAppliesFrom(JsonElement root, bool required)
    {
        if (!root.TryGetProperty("appliesFrom", out var appliesEl))
        {
            if (required)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Choose either All past data or a start date (YYYY-MM-DD).");
            }

            return null;
        }

        if (appliesEl.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (appliesEl.ValueKind == JsonValueKind.String
            && appliesEl.GetString() is { } text
            && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Start date must be a valid date (YYYY-MM-DD) or All past data.");
    }

    private static Money? ParseOptionalPositiveMoney(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.String
            || !Money.TryParse(el.GetString(), out var parsed)
            || !parsed.IsPositive)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Exact amount must be greater than zero (for example, 499.00), or leave it blank.");
        }

        return parsed;
    }

    private static int? ParseOptionalPositiveInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out var value) || value <= 0)
        {
            var friendlyTarget = name switch
            {
                "ownAccountId" => "own account",
                "defaultCategoryId" => "default category",
                "accountId" => "account",
                _ => name,
            };
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"Please choose a valid {friendlyTarget} or leave it empty.");
        }

        return value;
    }

    private static string? ParseOptionalNullableBucket(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.String
            || el.GetString() is not { } bucket
            || !Buckets.All.Contains(bucket))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Default bucket must be Need, Want, or Category default.");
        }

        return bucket;
    }

    private static string? ParseOptionalDefaultEntryKind(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.String
            || el.GetString() is not { } kind
            || !AllowedDefaultEntryKinds.Contains(kind))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Default entry kind must be Spend, Income, Refund, Transfer, Card payment, or Investment.");
        }

        return kind;
    }

    private static CounterpartyDto ToDto(CounterpartyEntity entity) =>
        new(
            Id: entity.Id,
            DisplayName: entity.DisplayName,
            Kind: entity.Kind,
            OwnAccountId: entity.OwnAccountId,
            DefaultCategoryId: entity.DefaultCategoryId,
            DefaultBucket: entity.DefaultBucket,
            DefaultEntryKind: entity.DefaultEntryKind,
            Archived: entity.ArchivedAt is not null);

    private static CounterpartyRuleDto ToDto(
        CounterpartyRuleEntity rule,
        IReadOnlyList<CounterpartyRuleSplitEntity> splits) =>
        new(
            Id: rule.Id,
            CounterpartyId: rule.CounterpartyId,
            MatchField: rule.MatchField,
            Pattern: rule.Pattern,
            AccountId: rule.AccountId,
            Direction: rule.Direction,
            Amount: rule.Amount is decimal amt ? Money.FromDecimal(amt).ToApiString() : null,
            Priority: rule.Priority,
            EffectiveFrom: rule.EffectiveFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Retired: rule.RetiredAt is not null,
            IsSystem: rule.IsSystem,
            SplitMode: rule.SplitMode,
            Splits: splits.Select(static s => new CounterpartyRuleSplitDto(
                CategoryId: s.CategoryId,
                AccountId: s.AccountId,
                Amount: s.Amount is decimal sa ? Money.FromDecimal(sa).ToApiString() : null,
                Percent: s.Percent is decimal sp ? sp.ToString("0.00", CultureInfo.InvariantCulture) : null,
                Bucket: s.Bucket)).ToList());
}
