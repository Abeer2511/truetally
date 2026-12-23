using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Endpoints;

public sealed record InvestmentHoldingDto(
    [property: JsonPropertyName("instrumentId")] int InstrumentId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("symbol")] string? Symbol,
    [property: JsonPropertyName("isin")] string? Isin,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("sector")] string? Sector,
    [property: JsonPropertyName("marketCap")] string? MarketCap,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("accountName")] string AccountName,
    [property: JsonPropertyName("asOf")] string AsOf,
    [property: JsonPropertyName("units")] string? Units,
    [property: JsonPropertyName("price")] string? Price,
    [property: JsonPropertyName("valueInr")] string ValueInr,
    [property: JsonPropertyName("costInr")] string? CostInr,
    [property: JsonPropertyName("costSource")] string CostSource,
    [property: JsonPropertyName("allocatedCostInr")] string? AllocatedCostInr,
    [property: JsonPropertyName("unrealisedGainInr")] string? UnrealisedGainInr,
    [property: JsonPropertyName("unrealisedGainPercent")] double? UnrealisedGainPercent,
    [property: JsonPropertyName("origin")] string Origin,
    [property: JsonPropertyName("previousAsOf")] string? PreviousAsOf,
    [property: JsonPropertyName("previousValueInr")] string? PreviousValueInr,
    [property: JsonPropertyName("valueChangeInr")] string? ValueChangeInr,
    [property: JsonPropertyName("priceChange")] string? PriceChange,
    [property: JsonPropertyName("unitChange")] string? UnitChange,
    [property: JsonPropertyName("activeSipCount")] int ActiveSipCount,
    [property: JsonPropertyName("monthlySipTotal")] string MonthlySipTotal,
    [property: JsonPropertyName("historyCount")] int HistoryCount);

public sealed record InstrumentCostAllocationDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("instrumentId")] int InstrumentId,
    [property: JsonPropertyName("instrumentName")] string InstrumentName,
    [property: JsonPropertyName("sourceAccountId")] int? SourceAccountId,
    [property: JsonPropertyName("sourceAccountName")] string? SourceAccountName,
    [property: JsonPropertyName("allocationDate")] string AllocationDate,
    [property: JsonPropertyName("amountInr")] string AmountInr,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("note")] string? Note);

public sealed record PortfolioPerformancePointDto(
    [property: JsonPropertyName("asOf")] string AsOf,
    [property: JsonPropertyName("totalValueInr")] string TotalValueInr,
    [property: JsonPropertyName("mfValueInr")] string MfValueInr,
    [property: JsonPropertyName("stockValueInr")] string StockValueInr,
    [property: JsonPropertyName("usStockValueInr")] string UsStockValueInr,
    [property: JsonPropertyName("otherValueInr")] string OtherValueInr,
    [property: JsonPropertyName("totalCostInr")] string TotalCostInr,
    [property: JsonPropertyName("costCoveredCount")] int CostCoveredCount,
    [property: JsonPropertyName("holdingsCount")] int HoldingsCount);

public sealed record StockWalletSummaryDto(
    [property: JsonPropertyName("walletAccountId")] int? WalletAccountId,
    [property: JsonPropertyName("walletAccountName")] string? WalletAccountName,
    [property: JsonPropertyName("fundedInr")] string FundedInr,
    [property: JsonPropertyName("allocatedToStocksInr")] string AllocatedToStocksInr,
    [property: JsonPropertyName("unallocatedCashInr")] string UnallocatedCashInr);

public sealed record InvestmentsOverviewDto(
    [property: JsonPropertyName("holdings")] IReadOnlyList<InvestmentHoldingDto> Holdings,
    [property: JsonPropertyName("performance")] IReadOnlyList<PortfolioPerformancePointDto> Performance,
    [property: JsonPropertyName("wallet")] StockWalletSummaryDto Wallet,
    [property: JsonPropertyName("allocations")] IReadOnlyList<InstrumentCostAllocationDto> Allocations);

public sealed record InvestmentSnapshotPointDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("asOf")] string AsOf,
    [property: JsonPropertyName("units")] string? Units,
    [property: JsonPropertyName("price")] string? Price,
    [property: JsonPropertyName("value")] string Value,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("valueInr")] string ValueInr,
    [property: JsonPropertyName("costInr")] string? CostInr,
    [property: JsonPropertyName("unrealisedGainInr")] string? UnrealisedGainInr,
    [property: JsonPropertyName("origin")] string Origin,
    [property: JsonPropertyName("documentId")] int? DocumentId);

public sealed record SipDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("instrumentId")] int InstrumentId,
    [property: JsonPropertyName("instrumentName")] string InstrumentName,
    [property: JsonPropertyName("accountId")] int? AccountId,
    [property: JsonPropertyName("sourceAccountId")] int? SourceAccountId,
    [property: JsonPropertyName("sourceAccountName")] string? SourceAccountName,
    [property: JsonPropertyName("labelPattern")] string LabelPattern,
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("matchExactAmount")] bool MatchExactAmount,
    [property: JsonPropertyName("debitDay")] int? DebitDay,
    [property: JsonPropertyName("frequency")] string Frequency,
    [property: JsonPropertyName("active")] bool Active,
    [property: JsonPropertyName("startDate")] string? StartDate,
    [property: JsonPropertyName("endDate")] string? EndDate,
    [property: JsonPropertyName("matchedLinesCount")] int MatchedLinesCount);

public sealed record MatchedSipLineDto(
    [property: JsonPropertyName("sipId")] int SipId,
    [property: JsonPropertyName("statementLineId")] int StatementLineId,
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("accountName")] string AccountName,
    [property: JsonPropertyName("lineKey")] string LineKey,
    [property: JsonPropertyName("postingDate")] string PostingDate,
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("effectiveEntryKind")] string EffectiveEntryKind,
    [property: JsonPropertyName("sourceDocumentId")] int SourceDocumentId,
    [property: JsonPropertyName("sourceFilename")] string? SourceFilename);

public sealed record InvestmentDetailDto(
    [property: JsonPropertyName("holding")] InvestmentHoldingDto Holding,
    [property: JsonPropertyName("snapshots")] IReadOnlyList<InvestmentSnapshotPointDto> Snapshots,
    [property: JsonPropertyName("allocations")] IReadOnlyList<InstrumentCostAllocationDto> Allocations,
    [property: JsonPropertyName("sips")] IReadOnlyList<SipDto> Sips,
    [property: JsonPropertyName("matchedSipLines")] IReadOnlyList<MatchedSipLineDto> MatchedSipLines);

