using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Ledger;

public sealed record CoverageDto(
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("accountName")] string AccountName,
    [property: JsonPropertyName("isSpendingAccount")] bool IsSpendingAccount,
    [property: JsonPropertyName("coveredTo")] string? CoveredTo,
    [property: JsonPropertyName("nextDueHint")] string? NextDueHint);

public sealed record MonthStateDto(
    [property: JsonPropertyName("yearMonth")] string YearMonth,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("readyToClose")] bool ReadyToClose,
    [property: JsonPropertyName("closedAt")] string? ClosedAt,
    [property: JsonPropertyName("reopenedAt")] string? ReopenedAt);

public sealed record CloseChecklistAccountDto(
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("accountName")] string AccountName,
    [property: JsonPropertyName("coveredTo")] string? CoveredTo,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("gap")] string? Gap,
    [property: JsonPropertyName("ledgerBalance")] string LedgerBalance,
    [property: JsonPropertyName("statementClosingBalance")] string? StatementClosingBalance,
    [property: JsonPropertyName("balancesMatch")] bool? BalancesMatch);

public sealed record CloseChecklistDto(
    [property: JsonPropertyName("yearMonth")] string YearMonth,
    [property: JsonPropertyName("accounts")] IReadOnlyList<CloseChecklistAccountDto> Accounts,
    [property: JsonPropertyName("unlabelledCount")] int UnlabelledCount,
    [property: JsonPropertyName("unlabelledAmount")] string UnlabelledAmount,
    [property: JsonPropertyName("unlabelledShare")] double UnlabelledShare,
    [property: JsonPropertyName("pendingTransfers")] int PendingTransfers,
    [property: JsonPropertyName("canClose")] bool CanClose);

