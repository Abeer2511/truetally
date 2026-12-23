using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Endpoints;

public sealed record NetWorthAccountRowDto(
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("accountName")] string AccountName,
    [property: JsonPropertyName("accountKind")] string AccountKind,
    [property: JsonPropertyName("institution")] string Institution,
    [property: JsonPropertyName("valueInr")] string ValueInr,
    [property: JsonPropertyName("costInr")] string? CostInr,
    [property: JsonPropertyName("unrealisedGainInr")] string? UnrealisedGainInr,
    [property: JsonPropertyName("asOf")] string? AsOf,
    [property: JsonPropertyName("ageDays")] int? AgeDays,
    [property: JsonPropertyName("source")] string Source);

public sealed record NetWorthSummaryDto(
    [property: JsonPropertyName("asOf")] string AsOf,
    [property: JsonPropertyName("totalAssetsInr")] string TotalAssetsInr,
    [property: JsonPropertyName("totalLiabilitiesInr")] string TotalLiabilitiesInr,
    [property: JsonPropertyName("netWorthInr")] string NetWorthInr,
    [property: JsonPropertyName("totalCostInr")] string TotalCostInr,
    [property: JsonPropertyName("unrealisedGainInr")] string UnrealisedGainInr,
    [property: JsonPropertyName("accounts")] IReadOnlyList<NetWorthAccountRowDto> Accounts,
    [property: JsonPropertyName("snapshots")] IReadOnlyList<ValuationSnapshotDto> Snapshots,
    [property: JsonPropertyName("fixedDepositsCount")] int FixedDepositsCount,
    [property: JsonPropertyName("insurancePoliciesCount")] int InsurancePoliciesCount,
    [property: JsonPropertyName("loansCount")] int LoansCount);

