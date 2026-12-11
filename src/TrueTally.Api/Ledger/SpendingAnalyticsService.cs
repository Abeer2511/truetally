using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Ledger;

public sealed record BucketTotalsDto(
    [property: JsonPropertyName("need")] string Need,
    [property: JsonPropertyName("want")] string Want,
    [property: JsonPropertyName("savings")] string Savings,
    [property: JsonPropertyName("unclassified")] string Unclassified);

public sealed record CategorySpendDto(
    [property: JsonPropertyName("categoryId")] int CategoryId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("bucket")] string Bucket,
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("count")] int Count);

public sealed record UnlabelledSpendDto(
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("share")] double Share,
    [property: JsonPropertyName("count")] int Count);

public sealed record MonthlySpendingDto(
    [property: JsonPropertyName("month")] string Month,
    [property: JsonPropertyName("monthState")] string MonthState,
    [property: JsonPropertyName("isPartial")] bool IsPartial,
    [property: JsonPropertyName("asOf")] string? AsOf,
    [property: JsonPropertyName("total")] string Total,
    [property: JsonPropertyName("incomeBase")] string IncomeBase,
    [property: JsonPropertyName("byBucket")] BucketTotalsDto ByBucket,
    [property: JsonPropertyName("byCategory")] IReadOnlyList<CategorySpendDto> ByCategory,
    [property: JsonPropertyName("unlabelled")] UnlabelledSpendDto Unlabelled,
    [property: JsonPropertyName("cashShare")] double CashShare);

public sealed record PeriodSpendingDto(
    [property: JsonPropertyName("months")] IReadOnlyList<string> Months,
    [property: JsonPropertyName("isPartial")] bool IsPartial,
    [property: JsonPropertyName("asOf")] string? AsOf,
    [property: JsonPropertyName("total")] string Total,
    [property: JsonPropertyName("incomeBase")] string IncomeBase,
    [property: JsonPropertyName("byBucket")] BucketTotalsDto ByBucket,
    [property: JsonPropertyName("byCategory")] IReadOnlyList<CategorySpendDto> ByCategory,
    [property: JsonPropertyName("unlabelled")] UnlabelledSpendDto Unlabelled,
    [property: JsonPropertyName("cashShare")] double CashShare);

public sealed record SpendingTrendPointDto(
    [property: JsonPropertyName("need")] string Need,
    [property: JsonPropertyName("want")] string Want,
    [property: JsonPropertyName("savings")] string Savings,
    [property: JsonPropertyName("unclassified")] string Unclassified,
    [property: JsonPropertyName("month")] string Month,
    [property: JsonPropertyName("isPartial")] bool IsPartial);

public sealed partial class SpendingAnalyticsService(IDbContextFactory<TrueTallyDbContext> dbFactory)
{
    private const int MaxTrendMonths = 120;

    private static readonly HashSet<string> SavingsAssetAccountKinds = new(StringComparer.Ordinal)
    {
        AccountKinds.Epf,
        AccountKinds.Ppf,
        AccountKinds.Fd,
        AccountKinds.Rd,
        AccountKinds.Investment,
        AccountKinds.UsBroker,
    };

    public async Task<MonthlySpendingDto> GetMonthlySpendingAsync(
        string yearMonth,
        CancellationToken cancellationToken)
    {
        var (year, month) = ParseYearMonth(yearMonth, "month");
        var list = await ComputeMonthsAsync(year, month, year, month, cancellationToken).ConfigureAwait(false);
        return list[0];
    }