public sealed partial class MonthCoverageService(
    IDbContextFactory<TrueTallyDbContext> dbFactory,
    SpendingAnalyticsService spendingAnalyticsService,
    TimeProvider timeProvider,
    Serilog.ILogger logger)
{
    public async Task<IReadOnlyList<CoverageDto>> GetCoverageAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var accounts = await db.Accounts
            .AsNoTracking()
            .Where(static a => a.ArchivedAt == null && a.Kind != AccountKinds.Clearing)
            .OrderByDescending(static a => a.IsSpendingAccount)
            .ThenBy(static a => a.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var periods = await db.StatementPeriods
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var latestByAccount = periods
            .GroupBy(static p => p.AccountId)
            .ToDictionary(static g => g.Key, static g => g.Max(static p => p.PeriodEnd));

        var result = new List<CoverageDto>(accounts.Count);
        foreach (var account in accounts)
        {
            DateOnly? coveredTo = latestByAccount.TryGetValue(account.Id, out var maxEnd) ? maxEnd : null;
            string? hint = null;
            if (account.IsSpendingAccount)
            {
                if (coveredTo is DateOnly cov)
                {
                    hint = $"Import from {cov.AddDays(1):dd MMM yyyy}";
                }
                else if (account.StatementDueDay is byte dueDay)
                {
                    hint = $"Cycle day {dueDay}; no statement imported";
                }
                else
                {
                    hint = "No statement imported yet";
                }
            }

            result.Add(new CoverageDto(
                AccountId: account.Id,
                AccountName: account.Name,
                IsSpendingAccount: account.IsSpendingAccount,
                CoveredTo: coveredTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                NextDueHint: hint));
        }

        return result;
    }

    public async Task<IReadOnlyList<MonthStateDto>> ListMonthsAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var monthCloses = await db.MonthCloses
            .AsNoTracking()
            .ToDictionaryAsync(static m => m.YearMonth, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        var accounts = await db.Accounts
            .AsNoTracking()
            .Where(static a => a.ArchivedAt == null && a.Kind != AccountKinds.Clearing)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var periods = await db.StatementPeriods
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var exemptions = (await db.CoverageExemptions
                .AsNoTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Select(static e => (e.AccountId, e.YearMonth))
            .ToHashSet();

        var spendingAccountIds = accounts
            .Where(static a => a.IsSpendingAccount)
            .Select(static a => a.Id)
            .ToHashSet();
        var spendingAccountIdList = spendingAccountIds.ToList();

        // Exclude OpeningBalance anchors and non-spending investment/asset accounts (D-081)
        // so historical 2023 account opening dates or LRS/wallet exports do not synthesize stale close months.
        List<DateOnly> entryDates = spendingAccountIdList.Count == 0
            ? []
            : await db.Entries
                .AsNoTracking()
                .Where(e => e.Posted
                    && e.Kind != EntryKinds.OpeningBalance
                    && (db.Postings.Any(p => p.EntryId == e.Id && p.AccountId != null && spendingAccountIdList.Contains(p.AccountId.Value))
                        || !db.Postings.Any(p => p.EntryId == e.Id && p.AccountId != null)))
                .Select(static e => e.EntryDate)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        var yearMonths = new HashSet<string>(monthCloses.Keys, StringComparer.Ordinal);
        var currentUtcDate = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        yearMonths.Add(FormatYearMonth(currentUtcDate));

        foreach (var date in entryDates)
        {
            yearMonths.Add(FormatYearMonth(date));
        }

        foreach (var period in periods)
        {
            if (!spendingAccountIds.Contains(period.AccountId))
            {
                continue;
            }

            foreach (var ym in EnumerateMonths(period.PeriodStart, period.PeriodEnd))
            {
                yearMonths.Add(ym);
            }
        }

        var coveredMaxByAccount = periods
            .GroupBy(static p => p.AccountId)
            .ToDictionary(static g => g.Key, static g => (DateOnly?)g.Max(static p => p.PeriodEnd));

        return yearMonths
            .OrderByDescending(static ym => ym, StringComparer.Ordinal)
            .Select(ym =>
            {
                var (year, month) = ParseYearMonth(ym);
                var monthEnd = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
                var ready = IsMonthReadyToClose(monthEnd, ym, accounts, coveredMaxByAccount, exemptions);
                var closeRow = monthCloses.GetValueOrDefault(ym);

                return new MonthStateDto(
                    YearMonth: ym,
                    State: closeRow?.State ?? MonthCloseStates.Open,
                    ReadyToClose: ready,
                    ClosedAt: closeRow?.ClosedAt?.ToString("O", CultureInfo.InvariantCulture),
                    ReopenedAt: closeRow?.ReopenedAt?.ToString("O", CultureInfo.InvariantCulture));
            })
            .ToList();
    }

    public async Task<CloseChecklistDto> GetCloseChecklistAsync(
        string yearMonth,
        CancellationToken cancellationToken)
    {
        var (year, month) = ParseYearMonth(yearMonth);
        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = new DateOnly(year, month, DateTime.DaysInMonth(year, month));

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var spendingAccounts = await db.Accounts
            .AsNoTracking()
            .Where(a => a.ArchivedAt == null
                && a.Kind != AccountKinds.Clearing
                && a.IsSpendingAccount
                && a.OpeningDate <= monthEnd)
            .OrderBy(static a => a.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var periods = await db.StatementPeriods
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var exemptions = (await db.CoverageExemptions
                .AsNoTracking()
                .Where(e => e.YearMonth == yearMonth)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .Select(static e => e.AccountId)
            .ToHashSet();

        var spendingAccountIds = spendingAccounts.Select(static a => a.Id).ToList();
        var postingSumsByAccount = spendingAccountIds.Count == 0
            ? new Dictionary<int, decimal>()
            : await db.Postings
                .AsNoTracking()
                .Where(p => p.AccountId != null && spendingAccountIds.Contains(p.AccountId.Value))
                .Join(
                    db.Entries.AsNoTracking().Where(e => e.Posted && e.EntryDate <= monthEnd),
                    p => p.EntryId,
                    e => e.Id,
                    (p, _) => new { AccountId = p.AccountId!.Value, p.Amount, p.OriginalAmount })
                .GroupBy(static x => x.AccountId)
                .Select(static g => new { AccountId = g.Key, Sum = g.Sum(static x => x.OriginalAmount ?? x.Amount) })
                .ToDictionaryAsync(static x => x.AccountId, static x => x.Sum, cancellationToken)
                .ConfigureAwait(false);

        var accountItems = new List<CloseChecklistAccountDto>(spendingAccounts.Count);
        var allCoveredOrExempt = true;

        foreach (var account in spendingAccounts)
        {
            var accountPeriods = periods.Where(p => p.AccountId == account.Id).ToList();
            DateOnly? coveredTo = accountPeriods.Count > 0 ? accountPeriods.Max(static p => p.PeriodEnd) : null;
            var isExempt = exemptions.Contains(account.Id);

            string status;
            string? gap = null;
            if (coveredTo is DateOnly cov && cov >= monthEnd)
            {
                status = "covered";
            }
            else if (isExempt)
            {
                status = "exempt";
            }
            else
            {
                status = "gap";
                allCoveredOrExempt = false;
                if (coveredTo is null)
                {
                    gap = "No statement imported";
                }
                else if (coveredTo.Value < monthStart)
                {
                    gap = $"{monthStart:dd MMM} to {monthEnd:dd MMM} missing";
                }
                else
                {
                    gap = $"{coveredTo.Value.AddDays(1):dd MMM} to {monthEnd:dd MMM} missing";
                }
            }

            var ledgerBalance = postingSumsByAccount.GetValueOrDefault(account.Id, 0.00m);
            var closingPeriod = accountPeriods
                .Where(p => p.PeriodEnd == monthEnd)
                .OrderByDescending(static p => p.Id)
                .FirstOrDefault();

            decimal? statementClosing = null;
            bool? balancesMatch = null;
            if (closingPeriod is not null)
            {
                statementClosing = account.Kind switch
                {
                    AccountKinds.CreditCard => -closingPeriod.ClosingBalance,
                    AccountKinds.Loan => -Math.Abs(closingPeriod.ClosingBalance),
                    _ => closingPeriod.ClosingBalance,
                };
                balancesMatch = ledgerBalance == statementClosing;
            }

            accountItems.Add(new CloseChecklistAccountDto(
                AccountId: account.Id,
                AccountName: account.Name,
                CoveredTo: coveredTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Status: status,
                Gap: gap,
                LedgerBalance: Money.FromDecimal(ledgerBalance).ToApiString(),
                StatementClosingBalance: statementClosing is decimal sc ? Money.FromDecimal(sc).ToApiString() : null,
                BalancesMatch: balancesMatch));
        }

        var spending = await spendingAnalyticsService.GetMonthlySpendingAsync(yearMonth, cancellationToken).ConfigureAwait(false);

        var pendingTransfers = await db.TransferLinks
            .AsNoTracking()
            .Where(tl => tl.State == TransferStates.Unmatched || tl.State == TransferStates.Suggested)
            .Join(
                db.StatementLines.AsNoTracking().Where(l => l.PostingDate <= monthEnd),
                tl => new { AccountId = tl.FromAccountId, LineKey = tl.FromLineKey },
                l => new { l.AccountId, l.LineKey },
                (tl, _) => tl.Id)
            .CountAsync(cancellationToken)
            .ConfigureAwait(false);

        return new CloseChecklistDto(
            YearMonth: yearMonth,
            Accounts: accountItems,
            UnlabelledCount: spending.Unlabelled.Count,
            UnlabelledAmount: spending.Unlabelled.Amount,
            UnlabelledShare: spending.Unlabelled.Share,
            PendingTransfers: pendingTransfers,
            CanClose: allCoveredOrExempt);
    }

    public async Task<MonthStateDto> CloseMonthAsync(string yearMonth, CancellationToken cancellationToken)
    {
        var checklist = await GetCloseChecklistAsync(yearMonth, cancellationToken).ConfigureAwait(false);
        if (!checklist.CanClose)
        {
            throw new LineLabelProblemException(
                409,
                "month_not_covered",
                "Month cannot be closed yet",
                "Every active spending account must be covered or exempt before closing the month.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var openSession = await db.ImportSessions
            .OrderByDescending(static s => s.Id)
            .FirstOrDefaultAsync(static s => s.EndedAt == null, cancellationToken)
            .ConfigureAwait(false);

        int? endedSessionId = null;
        if (openSession is not null)
        {
            openSession.EndedAt = now;
            openSession.TargetMonth ??= yearMonth;
            endedSessionId = openSession.Id;
        }

        var monthClose = await db.MonthCloses
            .FirstOrDefaultAsync(m => m.YearMonth == yearMonth, cancellationToken)
            .ConfigureAwait(false);

        var previousState = monthClose?.State ?? MonthCloseStates.Open;
        if (monthClose is null)
        {
            monthClose = new MonthCloseEntity
            {
                YearMonth = yearMonth,
                State = MonthCloseStates.Closed,
                ClosedAt = now,
                ReopenedAt = null,
                ImportSessionId = endedSessionId,
            };
            db.MonthCloses.Add(monthClose);
        }
        else
        {
            monthClose.State = MonthCloseStates.Closed;
            monthClose.ClosedAt = now;
            monthClose.ImportSessionId = endedSessionId ?? monthClose.ImportSessionId;
        }

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "month.close",
            SubjectTable = "month_closes",
            SubjectId = yearMonth,
            BeforeJson = JsonSerializer.Serialize(new { State = previousState }),
            AfterJson = JsonSerializer.Serialize(new { State = monthClose.State, ImportSessionId = endedSessionId }),
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        if (endedSessionId is int sessId)
        {
            logger.Information(
                "Event {EventCode} session {SessionId} month {YearMonth}",
                LogEvents.ImportSessionEnded,
                sessId,
                yearMonth);
        }

        logger.Information("Event {EventCode} month {YearMonth}", LogEvents.MonthClosed, yearMonth);

        return new MonthStateDto(
            YearMonth: yearMonth,
            State: monthClose.State,
            ReadyToClose: true,
            ClosedAt: monthClose.ClosedAt?.ToString("O", CultureInfo.InvariantCulture),
            ReopenedAt: monthClose.ReopenedAt?.ToString("O", CultureInfo.InvariantCulture));
    }

    public async Task AddCoverageExemptionAsync(
        string yearMonth,
        JsonElement body,
        CancellationToken cancellationToken)
    {
        ParseYearMonth(yearMonth);

        if (body.ValueKind != JsonValueKind.Object)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", ApiMessages.InvalidRequestFormat);
        }

        if (!body.TryGetProperty("accountId", out var accEl)
            || accEl.ValueKind != JsonValueKind.Number
            || !accEl.TryGetInt32(out var accountId)
            || accountId <= 0)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please select a valid account.");
        }

        string? reason = null;
        if (body.TryGetProperty("reason", out var reasonEl) && reasonEl.ValueKind != JsonValueKind.Null)
        {
            if (reasonEl.ValueKind != JsonValueKind.String)
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Exemption reason must be text.");
            }

            reason = reasonEl.GetString()?.Trim();
            if (reason is { Length: > 100 })
            {
                throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Exemption reason cannot be longer than 100 characters.");
            }
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var account = await db.Accounts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == accountId, cancellationToken)
            .ConfigureAwait(false);

        if (account is null || account.ArchivedAt is not null || account.Kind == AccountKinds.Clearing)
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "The selected account was not found, has been archived, or cannot be exempted.");
        }

        var existing = await db.CoverageExemptions
            .FirstOrDefaultAsync(e => e.AccountId == accountId && e.YearMonth == yearMonth, cancellationToken)
            .ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        if (existing is null)
        {
            db.CoverageExemptions.Add(new CoverageExemptionEntity
            {
                AccountId = accountId,
                YearMonth = yearMonth,
                Reason = reason,
            });
        }
        else
        {
            existing.Reason = reason;
        }

        db.AuditLog.Add(new AuditLogEntity
        {
            At = now,
            Actor = AuditActors.Owner,
            Action = "coverage.exempt",
            SubjectTable = "coverage_exemptions",
            SubjectId = $"{accountId}:{yearMonth}",
            BeforeJson = null,
            AfterJson = JsonSerializer.Serialize(new { AccountId = accountId, YearMonth = yearMonth }),
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        logger.Information("Event {EventCode} account {AccountId} month {YearMonth}", LogEvents.CoverageExempted, accountId, yearMonth);
    }

    internal static IEnumerable<string> EnumerateMonths(DateOnly start, DateOnly end)
    {
        var cur = new DateOnly(start.Year, start.Month, 1);
        var limit = new DateOnly(end.Year, end.Month, 1);
        while (cur <= limit)
        {
            yield return FormatYearMonth(cur);
            cur = cur.AddMonths(1);
        }
    }

    internal static string FormatYearMonth(DateOnly date) => $"{date.Year:D4}-{date.Month:D2}";

    private static bool IsMonthReadyToClose(
        DateOnly monthEnd,
        string yearMonth,
        IReadOnlyList<AccountEntity> activeAccounts,
        IReadOnlyDictionary<int, DateOnly?> coveredMaxByAccount,
        HashSet<(int AccountId, string YearMonth)> exemptions)
    {
        foreach (var account in activeAccounts)
        {
            if (!account.IsSpendingAccount || account.OpeningDate > monthEnd)
            {
                continue;
            }

            if (exemptions.Contains((account.Id, yearMonth)))
            {
                continue;
            }

            if (!coveredMaxByAccount.TryGetValue(account.Id, out var cov) || cov is null || cov.Value < monthEnd)
            {
                return false;
            }
        }

        return true;
    }

    private static (int Year, int Month) ParseYearMonth(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !YearMonthRegex().IsMatch(value))
        {
            throw new LineLabelProblemException(400, "validation_failed", "Validation failed", "Please choose a valid month (YYYY-MM).");
        }

        var year = int.Parse(value.AsSpan(0, 4), CultureInfo.InvariantCulture);
        var month = int.Parse(value.AsSpan(5, 2), CultureInfo.InvariantCulture);
        return (year, month);
    }

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$", RegexOptions.CultureInvariant)]
    private static partial Regex YearMonthRegex();
}