public static class NetWorthEndpoints
{
    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);

    public static IEndpointRouteBuilder MapNetWorthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/net-worth", async (
            string? asOf,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var effectiveAsOf = DateOnly.FromDateTime(timeProvider.GetUtcNow().ToOffset(IndiaOffset).DateTime);
            if (!string.IsNullOrWhiteSpace(asOf))
            {
                if (!DateOnly.TryParseExact(asOf.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out effectiveAsOf))
                {
                    return ApiMessages.ValidationProblem("As-of date must use YYYY-MM-DD format.");
                }
            }

            var summary = await BuildNetWorthSummaryAsync(db, effectiveAsOf, cancellationToken).ConfigureAwait(false);
            return Results.Ok(summary);
        });

        return endpoints;
    }

    public static async Task<NetWorthSummaryDto> BuildNetWorthSummaryAsync(
        TrueTallyDbContext db,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var accounts = await db.Accounts
            .AsNoTracking()
            .Where(static a => a.ArchivedAt == null && a.Kind != AccountKinds.Clearing)
            .OrderBy(static a => a.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var accountIds = accounts.Select(static a => a.Id).ToList();
        var walletAccountId = await PortfolioAnalyticsService.ReadStockWalletAccountIdAsync(db, cancellationToken).ConfigureAwait(false);

        var allocationsUpToAsOf = await db.InstrumentCostAllocations
            .AsNoTracking()
            .Where(a => a.AllocationDate <= asOf)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var allocatedByInstrument = allocationsUpToAsOf
            .GroupBy(static a => a.InstrumentId)
            .ToDictionary(
                static g => g.Key,
                static g => decimal.Round(g.Sum(static a => a.AmountInr), 2, MidpointRounding.AwayFromZero));

        decimal walletAllocatedUpToAsOf = walletAccountId is int wid
            ? decimal.Round(
                allocationsUpToAsOf.Where(a => a.SourceAccountId == wid).Sum(static a => a.AmountInr),
                2,
                MidpointRounding.AwayFromZero)
            : 0m;

        var snapshots = accountIds.Count == 0
            ? []
            : await db.ValuationSnapshots
                .AsNoTracking()
                .Where(v => accountIds.Contains(v.AccountId) && v.AsOf <= asOf)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        // Pick latest snapshot per (accountId, instrumentId); on same date statement beats manual beats estimate (D-083).
        var winningByKey = snapshots
            .GroupBy(static v => (v.AccountId, v.InstrumentId))
            .Select(static g => g
                .OrderByDescending(static v => v.AsOf)
                .ThenBy(static v => OriginRank(v.Origin))
                .ThenByDescending(static v => v.Id)
                .First())
            .ToList();

        var winningByAccount = winningByKey
            .GroupBy(static v => v.AccountId)
            .ToDictionary(static g => g.Key, static g => g.ToList());

        // Compute INR ledger balances (using p.Amount, never p.OriginalAmount) for postings up to asOf.
        var ledgerAggs = accountIds.Count == 0
            ? new Dictionary<int, (decimal BalanceInr, DateOnly MaxDate)>()
            : (await (
                from p in db.Postings.AsNoTracking()
                join e in db.Entries.AsNoTracking() on p.EntryId equals e.Id
                where e.Posted
                    && e.EntryDate <= asOf
                    && p.AccountId != null
                    && accountIds.Contains(p.AccountId.Value)
                select new
                {
                    AccountId = p.AccountId!.Value,
                    p.Amount,
                    e.EntryDate,
                })
                .GroupBy(static x => x.AccountId)
                .Select(static g => new
                {
                    AccountId = g.Key,
                    BalanceInr = g.Sum(static x => x.Amount),
                    MaxDate = g.Max(static x => x.EntryDate),
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(
                    static x => x.AccountId,
                    static x => (BalanceInr: decimal.Round(x.BalanceInr, 2, MidpointRounding.AwayFromZero), x.MaxDate));

        var accountRows = new List<NetWorthAccountRowDto>(accounts.Count);
        var activeSnapshots = new List<ValuationSnapshotEntity>();
        decimal totalAssets = 0m;
        decimal totalLiabilities = 0m;
        decimal totalCost = 0m;
        decimal totalUnrealisedGain = 0m;

        foreach (var account in accounts)
        {
            NetWorthAccountRowDto row;
            decimal valueInr;

            if (winningByAccount.TryGetValue(account.Id, out var acctSnapshots) && acctSnapshots.Count > 0)
            {
                var instrumentSnapshots = acctSnapshots.Where(static v => v.InstrumentId != null).ToList();
                var chosenSnapshots = instrumentSnapshots.Count > 0
                    ? instrumentSnapshots
                    : acctSnapshots.Where(static v => v.InstrumentId == null).ToList();

                activeSnapshots.AddRange(chosenSnapshots);

                valueInr = decimal.Round(chosenSnapshots.Sum(static v => v.ValueInr), 2, MidpointRounding.AwayFromZero);

                // Count statement cost first; fall back to manual allocated cost per instrument (D-083).
                var effectiveCosts = chosenSnapshots
                    .Select(v =>
                    {
                        decimal? resolved = v.CostInr;
                        if (resolved is null && v.InstrumentId is int iid && allocatedByInstrument.TryGetValue(iid, out var allocCost))
                        {
                            resolved = allocCost;
                        }

                        return new { Snapshot = v, CostInr = resolved };
                    })
                    .Where(static x => x.CostInr != null)
                    .ToList();

                decimal? acctCost = null;
                decimal? acctGain = null;
                if (effectiveCosts.Count > 0)
                {
                    acctCost = decimal.Round(effectiveCosts.Sum(static x => x.CostInr!.Value), 2, MidpointRounding.AwayFromZero);
                    acctGain = decimal.Round(effectiveCosts.Sum(static x => x.Snapshot.ValueInr - x.CostInr!.Value), 2, MidpointRounding.AwayFromZero);
                    totalCost += acctCost.Value;
                    totalUnrealisedGain += acctGain.Value;
                }

                var rowAsOf = chosenSnapshots.Max(static v => v.AsOf);
                var ageDays = Math.Max(0, asOf.DayNumber - rowAsOf.DayNumber);
                var source = ResolveCombinedSource(chosenSnapshots);

                row = new NetWorthAccountRowDto(
                    AccountId: account.Id,
                    AccountName: account.Name,
                    AccountKind: account.Kind,
                    Institution: account.Institution,
                    ValueInr: Money.FromDecimal(valueInr).ToApiString(),
                    CostInr: acctCost is decimal c ? Money.FromDecimal(c).ToApiString() : null,
                    UnrealisedGainInr: acctGain is decimal g ? Money.FromDecimal(g).ToApiString() : null,
                    AsOf: rowAsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    AgeDays: ageDays,
                    Source: source);
            }
            else
            {
                var hasLedger = ledgerAggs.TryGetValue(account.Id, out var agg);
                var rawLedgerBalance = hasLedger ? agg.BalanceInr : 0m;
                if (walletAccountId is int linkedWalletId && account.Id == linkedWalletId)
                {
                    // Avoid double-counting money already allocated to stock cost basis (D-083).
                    valueInr = Math.Max(0m, decimal.Round(rawLedgerBalance - walletAllocatedUpToAsOf, 2, MidpointRounding.AwayFromZero));
                }
                else
                {
                    valueInr = rawLedgerBalance;
                }

                string? rowAsOf = hasLedger ? agg.MaxDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
                int? ageDays = hasLedger ? Math.Max(0, asOf.DayNumber - agg.MaxDate.DayNumber) : null;

                row = new NetWorthAccountRowDto(
                    AccountId: account.Id,
                    AccountName: account.Name,
                    AccountKind: account.Kind,
                    Institution: account.Institution,
                    ValueInr: Money.FromDecimal(valueInr).ToApiString(),
                    CostInr: null,
                    UnrealisedGainInr: null,
                    AsOf: rowAsOf,
                    AgeDays: ageDays,
                    Source: "ledger");
            }

            if (valueInr >= 0m)
            {
                totalAssets += valueInr;
            }
            else
            {
                totalLiabilities += Math.Abs(valueInr);
            }

            accountRows.Add(row);
        }

        var orderedAccountRows = accountRows
            .OrderByDescending(static r => decimal.Parse(r.ValueInr, CultureInfo.InvariantCulture) >= 0m)
            .ThenByDescending(static r => Math.Abs(decimal.Parse(r.ValueInr, CultureInfo.InvariantCulture)))
            .ThenBy(static r => r.AccountName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var instrumentIds = activeSnapshots
            .Where(static v => v.InstrumentId != null)
            .Select(static v => v.InstrumentId!.Value)
            .Distinct()
            .ToList();

        var instrumentsById = instrumentIds.Count == 0
            ? new Dictionary<int, InstrumentEntity>()
            : await db.Instruments
                .AsNoTracking()
                .Where(i => instrumentIds.Contains(i.Id))
                .ToDictionaryAsync(static i => i.Id, cancellationToken)
                .ConfigureAwait(false);

        var snapshotDtos = activeSnapshots
            .OrderByDescending(static v => v.ValueInr)
            .ThenByDescending(static v => v.AsOf)
            .ThenByDescending(static v => v.Id)
            .Select(v =>
            {
                decimal? resolvedCost = v.CostInr;
                if (resolvedCost is null && v.InstrumentId is int cid && allocatedByInstrument.TryGetValue(cid, out var allocC))
                {
                    resolvedCost = allocC;
                }

                return new ValuationSnapshotDto(
                    Id: v.Id,
                    AccountId: v.AccountId,
                    InstrumentId: v.InstrumentId,
                    InstrumentName: v.InstrumentId is int iid && instrumentsById.TryGetValue(iid, out var inst)
                        ? (InstrumentNameCleaner.CleanDisplayName(inst.Name) is { Length: > 0 } cleaned ? cleaned : inst.Name)
                        : null,
                    InstrumentKind: v.InstrumentId is int iid2 ? instrumentsById.GetValueOrDefault(iid2)?.Kind : null,
                    Isin: v.InstrumentId is int iid3 ? instrumentsById.GetValueOrDefault(iid3)?.Isin : null,
                    Symbol: v.InstrumentId is int iid4 ? instrumentsById.GetValueOrDefault(iid4)?.Symbol : null,
                    AsOf: v.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Units: v.Units?.ToString("0.########", CultureInfo.InvariantCulture),
                    Price: v.Price?.ToString("0.######", CultureInfo.InvariantCulture),
                    Value: v.Value.ToString("0.######", CultureInfo.InvariantCulture),
                    Currency: v.Currency,
                    ValueInr: Money.FromDecimal(v.ValueInr).ToApiString(),
                    FxRate: v.FxRate?.ToString("0.######", CultureInfo.InvariantCulture),
                    FxSource: v.FxSource,
                    CostInr: resolvedCost is decimal c ? Money.FromDecimal(c).ToApiString() : null,
                    UnrealisedGainInr: resolvedCost is decimal cost ? Money.FromDecimal(v.ValueInr - cost).ToApiString() : null,
                    Origin: v.Origin,
                    DocumentId: v.DocumentId,
                    AgeDays: Math.Max(0, asOf.DayNumber - v.AsOf.DayNumber));
            })
            .ToList();

        var fixedDepositsCount = accounts.Count(static a => a.Kind is AccountKinds.Fd or AccountKinds.Rd);
        var insurancePoliciesCount = await db.InsurancePolicies.AsNoTracking().CountAsync(cancellationToken).ConfigureAwait(false);
        var loansCount = await db.Loans.AsNoTracking().CountAsync(cancellationToken).ConfigureAwait(false);

        var netWorth = totalAssets - totalLiabilities;

        return new NetWorthSummaryDto(
            AsOf: asOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TotalAssetsInr: Money.FromDecimal(totalAssets).ToApiString(),
            TotalLiabilitiesInr: Money.FromDecimal(totalLiabilities).ToApiString(),
            NetWorthInr: Money.FromDecimal(netWorth).ToApiString(),
            TotalCostInr: Money.FromDecimal(totalCost).ToApiString(),
            UnrealisedGainInr: Money.FromDecimal(totalUnrealisedGain).ToApiString(),
            Accounts: orderedAccountRows,
            Snapshots: snapshotDtos,
            FixedDepositsCount: fixedDepositsCount,
            InsurancePoliciesCount: insurancePoliciesCount,
            LoansCount: loansCount);
    }

    private static int OriginRank(string origin) => origin switch
    {
        ValuationOrigins.Statement => 0,
        ValuationOrigins.Manual => 1,
        ValuationOrigins.Estimate => 2,
        _ => 3,
    };

    private static string ResolveCombinedSource(IReadOnlyList<ValuationSnapshotEntity> snapshots)
    {
        if (snapshots.Any(static v => v.Origin == ValuationOrigins.Estimate))
        {
            return ValuationOrigins.Estimate;
        }

        if (snapshots.Any(static v => v.Origin == ValuationOrigins.Manual))
        {
            return ValuationOrigins.Manual;
        }

        return ValuationOrigins.Statement;
    }
}