    public async Task<PeriodSpendingDto> GetAggregateSpendingAsync(
        string monthsCsv,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(monthsCsv))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Select at least one month.");
        }

        var parsedMonths = new SortedSet<(int Year, int Month)>();
        foreach (var raw in monthsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            parsedMonths.Add(ParseYearMonth(raw, "months"));
        }

        if (parsedMonths.Count == 0 || parsedMonths.Count > MaxTrendMonths)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"Select between 1 and {MaxTrendMonths} months.");
        }

        var ordered = parsedMonths.ToList();
        var (minYear, minMonth) = ordered[0];
        var (maxYear, maxMonth) = ordered[^1];
        var rangeStart = new DateOnly(minYear, minMonth, 1);
        var rangeEnd = new DateOnly(maxYear, maxMonth, DateTime.DaysInMonth(maxYear, maxMonth));

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);

        var categoriesById = await db.Categories
            .AsNoTracking()
            .ToDictionaryAsync(static c => c.Id, cancellationToken)
            .ConfigureAwait(false);

        var periods = await db.StatementPeriods
            .AsNoTracking()
            .Where(p => p.PeriodStart <= rangeEnd)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var exemptions = (await db.CoverageExemptions
                .AsNoTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Select(static e => (e.AccountId, e.YearMonth))
            .ToHashSet();

        var monthSet = parsedMonths.ToHashSet();
        var entries = (await db.Entries
                .AsNoTracking()
                .Where(e => e.Posted && e.EntryDate >= rangeStart && e.EntryDate <= rangeEnd)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Where(e => monthSet.Contains((e.EntryDate.Year, e.EntryDate.Month)))
            .ToList();

        var entryIds = entries.Select(static e => e.Id).ToList();
        var postingsByEntryId = entryIds.Count == 0
            ? new Dictionary<long, List<PostingEntity>>()
            : (await db.Postings
                    .AsNoTracking()
                    .Where(p => entryIds.Contains(p.EntryId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static p => p.EntryId)
                .ToDictionary(static g => g.Key, static g => g.ToList());

        var summary = SummarizeEntries(entries, postingsByEntryId, accountsById, categoriesById);

        var anyPartial = false;
        var anyMissingCoverage = false;
        DateOnly? latestAsOf = null;
        var monthLabels = new List<string>(ordered.Count);

        foreach (var (y, m) in ordered)
        {
            var label = $"{y:D4}-{m:D2}";
            monthLabels.Add(label);
            var monthEnd = new DateOnly(y, m, DateTime.DaysInMonth(y, m));
            var (partial, asOf) = ComputeCoverage(label, monthEnd, accountsById.Values, periods, exemptions);
            if (partial)
            {
                anyPartial = true;
            }

            if (asOf is null)
            {
                anyMissingCoverage = true;
            }
            else if (latestAsOf is null || asOf.Value > latestAsOf.Value)
            {
                latestAsOf = asOf.Value;
            }
        }

        return new PeriodSpendingDto(
            Months: monthLabels,
            IsPartial: anyPartial,
            AsOf: anyMissingCoverage ? null : latestAsOf?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Total: summary.Total,
            IncomeBase: summary.IncomeBase,
            ByBucket: summary.ByBucket,
            ByCategory: summary.ByCategory,
            Unlabelled: summary.Unlabelled,
            CashShare: summary.CashShare);
    }

    public async Task<IReadOnlyList<SpendingTrendPointDto>> GetSpendingTrendAsync(
        string fromMonth,
        string toMonth,
        CancellationToken cancellationToken)
    {
        var (fromYear, fromM) = ParseYearMonth(fromMonth, "from");
        var (toYear, toM) = ParseYearMonth(toMonth, "to");

        var totalMonths = ((toYear - fromYear) * 12) + (toM - fromM) + 1;
        if (totalMonths < 1)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Start month must be on or before end month.");
        }

        if (totalMonths > MaxTrendMonths)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"Trend range cannot be longer than {MaxTrendMonths} months.");
        }

        var monthly = await ComputeMonthsAsync(fromYear, fromM, toYear, toM, cancellationToken).ConfigureAwait(false);
        return monthly.Select(static m => new SpendingTrendPointDto(
            Need: m.ByBucket.Need,
            Want: m.ByBucket.Want,
            Savings: m.ByBucket.Savings,
            Unclassified: m.ByBucket.Unclassified,
            Month: m.Month,
            IsPartial: m.IsPartial))
            .ToList();
    }

    private async Task<List<MonthlySpendingDto>> ComputeMonthsAsync(
        int fromYear,
        int fromMonth,
        int toYear,
        int toMonth,
        CancellationToken cancellationToken)
    {
        var rangeStart = new DateOnly(fromYear, fromMonth, 1);
        var rangeEnd = new DateOnly(toYear, toMonth, DateTime.DaysInMonth(toYear, toMonth));

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var accountsById = await db.Accounts
            .AsNoTracking()
            .ToDictionaryAsync(static a => a.Id, cancellationToken)
            .ConfigureAwait(false);

        var categoriesById = await db.Categories
            .AsNoTracking()
            .ToDictionaryAsync(static c => c.Id, cancellationToken)
            .ConfigureAwait(false);

        var periods = await db.StatementPeriods
            .AsNoTracking()
            .Where(p => p.PeriodStart <= rangeEnd)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var monthClosesByMonth = await db.MonthCloses
            .AsNoTracking()
            .ToDictionaryAsync(static m => m.YearMonth, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        var exemptions = (await db.CoverageExemptions
                .AsNoTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Select(static e => (e.AccountId, e.YearMonth))
            .ToHashSet();

        var entries = await db.Entries
            .AsNoTracking()
            .Where(e => e.Posted && e.EntryDate >= rangeStart && e.EntryDate <= rangeEnd)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var entryIds = entries.Select(static e => e.Id).ToList();
        var postingsByEntryId = entryIds.Count == 0
            ? new Dictionary<long, List<PostingEntity>>()
            : (await db.Postings
                    .AsNoTracking()
                    .Where(p => entryIds.Contains(p.EntryId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false))
                .GroupBy(static p => p.EntryId)
                .ToDictionary(static g => g.Key, static g => g.ToList());

        var entriesByMonth = entries
            .GroupBy(static e => (e.EntryDate.Year, e.EntryDate.Month))
            .ToDictionary(static g => g.Key, static g => g.ToList());

        var result = new List<MonthlySpendingDto>();
        var currentYear = fromYear;
        var currentMonth = fromMonth;
        while (currentYear < toYear || (currentYear == toYear && currentMonth <= toMonth))
        {
            var monthEntries = entriesByMonth.GetValueOrDefault((currentYear, currentMonth)) ?? [];
            var monthKey = $"{currentYear:D4}-{currentMonth:D2}";
            var monthState = monthClosesByMonth.TryGetValue(monthKey, out var mc)
                ? mc.State
                : MonthCloseStates.Open;
            result.Add(BuildMonthlySpending(
                currentYear,
                currentMonth,
                monthState,
                monthEntries,
                postingsByEntryId,
                accountsById,
                categoriesById,
                periods,
                exemptions));

            currentMonth++;
            if (currentMonth > 12)
            {
                currentMonth = 1;
                currentYear++;
            }
        }

        return result;
    }

    private sealed record EntrySummary(
        string Total,
        string IncomeBase,
        BucketTotalsDto ByBucket,
        IReadOnlyList<CategorySpendDto> ByCategory,
        UnlabelledSpendDto Unlabelled,
        double CashShare);

    private static MonthlySpendingDto BuildMonthlySpending(
        int year,
        int month,
        string monthState,
        IReadOnlyList<EntryEntity> entries,
        IReadOnlyDictionary<long, List<PostingEntity>> postingsByEntryId,
        IReadOnlyDictionary<int, AccountEntity> accountsById,
        IReadOnlyDictionary<int, CategoryEntity> categoriesById,
        IReadOnlyList<StatementPeriodEntity> allPeriods,
        HashSet<(int AccountId, string YearMonth)> exemptions)
    {
        var monthEnd = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        var monthLabel = $"{year:D4}-{month:D2}";

        var (isPartial, asOfDate) = ComputeCoverage(monthLabel, monthEnd, accountsById.Values, allPeriods, exemptions);
        var summary = SummarizeEntries(entries, postingsByEntryId, accountsById, categoriesById);

        return new MonthlySpendingDto(
            Month: monthLabel,
            MonthState: monthState,
            IsPartial: isPartial,
            AsOf: asOfDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Total: summary.Total,
            IncomeBase: summary.IncomeBase,
            ByBucket: summary.ByBucket,
            ByCategory: summary.ByCategory,
            Unlabelled: summary.Unlabelled,
            CashShare: summary.CashShare);
    }

    private static EntrySummary SummarizeEntries(
        IReadOnlyList<EntryEntity> entries,
        IReadOnlyDictionary<long, List<PostingEntity>> postingsByEntryId,
        IReadOnlyDictionary<int, AccountEntity> accountsById,
        IReadOnlyDictionary<int, CategoryEntity> categoriesById)
    {
        var needTotal = 0.00m;
        var wantTotal = 0.00m;
        var savingsTotal = 0.00m;
        var unclassifiedTotal = 0.00m;
        var unlabelledCount = 0;
        var incomeBase = 0.00m;
        var cashSpendTotal = 0.00m;

        var categoryTotals = new Dictionary<(int CategoryId, string Name, string Bucket), (decimal Amount, int Count)>();

        foreach (var entry in entries)
        {
            if (!postingsByEntryId.TryGetValue(entry.Id, out var postings))
            {
                continue;
            }

            foreach (var posting in postings)
            {
                if (posting.CategoryId is int categoryId && categoriesById.TryGetValue(categoryId, out var category))
                {
                    if (category.Kind == CategoryKinds.Income)
                    {
                        // Income category postings are credit-normal (negative); negate for positive income total.
                        incomeBase += -posting.Amount;
                        continue;
                    }

                    if (category.Kind == CategoryKinds.Suspense
                        && category.Name == SystemNames.UnclassifiedCategory
                        && entry.Kind == EntryKinds.Unclassified
                        && posting.Amount > 0m)
                    {
                        unclassifiedTotal += posting.Amount;
                        unlabelledCount++;
                        continue;
                    }

                    if (category.Kind == CategoryKinds.Expense)
                    {
                        var effectiveBucket = !string.IsNullOrWhiteSpace(posting.BucketOverride)
                            ? posting.BucketOverride
                            : category.DefaultBucket;

                        if (effectiveBucket == Buckets.Need)
                        {
                            needTotal += posting.Amount;
                        }
                        else if (effectiveBucket == Buckets.Want)
                        {
                            wantTotal += posting.Amount;
                        }

                        if (category.Name == SystemNames.CashNotItemisedCategory)
                        {
                            cashSpendTotal += posting.Amount;
                        }

                        var key = (category.Id, category.Name, effectiveBucket);
                        var current = categoryTotals.GetValueOrDefault(key);
                        categoryTotals[key] = (current.Amount + posting.Amount, current.Count + 1);
                    }

                    continue;
                }

                if (posting.AccountId is int accountId && accountsById.TryGetValue(accountId, out var account))
                {
                    if (account.Kind == AccountKinds.Clearing
                        && account.Name == SystemNames.SalaryClearingAccount
                        && posting.Amount < 0m)
                    {
                        // D-057: Salary clearing credit treated as net income until payslip clears it.
                        incomeBase += -posting.Amount;
                    }
                    else if (entry.Kind == EntryKinds.Investment
                        && account.Kind == AccountKinds.Clearing
                        && posting.Amount > 0m)
                    {
                        savingsTotal += posting.Amount;
                    }
                    else if (SavingsAssetAccountKinds.Contains(account.Kind)
                        && entry.Kind is EntryKinds.Investment or EntryKinds.Transfer or EntryKinds.Adjustment)
                    {
                        savingsTotal += posting.Amount;
                    }
                }
            }
        }

        var totalSpend = needTotal + wantTotal + unclassifiedTotal;
        var unlabelledShare = totalSpend > 0m
            ? Math.Clamp(Math.Round((double)(unclassifiedTotal / totalSpend), 4, MidpointRounding.AwayFromZero), 0d, 1d)
            : 0d;
        var cashShare = totalSpend > 0m && cashSpendTotal > 0m
            ? Math.Clamp(Math.Round((double)(cashSpendTotal / totalSpend), 4, MidpointRounding.AwayFromZero), 0d, 1d)
            : 0d;

        var byCategory = categoryTotals
            .Where(static kvp => kvp.Value.Amount != 0m)
            .OrderByDescending(static kvp => kvp.Value.Amount)
            .ThenBy(static kvp => kvp.Key.CategoryId)
            .Select(static kvp => new CategorySpendDto(
                CategoryId: kvp.Key.CategoryId,
                Name: kvp.Key.Name,
                Bucket: kvp.Key.Bucket,
                Amount: Money.FromDecimal(kvp.Value.Amount).ToApiString(),
                Count: kvp.Value.Count))
            .ToList();

        return new EntrySummary(
            Total: Money.FromDecimal(totalSpend).ToApiString(),
            IncomeBase: Money.FromDecimal(incomeBase).ToApiString(),
            ByBucket: new BucketTotalsDto(
                Need: Money.FromDecimal(needTotal).ToApiString(),
                Want: Money.FromDecimal(wantTotal).ToApiString(),
                Savings: Money.FromDecimal(savingsTotal).ToApiString(),
                Unclassified: Money.FromDecimal(unclassifiedTotal).ToApiString()),
            ByCategory: byCategory,
            Unlabelled: new UnlabelledSpendDto(
                Amount: Money.FromDecimal(unclassifiedTotal).ToApiString(),
                Share: unlabelledShare,
                Count: unlabelledCount),
            CashShare: cashShare);
    }

    private static (bool IsPartial, DateOnly? AsOf) ComputeCoverage(
        string monthLabel,
        DateOnly monthEnd,
        IEnumerable<AccountEntity> allAccounts,
        IReadOnlyList<StatementPeriodEntity> periods,
        HashSet<(int AccountId, string YearMonth)> exemptions)
    {
        var spendingAccounts = allAccounts
            .Where(a => a.ArchivedAt is null
                && a.Kind != AccountKinds.Clearing
                && a.IsSpendingAccount
                && a.OpeningDate <= monthEnd
                && !exemptions.Contains((a.Id, monthLabel)))
            .ToList();

        if (spendingAccounts.Count == 0)
        {
            return (false, null);
        }

        DateOnly? earliestCoverage = null;
        foreach (var account in spendingAccounts)
        {
            var coveredTo = periods
                .Where(p => p.AccountId == account.Id && p.PeriodStart <= monthEnd)
                .Select(static p => (DateOnly?)p.PeriodEnd)
                .Max();

            if (coveredTo is null)
            {
                return (true, null);
            }

            if (earliestCoverage is null || coveredTo.Value < earliestCoverage.Value)
            {
                earliestCoverage = coveredTo.Value;
            }
        }

        var capped = earliestCoverage!.Value > monthEnd ? monthEnd : earliestCoverage.Value;
        return (earliestCoverage.Value < monthEnd, capped);
    }

    private static (int Year, int Month) ParseYearMonth(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value) || !YearMonthRegex().IsMatch(value))
        {
            var label = paramName switch
            {
                "from" => "Start month",
                "to" => "End month",
                "months" => "Selected month",
                _ => "Month",
            };
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", $"{label} must be a valid month (YYYY-MM).");
        }

        var year = int.Parse(value.AsSpan(0, 4), CultureInfo.InvariantCulture);
        var month = int.Parse(value.AsSpan(5, 2), CultureInfo.InvariantCulture);
        return (year, month);
    }

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$", RegexOptions.CultureInvariant)]
    private static partial Regex YearMonthRegex();
}