public static class InvestmentEndpoints
{
    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);

    public static IEndpointRouteBuilder MapInvestmentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/investments", async (
            TrueTallyDbContext db,
            CancellationToken cancellationToken) =>
        {
            var holdings = await BuildAllHoldingsAsync(db, cancellationToken).ConfigureAwait(false);
            return Results.Ok(holdings);
        });

        endpoints.MapGet("/api/investments/overview", async (
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var todayIst = DateOnly.FromDateTime(timeProvider.GetUtcNow().ToOffset(IndiaOffset).DateTime);
            var overview = await BuildOverviewAsync(db, todayIst, cancellationToken).ConfigureAwait(false);
            return Results.Ok(overview);
        });

        endpoints.MapPut("/api/investments/wallet", async (
            HttpContext context,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }

                if (!TryReadOptionalAccountId(root, "accountId", out var accountId, out var accErr))
                {
                    return ApiMessages.ValidationProblem(accErr!);
                }

                if (accountId is int wid)
                {
                    var account = await db.Accounts
                        .AsNoTracking()
                        .FirstOrDefaultAsync(a => a.Id == wid, cancellationToken)
                        .ConfigureAwait(false);
                    if (account is null || account.ArchivedAt is not null || account.Kind != AccountKinds.Investment)
                    {
                        return ApiMessages.ValidationProblem("Select an active Investment account as your broker cash wallet.");
                    }
                }

                var now = timeProvider.GetUtcNow();
                var setting = await db.Settings
                    .FirstOrDefaultAsync(static s => s.Key == PortfolioAnalyticsService.StockWalletAccountSettingKey, cancellationToken)
                    .ConfigureAwait(false);
                var serialized = JsonSerializer.Serialize(accountId);

                if (setting is null)
                {
                    db.Settings.Add(new SettingEntity
                    {
                        Key = PortfolioAnalyticsService.StockWalletAccountSettingKey,
                        ValueJson = serialized,
                        UpdatedAt = now,
                    });
                }
                else
                {
                    setting.ValueJson = serialized;
                    setting.UpdatedAt = now;
                }

                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = LogEvents.StockWalletUpdated,
                    SubjectTable = "settings",
                    SubjectId = PortfolioAnalyticsService.StockWalletAccountSettingKey,
                    BeforeJson = null,
                    AfterJson = JsonSerializer.Serialize(new { accountId }),
                    CreatedAt = now,
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                logger.Information("Event {EventCode} account {AccountId}", LogEvents.StockWalletUpdated, accountId);

                var todayIst = DateOnly.FromDateTime(now.ToOffset(IndiaOffset).DateTime);
                var wallet = await PortfolioAnalyticsService.BuildStockWalletSummaryAsync(db, todayIst, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(wallet);
            }
        });

        endpoints.MapPost("/api/investments/cost-allocations", async (
            HttpContext context,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }

                if (!TryReadInt(root, "instrumentId", out var instrumentId) || instrumentId <= 0)
                {
                    return ApiMessages.ValidationProblem("Please select an instrument.");
                }

                var instrument = await db.Instruments
                    .AsNoTracking()
                    .FirstOrDefaultAsync(i => i.Id == instrumentId, cancellationToken)
                    .ConfigureAwait(false);
                if (instrument is null)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Investment not found");
                }

                if (!TryReadOptionalAccountId(root, "sourceAccountId", out var sourceAccountId, out var accErr))
                {
                    return ApiMessages.ValidationProblem(accErr!);
                }

                if (sourceAccountId is int said)
                {
                    var acc = await db.Accounts
                        .AsNoTracking()
                        .FirstOrDefaultAsync(a => a.Id == said, cancellationToken)
                        .ConfigureAwait(false);
                    if (acc is null || acc.ArchivedAt is not null || acc.Kind == AccountKinds.Clearing)
                    {
                        return ApiMessages.ValidationProblem("Source account must be an active personal account.");
                    }
                }

                if (!TryReadRequiredString(root, "allocationDate", 20, out var rawDate, out var dateErr)
                    || !DateOnly.TryParseExact(rawDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var allocationDate))
                {
                    return ApiMessages.ValidationProblem(dateErr ?? "Allocation date must use YYYY-MM-DD format.");
                }

                if (!TryReadRequiredString(root, "kind", 16, out var kind, out var kindErr)
                    || !CostAllocationKinds.All.Contains(kind))
                {
                    return ApiMessages.ValidationProblem(kindErr ?? "Kind must be initial, buy, sell, or adjustment.");
                }

                if (!TryReadSignedAllocationMoney(root, "amountInr", kind, out var amountInr, out var amtErr))
                {
                    return ApiMessages.ValidationProblem(amtErr!);
                }

                if (!TryReadOptionalTrimmedString(root, "note", 200, out var note, out var noteErr))
                {
                    return ApiMessages.ValidationProblem(noteErr!);
                }

                var now = timeProvider.GetUtcNow();
                var entity = new InstrumentCostAllocationEntity
                {
                    InstrumentId = instrumentId,
                    SourceAccountId = sourceAccountId,
                    AllocationDate = allocationDate,
                    AmountInr = amountInr,
                    Kind = kind,
                    Note = note,
                    CreatedAt = now,
                    UpdatedAt = now,
                };

                db.InstrumentCostAllocations.Add(entity);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = LogEvents.CostAllocationChanged,
                    SubjectTable = "instrument_cost_allocations",
                    SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
                    BeforeJson = null,
                    AfterJson = JsonSerializer.Serialize(new { entity.InstrumentId, entity.SourceAccountId, entity.Kind }),
                    CreatedAt = now,
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                logger.Information(
                    "Event {EventCode} allocation {AllocationId} instrument {InstrumentId} kind {Kind}",
                    LogEvents.CostAllocationChanged,
                    entity.Id,
                    entity.InstrumentId,
                    entity.Kind);

                var instruments = new Dictionary<int, InstrumentEntity> { [instrument.Id] = instrument };
                var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(static a => a.Id, cancellationToken).ConfigureAwait(false);
                return Results.Created($"/api/investments/cost-allocations/{entity.Id}", PortfolioAnalyticsService.ToAllocationDto(entity, instruments, accounts));
            }
        });

        endpoints.MapPost("/api/investments/cost-allocations/bulk", async (
            HttpContext context,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }

                if (!TryReadOptionalAccountId(root, "sourceAccountId", out var sourceAccountId, out var accErr))
                {
                    return ApiMessages.ValidationProblem(accErr!);
                }

                if (sourceAccountId is int said)
                {
                    var acc = await db.Accounts
                        .AsNoTracking()
                        .FirstOrDefaultAsync(a => a.Id == said, cancellationToken)
                        .ConfigureAwait(false);
                    if (acc is null || acc.ArchivedAt is not null || acc.Kind == AccountKinds.Clearing)
                    {
                        return ApiMessages.ValidationProblem("Source account must be an active personal account.");
                    }
                }

                if (!TryReadRequiredString(root, "allocationDate", 20, out var rawDate, out var dateErr)
                    || !DateOnly.TryParseExact(rawDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var allocationDate))
                {
                    return ApiMessages.ValidationProblem(dateErr ?? "Allocation date must use YYYY-MM-DD format.");
                }

                var replaceInitial = root.TryGetProperty("replaceInitialAllocations", out var repEl)
                    && repEl.ValueKind == JsonValueKind.True;

                if (!root.TryGetProperty("items", out var itemsEl) || itemsEl.ValueKind != JsonValueKind.Array || itemsEl.GetArrayLength() == 0)
                {
                    return ApiMessages.ValidationProblem("Include at least one holding in the allocation list.");
                }

                var parsedItems = new List<(
                    int InstrumentId,
                    decimal? AmountInr,
                    string Kind,
                    string? Note,
                    bool HasSector,
                    string? Sector,
                    bool HasMarketCap,
                    string? MarketCap)>();

                foreach (var itemEl in itemsEl.EnumerateArray())
                {
                    if (itemEl.ValueKind != JsonValueKind.Object)
                    {
                        return ApiMessages.ValidationProblem("Every allocation item must be a JSON object.");
                    }

                    if (!TryReadInt(itemEl, "instrumentId", out var instId) || instId <= 0)
                    {
                        return ApiMessages.ValidationProblem("Every item requires a valid instrumentId.");
                    }

                    var kind = CostAllocationKinds.Initial;
                    if (itemEl.TryGetProperty("kind", out var kEl) && kEl.ValueKind != JsonValueKind.Null)
                    {
                        if (kEl.ValueKind != JsonValueKind.String || kEl.GetString() is not { } kStr || !CostAllocationKinds.All.Contains(kStr))
                        {
                            return ApiMessages.ValidationProblem("Allocation item kind must be initial, buy, sell, or adjustment.");
                        }

                        kind = kStr;
                    }

                    decimal? parsedAmount = null;
                    if (itemEl.TryGetProperty("amountInr", out var amtEl) && amtEl.ValueKind == JsonValueKind.String)
                    {
                        var amtRaw = amtEl.GetString();
                        if (!Money.TryParse(amtRaw, out var money))
                        {
                            return ApiMessages.ValidationProblem("Every amount must use two decimal places (for example 15000.00).");
                        }

                        if (!money.IsZero)
                        {
                            if (!ValidateKindAmountSign(kind, money.Amount, out var signErr))
                            {
                                return ApiMessages.ValidationProblem(signErr!);
                            }

                            parsedAmount = money.Amount;
                        }
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Every item requires an amountInr decimal string.");
                    }

                    if (!TryReadOptionalTrimmedString(itemEl, "note", 200, out var note, out var noteErr))
                    {
                        return ApiMessages.ValidationProblem(noteErr!);
                    }

                    var hasSector = itemEl.TryGetProperty("sector", out _);
                    string? sector = null;
                    if (hasSector && !TryReadOptionalTrimmedString(itemEl, "sector", 60, out sector, out var sectorErr))
                    {
                        return ApiMessages.ValidationProblem(sectorErr!);
                    }

                    var hasMarketCap = itemEl.TryGetProperty("marketCap", out var capEl);
                    string? marketCap = null;
                    if (hasMarketCap && capEl.ValueKind != JsonValueKind.Null)
                    {
                        if (capEl.ValueKind != JsonValueKind.String || capEl.GetString() is not { } capStr || !MarketCapTiers.All.Contains(capStr))
                        {
                            return ApiMessages.ValidationProblem("Select a valid market-cap tier or null.");
                        }

                        marketCap = capStr;
                    }

                    parsedItems.Add((instId, parsedAmount, kind, note, hasSector, sector, hasMarketCap, marketCap));
                }

                var distinctInstrumentIds = parsedItems.Select(static x => x.InstrumentId).Distinct().ToList();
                var instrumentsById = await db.Instruments
                    .Where(i => distinctInstrumentIds.Contains(i.Id))
                    .ToDictionaryAsync(static i => i.Id, cancellationToken)
                    .ConfigureAwait(false);

                if (instrumentsById.Count != distinctInstrumentIds.Count)
                {
                    return ApiMessages.ValidationProblem("One or more selected instruments could not be found.");
                }

                var now = timeProvider.GetUtcNow();
                await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

                if (replaceInitial)
                {
                    await db.InstrumentCostAllocations
                        .Where(a => a.Kind == CostAllocationKinds.Initial && distinctInstrumentIds.Contains(a.InstrumentId))
                        .ExecuteDeleteAsync(cancellationToken)
                        .ConfigureAwait(false);
                }

                var insertedCount = 0;
                foreach (var item in parsedItems)
                {
                    var inst = instrumentsById[item.InstrumentId];
                    if (item.HasSector)
                    {
                        inst.Sector = item.Sector;
                        inst.UpdatedAt = now;
                    }

                    if (item.HasMarketCap)
                    {
                        inst.MarketCap = item.MarketCap;
                        inst.UpdatedAt = now;
                    }

                    if (item.AmountInr is decimal amt)
                    {
                        db.InstrumentCostAllocations.Add(new InstrumentCostAllocationEntity
                        {
                            InstrumentId = item.InstrumentId,
                            SourceAccountId = sourceAccountId,
                            AllocationDate = allocationDate,
                            AmountInr = amt,
                            Kind = item.Kind,
                            Note = item.Note,
                            CreatedAt = now,
                            UpdatedAt = now,
                        });
                        insertedCount++;
                    }
                }

                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = LogEvents.CostAllocationChanged,
                    SubjectTable = "instrument_cost_allocations",
                    SubjectId = "bulk",
                    BeforeJson = null,
                    AfterJson = JsonSerializer.Serialize(new
                    {
                        count = insertedCount,
                        sourceAccountId,
                        replaceInitial,
                    }),
                    CreatedAt = now,
                });

                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

                logger.Information(
                    "Event {EventCode} action bulk count {Count} replaceInitial {ReplaceInitial}",
                    LogEvents.CostAllocationChanged,
                    insertedCount,
                    replaceInitial);

                var todayIst = DateOnly.FromDateTime(now.ToOffset(IndiaOffset).DateTime);
                var overview = await BuildOverviewAsync(db, todayIst, cancellationToken).ConfigureAwait(false);
                return Results.Ok(overview);
            }
        });

        endpoints.MapDelete("/api/investments/cost-allocations/{allocationId:int}", async (
            int allocationId,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var entity = await db.InstrumentCostAllocations
                .FirstOrDefaultAsync(a => a.Id == allocationId, cancellationToken)
                .ConfigureAwait(false);
            if (entity is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Cost allocation not found");
            }

            var now = timeProvider.GetUtcNow();
            db.InstrumentCostAllocations.Remove(entity);
            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = LogEvents.CostAllocationChanged,
                SubjectTable = "instrument_cost_allocations",
                SubjectId = allocationId.ToString(CultureInfo.InvariantCulture),
                BeforeJson = JsonSerializer.Serialize(new { entity.InstrumentId, entity.Kind }),
                AfterJson = null,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.Information(
                "Event {EventCode} allocation {AllocationId} action delete",
                LogEvents.CostAllocationChanged,
                allocationId);
            return Results.NoContent();
        });

        endpoints.MapGet("/api/investments/{instrumentId:int}", async (
            int instrumentId,
            TrueTallyDbContext db,
            CancellationToken cancellationToken) =>
        {
            var instrument = await db.Instruments
                .AsNoTracking()
                .FirstOrDefaultAsync(i => i.Id == instrumentId, cancellationToken)
                .ConfigureAwait(false);

            if (instrument is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Investment not found");
            }

            var snapshots = await db.ValuationSnapshots
                .AsNoTracking()
                .Where(v => v.InstrumentId == instrumentId)
                .OrderByDescending(static v => v.AsOf)
                .ThenBy(static v => v.Origin == ValuationOrigins.Statement ? 0 : 1)
                .ThenByDescending(static v => v.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (snapshots.Count == 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "No valuation snapshots found for this investment");
            }

            var accounts = await db.Accounts
                .AsNoTracking()
                .ToDictionaryAsync(static a => a.Id, cancellationToken)
                .ConfigureAwait(false);

            var sips = await db.Sips
                .AsNoTracking()
                .Where(s => s.InstrumentId == instrumentId)
                .OrderByDescending(static s => s.Active)
                .ThenBy(static s => s.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var allocations = await db.InstrumentCostAllocations
                .AsNoTracking()
                .Where(a => a.InstrumentId == instrumentId)
                .OrderByDescending(static a => a.AllocationDate)
                .ThenByDescending(static a => a.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var netAllocatedCost = allocations.Count > 0
                ? decimal.Round(allocations.Sum(static a => a.AmountInr), 2, MidpointRounding.AwayFromZero)
                : (decimal?)null;

            var holding = BuildHoldingDto(instrument, snapshots, accounts, sips, netAllocatedCost);
            var snapshotDtos = snapshots.Select(v =>
            {
                decimal? resolvedCost = v.CostInr;
                if (resolvedCost is null && allocations.Count > 0)
                {
                    var matching = allocations.Where(a => a.AllocationDate <= v.AsOf).ToList();
                    if (matching.Count > 0)
                    {
                        resolvedCost = decimal.Round(matching.Sum(static a => a.AmountInr), 2, MidpointRounding.AwayFromZero);
                    }
                }

                return new InvestmentSnapshotPointDto(
                    Id: v.Id,
                    AsOf: FormatDate(v.AsOf),
                    Units: FormatDecimalOrNull(v.Units, "0.########"),
                    Price: FormatDecimalOrNull(v.Price, "0.######"),
                    Value: v.Value.ToString("0.######", CultureInfo.InvariantCulture),
                    Currency: v.Currency,
                    ValueInr: Money.FromDecimal(v.ValueInr).ToApiString(),
                    CostInr: resolvedCost is decimal c ? Money.FromDecimal(c).ToApiString() : null,
                    UnrealisedGainInr: resolvedCost is decimal cost ? Money.FromDecimal(v.ValueInr - cost).ToApiString() : null,
                    Origin: v.Origin,
                    DocumentId: v.DocumentId);
            }).ToList();

            var instrumentsMap = new Dictionary<int, InstrumentEntity> { [instrument.Id] = instrument };
            var allocationDtos = allocations
                .Select(a => PortfolioAnalyticsService.ToAllocationDto(a, instrumentsMap, accounts))
                .ToList();

            var (sipDtos, matchedLines) = await BuildSipMatchesAsync(
                db,
                sips,
                instrumentsMap,
                accounts,
                includeLines: true,
                cancellationToken).ConfigureAwait(false);

            return Results.Ok(new InvestmentDetailDto(
                Holding: holding,
                Snapshots: snapshotDtos,
                Allocations: allocationDtos,
                Sips: sipDtos,
                MatchedSipLines: matchedLines));
        });

        endpoints.MapPatch("/api/investments/{instrumentId:int}/tags", async (
            int instrumentId,
            HttpContext context,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var instrument = await db.Instruments
                .FirstOrDefaultAsync(i => i.Id == instrumentId, cancellationToken)
                .ConfigureAwait(false);
            if (instrument is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Investment not found");
            }

            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }

                if (root.TryGetProperty("sector", out _))
                {
                    if (!TryReadOptionalTrimmedString(root, "sector", 60, out var sector, out var sectorErr))
                    {
                        return ApiMessages.ValidationProblem(sectorErr!);
                    }

                    instrument.Sector = sector;
                }

                if (root.TryGetProperty("marketCap", out var capEl))
                {
                    if (capEl.ValueKind == JsonValueKind.Null)
                    {
                        instrument.MarketCap = null;
                    }
                    else if (capEl.ValueKind == JsonValueKind.String
                        && capEl.GetString() is { } capStr
                        && MarketCapTiers.All.Contains(capStr))
                    {
                        instrument.MarketCap = capStr;
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Select a valid market-cap tier or null.");
                    }
                }

                var now = timeProvider.GetUtcNow();
                instrument.UpdatedAt = now;
                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = LogEvents.InstrumentTagsUpdated,
                    SubjectTable = "instruments",
                    SubjectId = instrumentId.ToString(CultureInfo.InvariantCulture),
                    BeforeJson = null,
                    AfterJson = JsonSerializer.Serialize(new { instrument.MarketCap }),
                    CreatedAt = now,
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                logger.Information(
                    "Event {EventCode} instrument {InstrumentId}",
                    LogEvents.InstrumentTagsUpdated,
                    instrumentId);

                var snapshots = await db.ValuationSnapshots
                    .AsNoTracking()
                    .Where(v => v.InstrumentId == instrumentId)
                    .OrderByDescending(static v => v.AsOf)
                    .ThenBy(static v => v.Origin == ValuationOrigins.Statement ? 0 : 1)
                    .ThenByDescending(static v => v.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (snapshots.Count == 0)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "No valuation snapshots found for this investment");
                }

                var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(static a => a.Id, cancellationToken).ConfigureAwait(false);
                var sips = await db.Sips.AsNoTracking().Where(s => s.InstrumentId == instrumentId).ToListAsync(cancellationToken).ConfigureAwait(false);
                var allocs = await PortfolioAnalyticsService.LoadInstrumentAllocatedCostsAsync(db, null, cancellationToken).ConfigureAwait(false);
                var allocatedCost = allocs.TryGetValue(instrumentId, out var cVal) ? cVal : (decimal?)null;

                return Results.Ok(BuildHoldingDto(instrument, snapshots, accounts, sips, allocatedCost));
            }
        });

        endpoints.MapGet("/api/sips", async (
            int? instrumentId,
            TrueTallyDbContext db,
            CancellationToken cancellationToken) =>
        {
            var query = db.Sips.AsNoTracking();
            if (instrumentId is int iid)
            {
                query = query.Where(s => s.InstrumentId == iid);
            }

            var sips = await query
                .OrderByDescending(static s => s.Active)
                .ThenBy(static s => s.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var instruments = await db.Instruments
                .AsNoTracking()
                .ToDictionaryAsync(static i => i.Id, cancellationToken)
                .ConfigureAwait(false);

            var accounts = await db.Accounts
                .AsNoTracking()
                .ToDictionaryAsync(static a => a.Id, cancellationToken)
                .ConfigureAwait(false);

            var (sipDtos, _) = await BuildSipMatchesAsync(
                db,
                sips,
                instruments,
                accounts,
                includeLines: false,
                cancellationToken).ConfigureAwait(false);

            return Results.Ok(sipDtos);
        });

        endpoints.MapPost("/api/sips", async (
            HttpContext context,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }

                if (!TryReadInt(root, "instrumentId", out var instrumentId) || instrumentId <= 0)
                {
                    return ApiMessages.ValidationProblem("Please select a mutual fund or ETF.");
                }

                var instrument = await db.Instruments
                    .AsNoTracking()
                    .FirstOrDefaultAsync(i => i.Id == instrumentId, cancellationToken)
                    .ConfigureAwait(false);

                if (instrument is null || instrument.Kind is not (InstrumentKinds.Mf or InstrumentKinds.Etf))
                {
                    return ApiMessages.ValidationProblem("SIPs can only be linked to mutual fund or ETF instruments.");
                }

                if (!TryReadRequiredString(root, "labelPattern", 120, out var labelPattern, out var patternError))
                {
                    return ApiMessages.ValidationProblem(patternError!);
                }

                if (!TryReadPositiveMoney(root, "amount", out var amount, out var amountError))
                {
                    return ApiMessages.ValidationProblem(amountError!);
                }

                if (!TryReadRequiredString(root, "frequency", 12, out var frequency, out var freqError)
                    || !SipFrequencies.All.Contains(frequency))
                {
                    return ApiMessages.ValidationProblem(freqError ?? "Frequency must be weekly, monthly, or quarterly.");
                }

                if (!TryReadOptionalAccountId(root, "accountId", out var accountId, out var accError)
                    || !TryReadOptionalAccountId(root, "sourceAccountId", out var sourceAccountId, out accError))
                {
                    return ApiMessages.ValidationProblem(accError!);
                }

                if (accountId is int aid && !await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == aid, cancellationToken).ConfigureAwait(false))
                {
                    return ApiMessages.ValidationProblem("Holding account not found.");
                }

                if (sourceAccountId is int said && !await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == said, cancellationToken).ConfigureAwait(false))
                {
                    return ApiMessages.ValidationProblem("Source bank account not found.");
                }

                if (!TryReadOptionalDebitDay(root, out var debitDay, out var dayError))
                {
                    return ApiMessages.ValidationProblem(dayError!);
                }

                if (!TryReadOptionalDate(root, "startDate", out var startDate, out _, out var dateError)
                    || !TryReadOptionalDate(root, "endDate", out var endDate, out _, out dateError))
                {
                    return ApiMessages.ValidationProblem(dateError!);
                }

                if (startDate is DateOnly sd && endDate is DateOnly ed && ed < sd)
                {
                    return ApiMessages.ValidationProblem("End date cannot be before start date.");
                }

                var matchExactAmount = !root.TryGetProperty("matchExactAmount", out var matchEl)
                    || matchEl.ValueKind != JsonValueKind.False;
                var active = !root.TryGetProperty("active", out var activeEl)
                    || activeEl.ValueKind != JsonValueKind.False;

                var now = timeProvider.GetUtcNow();
                var entity = new SipEntity
                {
                    InstrumentId = instrumentId,
                    AccountId = accountId,
                    SourceAccountId = sourceAccountId,
                    LabelPattern = labelPattern,
                    Amount = amount,
                    MatchExactAmount = matchExactAmount,
                    DebitDay = debitDay,
                    Frequency = frequency,
                    Active = active,
                    StartDate = startDate,
                    EndDate = endDate,
                    CreatedAt = now,
                    UpdatedAt = now,
                };

                db.Sips.Add(entity);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = LogEvents.SipCreated,
                    SubjectTable = "sips",
                    SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
                    BeforeJson = null,
                    AfterJson = JsonSerializer.Serialize(new
                    {
                        instrumentId = entity.InstrumentId,
                        frequency = entity.Frequency,
                        active = entity.Active,
                    }),
                    CreatedAt = now,
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                logger.Information("Event {EventCode} sip {SipId} instrument {InstrumentId}", LogEvents.SipCreated, entity.Id, entity.InstrumentId);

                var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(static a => a.Id, cancellationToken).ConfigureAwait(false);
                var (dtos, _) = await BuildSipMatchesAsync(
                    db,
                    [entity],
                    new Dictionary<int, InstrumentEntity> { [instrument.Id] = instrument },
                    accounts,
                    includeLines: false,
                    cancellationToken).ConfigureAwait(false);

                return Results.Created($"/api/sips/{entity.Id}", dtos[0]);
            }
        });

        endpoints.MapPatch("/api/sips/{sipId:int}", async (
            int sipId,
            HttpContext context,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var entity = await db.Sips
                .FirstOrDefaultAsync(s => s.Id == sipId, cancellationToken)
                .ConfigureAwait(false);
            if (entity is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "SIP not found");
            }

            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
                }

                if (root.TryGetProperty("sourceAccountId", out _))
                {
                    if (!TryReadOptionalAccountId(root, "sourceAccountId", out var sourceAccountId, out var accError))
                    {
                        return ApiMessages.ValidationProblem(accError!);
                    }

                    if (sourceAccountId is int said && !await db.Accounts.AsNoTracking().AnyAsync(a => a.Id == said, cancellationToken).ConfigureAwait(false))
                    {
                        return ApiMessages.ValidationProblem("Source bank account not found.");
                    }

                    entity.SourceAccountId = sourceAccountId;
                }

                if (root.TryGetProperty("labelPattern", out _))
                {
                    if (!TryReadRequiredString(root, "labelPattern", 120, out var pattern, out var err))
                    {
                        return ApiMessages.ValidationProblem(err!);
                    }

                    entity.LabelPattern = pattern;
                }

                if (root.TryGetProperty("amount", out _))
                {
                    if (!TryReadPositiveMoney(root, "amount", out var amount, out var err))
                    {
                        return ApiMessages.ValidationProblem(err!);
                    }

                    entity.Amount = amount;
                }

                if (root.TryGetProperty("matchExactAmount", out var matchEl))
                {
                    if (matchEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        return ApiMessages.ValidationProblem("matchExactAmount must be true or false.");
                    }

                    entity.MatchExactAmount = matchEl.GetBoolean();
                }

                if (root.TryGetProperty("debitDay", out _))
                {
                    if (!TryReadOptionalDebitDay(root, out var debitDay, out var err))
                    {
                        return ApiMessages.ValidationProblem(err!);
                    }

                    entity.DebitDay = debitDay;
                }

                if (root.TryGetProperty("frequency", out _))
                {
                    if (!TryReadRequiredString(root, "frequency", 12, out var frequency, out var err)
                        || !SipFrequencies.All.Contains(frequency))
                    {
                        return ApiMessages.ValidationProblem(err ?? "Frequency must be weekly, monthly, or quarterly.");
                    }

                    entity.Frequency = frequency;
                }

                if (root.TryGetProperty("active", out var activeEl))
                {
                    if (activeEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        return ApiMessages.ValidationProblem("active must be true or false.");
                    }

                    entity.Active = activeEl.GetBoolean();
                }

                if (root.TryGetProperty("startDate", out _))
                {
                    if (!TryReadOptionalDate(root, "startDate", out var startDate, out _, out var err))
                    {
                        return ApiMessages.ValidationProblem(err!);
                    }

                    entity.StartDate = startDate;
                }

                if (root.TryGetProperty("endDate", out _))
                {
                    if (!TryReadOptionalDate(root, "endDate", out var endDate, out _, out var err))
                    {
                        return ApiMessages.ValidationProblem(err!);
                    }

                    entity.EndDate = endDate;
                }

                if (entity.StartDate is DateOnly sd && entity.EndDate is DateOnly ed && ed < sd)
                {
                    return ApiMessages.ValidationProblem("End date cannot be before start date.");
                }

                var now = timeProvider.GetUtcNow();
                entity.UpdatedAt = now;

                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = LogEvents.SipUpdated,
                    SubjectTable = "sips",
                    SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
                    BeforeJson = null,
                    AfterJson = JsonSerializer.Serialize(new { active = entity.Active, frequency = entity.Frequency }),
                    CreatedAt = now,
                });

                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                logger.Information("Event {EventCode} sip {SipId}", LogEvents.SipUpdated, entity.Id);

                var instrument = await db.Instruments.AsNoTracking().SingleAsync(i => i.Id == entity.InstrumentId, cancellationToken).ConfigureAwait(false);
                var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(static a => a.Id, cancellationToken).ConfigureAwait(false);
                var (dtos, _) = await BuildSipMatchesAsync(
                    db,
                    [entity],
                    new Dictionary<int, InstrumentEntity> { [instrument.Id] = instrument },
                    accounts,
                    includeLines: false,
                    cancellationToken).ConfigureAwait(false);

                return Results.Ok(dtos[0]);
            }
        });

        endpoints.MapDelete("/api/sips/{sipId:int}", async (
            int sipId,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var entity = await db.Sips
                .FirstOrDefaultAsync(s => s.Id == sipId, cancellationToken)
                .ConfigureAwait(false);
            if (entity is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "SIP not found");
            }

            var now = timeProvider.GetUtcNow();
            db.Sips.Remove(entity);
            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = LogEvents.SipDeleted,
                SubjectTable = "sips",
                SubjectId = sipId.ToString(CultureInfo.InvariantCulture),
                BeforeJson = null,
                AfterJson = null,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.Information("Event {EventCode} sip {SipId}", LogEvents.SipDeleted, sipId);
            return Results.NoContent();
        });

        return endpoints;
    }

    private static async Task<InvestmentsOverviewDto> BuildOverviewAsync(
        TrueTallyDbContext db,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var instruments = await db.Instruments
            .AsNoTracking()
            .ToDictionaryAsync(static i => i.Id, cancellationToken)
            .ConfigureAwait(false);

        var allSnapshots = await db.ValuationSnapshots
            .AsNoTracking()
            .Where(static v => v.InstrumentId != null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var accounts = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);

        var sips = await db.Sips
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var allAllocations = await db.InstrumentCostAllocations
            .AsNoTracking()
            .OrderByDescending(static a => a.AllocationDate)
            .ThenByDescending(static a => a.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var holdings = BuildHoldingsList(instruments, allSnapshots, accounts, sips, allAllocations);
        var performance = PortfolioAnalyticsService.BuildPerformanceSeries(instruments, allSnapshots, allAllocations);
        var wallet = await PortfolioAnalyticsService.BuildStockWalletSummaryAsync(db, asOf, cancellationToken).ConfigureAwait(false);
        var allocationDtos = allAllocations
            .Take(200)
            .Select(a => PortfolioAnalyticsService.ToAllocationDto(a, instruments, accounts))
            .ToList();

        return new InvestmentsOverviewDto(
            Holdings: holdings,
            Performance: performance,
            Wallet: wallet,
            Allocations: allocationDtos);
    }

    private static async Task<List<InvestmentHoldingDto>> BuildAllHoldingsAsync(
        TrueTallyDbContext db,
        CancellationToken cancellationToken)
    {
        var instruments = await db.Instruments
            .AsNoTracking()
            .ToDictionaryAsync(static i => i.Id, cancellationToken)
            .ConfigureAwait(false);

        if (instruments.Count == 0)
        {
            return [];
        }

        var snapshots = await db.ValuationSnapshots
            .AsNoTracking()
            .Where(static v => v.InstrumentId != null)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var accounts = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);

        var sips = await db.Sips
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var allocations = await db.InstrumentCostAllocations
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return BuildHoldingsList(instruments, snapshots, accounts, sips, allocations);
    }

    private static List<InvestmentHoldingDto> BuildHoldingsList(
        IReadOnlyDictionary<int, InstrumentEntity> instruments,
        IReadOnlyList<ValuationSnapshotEntity> snapshots,
        IReadOnlyDictionary<int, AccountEntity> accounts,
        IReadOnlyList<SipEntity> sips,
        IReadOnlyList<InstrumentCostAllocationEntity> allocations)
    {
        if (instruments.Count == 0)
        {
            return [];
        }

        var sipsByInstrument = sips
            .GroupBy(static s => s.InstrumentId)
            .ToDictionary(static g => g.Key, static g => (IReadOnlyList<SipEntity>)g.ToList());

        var allocatedByInstrument = allocations
            .GroupBy(static a => a.InstrumentId)
            .ToDictionary(
                static g => g.Key,
                static g => decimal.Round(g.Sum(static a => a.AmountInr), 2, MidpointRounding.AwayFromZero));

        var snapshotsByInstrument = snapshots
            .Where(static v => v.InstrumentId != null)
            .GroupBy(static v => v.InstrumentId!.Value)
            .ToDictionary(
                static g => g.Key,
                static g => g
                    .OrderByDescending(static v => v.AsOf)
                    .ThenBy(static v => v.Origin == ValuationOrigins.Statement ? 0 : 1)
                    .ThenByDescending(static v => v.Id)
                    .ToList());

        var result = new List<InvestmentHoldingDto>(snapshotsByInstrument.Count);
        foreach (var (instrumentId, instSnapshots) in snapshotsByInstrument)
        {
            if (!instruments.TryGetValue(instrumentId, out var instrument))
            {
                continue;
            }

            var instSips = sipsByInstrument.GetValueOrDefault(instrumentId) ?? [];
            decimal? netAllocated = allocatedByInstrument.TryGetValue(instrumentId, out var allocSum) ? allocSum : null;
            result.Add(BuildHoldingDto(instrument, instSnapshots, accounts, instSips, netAllocated));
        }

        return result
            .OrderByDescending(static h => decimal.Parse(h.ValueInr, CultureInfo.InvariantCulture))
            .ThenBy(static h => h.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static InvestmentHoldingDto BuildHoldingDto(
        InstrumentEntity instrument,
        IReadOnlyList<ValuationSnapshotEntity> orderedSnapshots,
        IReadOnlyDictionary<int, AccountEntity> accounts,
        IReadOnlyList<SipEntity> sips,
        decimal? allocatedCostInr)
    {
        var latest = orderedSnapshots[0];
        var previous = orderedSnapshots.FirstOrDefault(v => v.AsOf < latest.AsOf);

        decimal? effectiveCost = latest.CostInr ?? allocatedCostInr;
        var costSource = latest.CostInr is not null
            ? HoldingCostSources.Statement
            : allocatedCostInr is not null
                ? HoldingCostSources.Allocated
                : HoldingCostSources.None;

        decimal? gainInr = effectiveCost is decimal cost ? latest.ValueInr - cost : null;
        double? gainPct = effectiveCost is decimal costVal && costVal > 0m
            ? (double)decimal.Round(((latest.ValueInr - costVal) / costVal) * 100m, 2, MidpointRounding.AwayFromZero)
            : null;

        decimal? valueChange = previous is not null ? latest.ValueInr - previous.ValueInr : null;
        decimal? priceChange = previous?.Price is decimal prevPrice && latest.Price is decimal curPrice
            ? curPrice - prevPrice
            : null;
        decimal? unitChange = previous?.Units is decimal prevUnits && latest.Units is decimal curUnits
            ? curUnits - prevUnits
            : null;

        var activeSips = sips.Where(static s => s.Active).ToList();
        decimal monthlyTotal = 0m;
        foreach (var sip in activeSips)
        {
            monthlyTotal += sip.Frequency switch
            {
                SipFrequencies.Monthly => sip.Amount,
                SipFrequencies.Quarterly => decimal.Round(sip.Amount / 3m, 2, MidpointRounding.AwayFromZero),
                SipFrequencies.Weekly => decimal.Round(sip.Amount * 4m, 2, MidpointRounding.AwayFromZero),
                _ => sip.Amount,
            };
        }

        var accountName = accounts.TryGetValue(latest.AccountId, out var acc) ? acc.Name : $"Account #{latest.AccountId}";

        var cleanedName = InstrumentNameCleaner.CleanDisplayName(instrument.Name);
        return new InvestmentHoldingDto(
            InstrumentId: instrument.Id,
            Kind: instrument.Kind,
            Symbol: instrument.Symbol,
            Isin: instrument.Isin,
            Name: string.IsNullOrEmpty(cleanedName) ? instrument.Name : cleanedName,
            Sector: instrument.Sector,
            MarketCap: instrument.MarketCap,
            Currency: latest.Currency,
            AccountId: latest.AccountId,
            AccountName: accountName,
            AsOf: FormatDate(latest.AsOf),
            Units: FormatDecimalOrNull(latest.Units, "0.########"),
            Price: FormatDecimalOrNull(latest.Price, "0.######"),
            ValueInr: Money.FromDecimal(latest.ValueInr).ToApiString(),
            CostInr: effectiveCost is decimal c ? Money.FromDecimal(c).ToApiString() : null,
            CostSource: costSource,
            AllocatedCostInr: allocatedCostInr is decimal ac ? Money.FromDecimal(ac).ToApiString() : null,
            UnrealisedGainInr: gainInr is decimal g ? Money.FromDecimal(g).ToApiString() : null,
            UnrealisedGainPercent: gainPct,
            Origin: latest.Origin,
            PreviousAsOf: previous is not null ? FormatDate(previous.AsOf) : null,
            PreviousValueInr: previous is not null ? Money.FromDecimal(previous.ValueInr).ToApiString() : null,
            ValueChangeInr: valueChange is decimal vc ? Money.FromDecimal(vc).ToApiString() : null,
            PriceChange: FormatDecimalOrNull(priceChange, "0.######"),
            UnitChange: FormatDecimalOrNull(unitChange, "0.########"),
            ActiveSipCount: activeSips.Count,
            MonthlySipTotal: Money.FromDecimal(monthlyTotal).ToApiString(),
            HistoryCount: orderedSnapshots.Count);
    }

    private static async Task<(List<SipDto> Sips, List<MatchedSipLineDto> MatchedLines)> BuildSipMatchesAsync(
        TrueTallyDbContext db,
        IReadOnlyList<SipEntity> sips,
        IReadOnlyDictionary<int, InstrumentEntity> instruments,
        IReadOnlyDictionary<int, AccountEntity> accounts,
        bool includeLines,
        CancellationToken cancellationToken)
    {
        if (sips.Count == 0)
        {
            return ([], []);
        }

        var debitLines = await db.StatementLines
            .AsNoTracking()
            .Where(static l => l.Direction == LineDirections.Debit)
            .OrderByDescending(static l => l.PostingDate)
            .ThenByDescending(static l => l.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        ClassificationContext? classificationContext = null;
        Dictionary<(int AccountId, string LineKey), LabelEntity>? manualLabels = null;
        Dictionary<int, List<LabelSplitEntity>>? splitsByLabel = null;
        Dictionary<int, string>? sourceFilenames = null;

        if (includeLines && debitLines.Count > 0)
        {
            classificationContext = await EffectiveClassificationResolver
                .LoadContextAsync(db, cancellationToken)
                .ConfigureAwait(false);

            var allLabels = await db.Labels
                .AsNoTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            manualLabels = allLabels.ToDictionary(static l => (l.AccountId, l.LineKey));

            var allSplits = await db.LabelSplits
                .AsNoTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            splitsByLabel = allSplits
                .GroupBy(static s => s.LabelId)
                .ToDictionary(static g => g.Key, static g => g.ToList());

            sourceFilenames = await LineDtoMapper
                .LoadSourceFilenamesAsync(db, debitLines, cancellationToken)
                .ConfigureAwait(false);
        }

        var sipDtos = new List<SipDto>(sips.Count);
        var matchedLines = new List<MatchedSipLineDto>();

        foreach (var sip in sips)
        {
            var pattern = sip.LabelPattern;
            var matches = debitLines.Where(line =>
            {
                if (sip.SourceAccountId is int srcId && line.AccountId != srcId)
                {
                    return false;
                }

                if (sip.StartDate is DateOnly sd && line.PostingDate < sd)
                {
                    return false;
                }

                if (sip.EndDate is DateOnly ed && line.PostingDate > ed)
                {
                    return false;
                }

                if (sip.MatchExactAmount && line.Amount != sip.Amount)
                {
                    return false;
                }

                return (line.Description?.Contains(pattern, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (line.CounterpartyName?.Contains(pattern, StringComparison.OrdinalIgnoreCase) ?? false)
                    || (line.CounterpartyVpa?.Contains(pattern, StringComparison.OrdinalIgnoreCase) ?? false);
            }).ToList();

            var instrumentName = instruments.TryGetValue(sip.InstrumentId, out var inst)
                ? (InstrumentNameCleaner.CleanDisplayName(inst.Name) is { Length: > 0 } cleaned ? cleaned : inst.Name)
                : $"Instrument #{sip.InstrumentId}";
            var sourceName = sip.SourceAccountId is int saId && accounts.TryGetValue(saId, out var sa)
                ? sa.Name
                : null;

            sipDtos.Add(new SipDto(
                Id: sip.Id,
                InstrumentId: sip.InstrumentId,
                InstrumentName: instrumentName,
                AccountId: sip.AccountId,
                SourceAccountId: sip.SourceAccountId,
                SourceAccountName: sourceName,
                LabelPattern: sip.LabelPattern,
                Amount: Money.FromDecimal(sip.Amount).ToApiString(),
                MatchExactAmount: sip.MatchExactAmount,
                DebitDay: sip.DebitDay,
                Frequency: sip.Frequency,
                Active: sip.Active,
                StartDate: sip.StartDate is DateOnly sDate ? FormatDate(sDate) : null,
                EndDate: sip.EndDate is DateOnly eDate ? FormatDate(eDate) : null,
                MatchedLinesCount: matches.Count));

            if (includeLines && classificationContext is not null && manualLabels is not null && splitsByLabel is not null)
            {
                foreach (var line in matches)
                {
                    var label = manualLabels.GetValueOrDefault((line.AccountId, line.LineKey));
                    var splits = label is not null && splitsByLabel.TryGetValue(label.Id, out var sList)
                        ? sList
                        : [];
                    var resolved = EffectiveClassificationResolver.Resolve(line, label, splits, classificationContext);
                    var accName = accounts.TryGetValue(line.AccountId, out var acc) ? acc.Name : $"Account #{line.AccountId}";
                    var filename = sourceFilenames is not null && sourceFilenames.TryGetValue(line.FirstDocumentId, out var fn)
                        ? fn
                        : null;

                    matchedLines.Add(new MatchedSipLineDto(
                        SipId: sip.Id,
                        StatementLineId: (int)Math.Min(int.MaxValue, line.Id),
                        AccountId: line.AccountId,
                        AccountName: accName,
                        LineKey: line.LineKey,
                        PostingDate: FormatDate(line.PostingDate),
                        Amount: Money.FromDecimal(line.Amount).ToApiString(),
                        Description: line.Description,
                        EffectiveEntryKind: resolved.EffectiveEntryKind,
                        SourceDocumentId: line.FirstDocumentId,
                        SourceFilename: filename));
                }
            }
        }

        matchedLines = matchedLines
            .OrderByDescending(static m => m.PostingDate, StringComparer.Ordinal)
            .ThenByDescending(static m => m.StatementLineId)
            .ToList();

        return (sipDtos, matchedLines);
    }

    private static bool TryReadInt(JsonElement root, string prop, out int value)
    {
        value = 0;
        return root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out value);
    }

    private static bool TryReadOptionalAccountId(JsonElement root, string prop, out int? value, out string? error)
    {
        value = null;
        error = null;
        if (!root.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var id) && id > 0)
        {
            value = id;
            return true;
        }

        error = $"{prop} must be a positive account ID or null.";
        return false;
    }

    private static bool TryReadRequiredString(JsonElement root, string prop, int maxLength, out string value, out string? error)
    {
        value = string.Empty;
        error = null;
        if (!root.TryGetProperty(prop, out var el) || el.ValueKind != JsonValueKind.String)
        {
            error = $"{prop} is required.";
            return false;
        }

        var trimmed = el.GetString()?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > maxLength)
        {
            error = $"{prop} must be between 1 and {maxLength} characters.";
            return false;
        }

        value = trimmed;
        return true;
    }

    private static bool TryReadPositiveMoney(JsonElement root, string prop, out decimal value, out string? error)
    {
        value = 0m;
        error = null;
        if (!root.TryGetProperty(prop, out var el)
            || el.ValueKind != JsonValueKind.String
            || el.GetString() is not { } raw
            || !Money.TryParse(raw, out var money)
            || money.Amount <= 0m)
        {
            error = "Amount must be a positive decimal string (for example 5000.00).";
            return false;
        }

        value = money.Amount;
        return true;
    }

    private static bool TryReadOptionalDebitDay(JsonElement root, out byte? value, out string? error)
    {
        value = null;
        error = null;
        if (!root.TryGetProperty("debitDay", out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var day) && day >= 1 && day <= 31)
        {
            value = (byte)day;
            return true;
        }

        error = "Debit day must be a whole number between 1 and 31.";
        return false;
    }

    private static bool TryReadOptionalDate(JsonElement root, string prop, out DateOnly? value, out bool provided, out string? error)
    {
        value = null;
        provided = false;
        error = null;
        if (!root.TryGetProperty(prop, out var el))
        {
            return true;
        }

        provided = true;
        if (el.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (el.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(el.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            value = parsed;
            return true;
        }

        error = $"{prop} must be a valid date (YYYY-MM-DD) or null.";
        return false;
    }

    private static bool TryReadSignedAllocationMoney(JsonElement root, string prop, string kind, out decimal value, out string? error)
    {
        value = 0m;
        error = null;
        if (!root.TryGetProperty(prop, out var el)
            || el.ValueKind != JsonValueKind.String
            || el.GetString() is not { } raw
            || !Money.TryParse(raw, out var money)
            || money.IsZero)
        {
            error = "Amount must be a non-zero decimal string (for example 15000.00).";
            return false;
        }

        if (!ValidateKindAmountSign(kind, money.Amount, out error))
        {
            return false;
        }

        value = money.Amount;
        return true;
    }

    private static bool ValidateKindAmountSign(string kind, decimal amount, out string? error)
    {
        error = null;
        if (kind is CostAllocationKinds.Initial or CostAllocationKinds.Buy && amount <= 0m)
        {
            error = "Initial and buy allocations must be greater than 0.00.";
            return false;
        }

        if (kind == CostAllocationKinds.Sell && amount >= 0m)
        {
            error = "Sell cost reductions must use a negative amount (for example -5000.00).";
            return false;
        }

        if (amount == 0m)
        {
            error = "Amount cannot be 0.00.";
            return false;
        }

        return true;
    }

    private static bool TryReadOptionalTrimmedString(JsonElement root, string prop, int maxLength, out string? value, out string? error)
    {
        value = null;
        error = null;
        if (!root.TryGetProperty(prop, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (el.ValueKind != JsonValueKind.String)
        {
            error = $"{prop} must be text or null.";
            return false;
        }

        var trimmed = el.GetString()?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return true;
        }

        if (trimmed.Length > maxLength)
        {
            error = $"{prop} cannot exceed {maxLength} characters.";
            return false;
        }

        value = trimmed;
        return true;
    }

    private static string FormatDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? FormatDecimalOrNull(decimal? value, string format) =>
        value?.ToString(format, CultureInfo.InvariantCulture);
}
