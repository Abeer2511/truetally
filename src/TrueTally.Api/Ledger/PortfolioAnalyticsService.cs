using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Endpoints;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Ledger;

public static class PortfolioAnalyticsService
{
    public const string StockWalletAccountSettingKey = "portfolio.stock_wallet_account_id";

    public static async Task<int?> ReadStockWalletAccountIdAsync(
        TrueTallyDbContext db,
        CancellationToken cancellationToken)
    {
        var row = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(static s => s.Key == StockWalletAccountSettingKey, cancellationToken)
            .ConfigureAwait(false);

        if (row is null || string.IsNullOrWhiteSpace(row.ValueJson))
        {
            return null;
        }

        try
        {
            var id = JsonSerializer.Deserialize<int?>(row.ValueJson);
            return id is > 0 ? id : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task<Dictionary<int, decimal>> LoadInstrumentAllocatedCostsAsync(
        TrueTallyDbContext db,
        DateOnly? upToDate,
        CancellationToken cancellationToken)
    {
        var query = db.InstrumentCostAllocations.AsNoTracking();
        if (upToDate is DateOnly d)
        {
            query = query.Where(a => a.AllocationDate <= d);
        }

        var rows = await query
            .GroupBy(static a => a.InstrumentId)
            .Select(static g => new
            {
                InstrumentId = g.Key,
                NetCostInr = g.Sum(static a => a.AmountInr),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.ToDictionary(
            static r => r.InstrumentId,
            static r => decimal.Round(r.NetCostInr, 2, MidpointRounding.AwayFromZero));
    }

    public static async Task<StockWalletSummaryDto> BuildStockWalletSummaryAsync(
        TrueTallyDbContext db,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var walletAccountId = await ReadStockWalletAccountIdAsync(db, cancellationToken).ConfigureAwait(false);
        string? walletAccountName = null;
        decimal fundedInr = 0m;

        if (walletAccountId is int wid)
        {
            var acc = await db.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == wid && a.ArchivedAt == null, cancellationToken)
                .ConfigureAwait(false);

            if (acc is not null)
            {
                walletAccountName = acc.Name;
                fundedInr = await (
                    from p in db.Postings.AsNoTracking()
                    join e in db.Entries.AsNoTracking() on p.EntryId equals e.Id
                    where e.Posted && e.EntryDate <= asOf && p.AccountId == wid
                    select p.Amount)
                    .SumAsync(cancellationToken)
                    .ConfigureAwait(false);
                fundedInr = decimal.Round(fundedInr, 2, MidpointRounding.AwayFromZero);
            }
            else
            {
                walletAccountId = null;
            }
        }

        decimal allocatedToStocksInr;
        if (walletAccountId is int linkedId)
        {
            allocatedToStocksInr = await db.InstrumentCostAllocations
                .AsNoTracking()
                .Where(a => a.AllocationDate <= asOf && a.SourceAccountId == linkedId)
                .SumAsync(static a => (decimal?)a.AmountInr, cancellationToken)
                .ConfigureAwait(false) ?? 0m;
        }
        else
        {
            allocatedToStocksInr = await db.InstrumentCostAllocations
                .AsNoTracking()
                .Where(a => a.AllocationDate <= asOf)
                .SumAsync(static a => (decimal?)a.AmountInr, cancellationToken)
                .ConfigureAwait(false) ?? 0m;
        }

        allocatedToStocksInr = decimal.Round(allocatedToStocksInr, 2, MidpointRounding.AwayFromZero);
        var unallocatedCash = walletAccountId is not null
            ? decimal.Round(fundedInr - allocatedToStocksInr, 2, MidpointRounding.AwayFromZero)
            : 0m;

        return new StockWalletSummaryDto(
            WalletAccountId: walletAccountId,
            WalletAccountName: walletAccountName,
            FundedInr: Money.FromDecimal(fundedInr).ToApiString(),
            AllocatedToStocksInr: Money.FromDecimal(allocatedToStocksInr).ToApiString(),
            UnallocatedCashInr: Money.FromDecimal(unallocatedCash).ToApiString());
    }

    public static List<PortfolioPerformancePointDto> BuildPerformanceSeries(
        IReadOnlyDictionary<int, InstrumentEntity> instruments,
        IReadOnlyList<ValuationSnapshotEntity> allSnapshots,
        IReadOnlyList<InstrumentCostAllocationEntity> allAllocations)
    {
        if (allSnapshots.Count == 0)
        {
            return [];
        }

        var distinctDates = allSnapshots
            .Select(static s => s.AsOf)
            .Distinct()
            .OrderBy(static d => d)
            .ToList();

        var snapshotsByInstrument = allSnapshots
            .Where(static s => s.InstrumentId != null)
            .GroupBy(static s => s.InstrumentId!.Value)
            .ToDictionary(
                static g => g.Key,
                static g => g
                    .OrderByDescending(static v => v.AsOf)
                    .ThenBy(static v => OriginRank(v.Origin))
                    .ThenByDescending(static v => v.Id)
                    .ToList());

        var allocationsByInstrument = allAllocations
            .GroupBy(static a => a.InstrumentId)
            .ToDictionary(static g => g.Key, static g => g.ToList());

        var series = new List<PortfolioPerformancePointDto>(distinctDates.Count);
        foreach (var date in distinctDates)
        {
            decimal totalValue = 0m;
            decimal mfValue = 0m;
            decimal stockValue = 0m;
            decimal usStockValue = 0m;
            decimal otherValue = 0m;
            decimal totalCost = 0m;
            var costCoveredCount = 0;
            var holdingsCount = 0;

            foreach (var (instrumentId, instSnapshots) in snapshotsByInstrument)
            {
                if (!instruments.TryGetValue(instrumentId, out var inst))
                {
                    continue;
                }

                var snap = instSnapshots.FirstOrDefault(v => v.AsOf <= date);
                if (snap is null || snap.ValueInr <= 0m)
                {
                    continue;
                }

                holdingsCount++;
                totalValue += snap.ValueInr;

                switch (inst.Kind)
                {
                    case InstrumentKinds.Mf:
                        mfValue += snap.ValueInr;
                        break;
                    case InstrumentKinds.StockIn:
                    case InstrumentKinds.Etf:
                        stockValue += snap.ValueInr;
                        break;
                    case InstrumentKinds.StockUs:
                        usStockValue += snap.ValueInr;
                        break;
                    default:
                        otherValue += snap.ValueInr;
                        break;
                }

                if (snap.CostInr is decimal stmtCost)
                {
                    totalCost += stmtCost;
                    costCoveredCount++;
                }
                else if (allocationsByInstrument.TryGetValue(instrumentId, out var instAllocs))
                {
                    var matching = instAllocs.Where(a => a.AllocationDate <= date).ToList();
                    if (matching.Count > 0)
                    {
                        totalCost += matching.Sum(static a => a.AmountInr);
                        costCoveredCount++;
                    }
                }
            }

            series.Add(new PortfolioPerformancePointDto(
                AsOf: date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                TotalValueInr: Money.FromDecimal(decimal.Round(totalValue, 2, MidpointRounding.AwayFromZero)).ToApiString(),
                MfValueInr: Money.FromDecimal(decimal.Round(mfValue, 2, MidpointRounding.AwayFromZero)).ToApiString(),
                StockValueInr: Money.FromDecimal(decimal.Round(stockValue, 2, MidpointRounding.AwayFromZero)).ToApiString(),
                UsStockValueInr: Money.FromDecimal(decimal.Round(usStockValue, 2, MidpointRounding.AwayFromZero)).ToApiString(),
                OtherValueInr: Money.FromDecimal(decimal.Round(otherValue, 2, MidpointRounding.AwayFromZero)).ToApiString(),
                TotalCostInr: Money.FromDecimal(decimal.Round(totalCost, 2, MidpointRounding.AwayFromZero)).ToApiString(),
                CostCoveredCount: costCoveredCount,
                HoldingsCount: holdingsCount));
        }

        return series;
    }

    public static int OriginRank(string origin) => origin switch
    {
        ValuationOrigins.Statement => 0,
        ValuationOrigins.Manual => 1,
        _ => 2,
    };

    public static InstrumentCostAllocationDto ToAllocationDto(
        InstrumentCostAllocationEntity entity,
        IReadOnlyDictionary<int, InstrumentEntity> instruments,
        IReadOnlyDictionary<int, AccountEntity> accounts)
    {
        var rawName = instruments.TryGetValue(entity.InstrumentId, out var inst)
            ? inst.Name
            : $"Instrument #{entity.InstrumentId}";
        var cleanName = InstrumentNameCleaner.CleanDisplayName(rawName);
        var instrumentName = string.IsNullOrEmpty(cleanName) ? rawName : cleanName;

        var sourceAccountName = entity.SourceAccountId is int aid && accounts.TryGetValue(aid, out var acc)
            ? acc.Name
            : null;

        return new InstrumentCostAllocationDto(
            Id: entity.Id,
            InstrumentId: entity.InstrumentId,
            InstrumentName: instrumentName,
            SourceAccountId: entity.SourceAccountId,
            SourceAccountName: sourceAccountName,
            AllocationDate: entity.AllocationDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            AmountInr: Money.FromDecimal(entity.AmountInr).ToApiString(),
            Kind: entity.Kind,
            Note: entity.Note);
    }
}
