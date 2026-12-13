using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Endpoints;

public sealed record AccountDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("institution")] string Institution,
    [property: JsonPropertyName("maskedIdentifier")] string? MaskedIdentifier,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("openingDate")] string OpeningDate,
    [property: JsonPropertyName("openingBalance")] string OpeningBalance,
    [property: JsonPropertyName("maturityDate")] string? MaturityDate,
    [property: JsonPropertyName("annualRatePercent")] string? AnnualRatePercent,
    [property: JsonPropertyName("principalOrInstalment")] string? PrincipalOrInstalment,
    [property: JsonPropertyName("maturityAmount")] string? MaturityAmount,
    [property: JsonPropertyName("matured")] bool Matured,
    [property: JsonPropertyName("readyToArchive")] bool ReadyToArchive,
    [property: JsonPropertyName("balance")] string Balance,
    [property: JsonPropertyName("balanceAsOf")] string? BalanceAsOf,
    [property: JsonPropertyName("isSpendingAccount")] bool IsSpendingAccount,
    [property: JsonPropertyName("statementDueDay")] int? StatementDueDay,
    [property: JsonPropertyName("coveredTo")] string? CoveredTo,
    [property: JsonPropertyName("archived")] bool Archived);

public static partial class AccountEndpoints
{
    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/accounts", async (
            bool? includeArchived,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var showArchived = includeArchived ?? false;
            var accounts = await db.Accounts
                .AsNoTracking()
                .Where(a => showArchived || a.ArchivedAt == null)
                .OrderBy(static a => a.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var result = await BuildAccountDtosAsync(db, accounts, timeProvider, cancellationToken).ConfigureAwait(false);
            return Results.Ok(result);
        });

        endpoints.MapGet("/api/accounts/{accountId:int}", async (
            int accountId,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var account = await db.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == accountId, cancellationToken)
                .ConfigureAwait(false);

            if (account is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Account not found");
            }

            var dtos = await BuildAccountDtosAsync(db, [account], timeProvider, cancellationToken).ConfigureAwait(false);
            return Results.Ok(dtos[0]);
        });

        endpoints.MapPost("/api/accounts", async (
            HttpContext context,
            TrueTallyDbContext db,
            Serilog.ILogger logger,
            TimeProvider timeProvider) =>
        {
            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted)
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

                if (!TryGetRequiredString(root, "kind", out var kind)
                    || !AccountKinds.All.Contains(kind)
                    || kind == AccountKinds.Clearing)
                {
                    return ApiMessages.ValidationProblem("Please select a valid account type.");
                }

                if (!TryGetRequiredString(root, "name", out var rawName)
                    || rawName.Trim().Length is < 1 or > 100)
                {
                    return ApiMessages.ValidationProblem("Account name must be between 1 and 100 characters.");
                }

                var name = rawName.Trim();

                if (!TryGetRequiredString(root, "institution", out var institution)
                    || !Institutions.All.Contains(institution))
                {
                    return ApiMessages.ValidationProblem("Please select a valid bank or institution.");
                }

                if (!TryGetRequiredString(root, "openingDate", out var openingDateStr)
                    || !DateOnly.TryParseExact(openingDateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var openingDate))
                {
                    return ApiMessages.ValidationProblem("Opening date must be a valid date (YYYY-MM-DD).");
                }

                if (!TryGetRequiredString(root, "openingBalance", out var openingBalStr)
                    || !Money.TryParse(openingBalStr, out var openingBalance))
                {
                    return ApiMessages.ValidationProblem("Opening balance must be a valid amount (for example, 0.00 or 25000.00).");
                }

                DateOnly? maturityDate = null;
                decimal? annualRatePercent = null;
                decimal? principalOrInstalment = null;
                decimal? maturityAmount = null;

                if (kind is AccountKinds.Fd or AccountKinds.Rd)
                {
                    if (!root.TryGetProperty("maturityDate", out var maturityEl)
                        || maturityEl.ValueKind == JsonValueKind.Null
                        || (maturityEl.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(maturityEl.GetString())))
                    {
                        return ApiMessages.ValidationProblem("Maturity date is required for FD and RD accounts.");
                    }

                    if (maturityEl.ValueKind != JsonValueKind.String
                        || !DateOnly.TryParseExact(maturityEl.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedMaturity))
                    {
                        return ApiMessages.ValidationProblem("Maturity date must be a valid date (YYYY-MM-DD).");
                    }

                    if (parsedMaturity <= openingDate)
                    {
                        return ApiMessages.ValidationProblem("Maturity date must be after the opening date.");
                    }

                    maturityDate = parsedMaturity;

                    if (TryParseOptionalDepositTerms(
                        root,
                        isDeposit: true,
                        out annualRatePercent,
                        out _,
                        out principalOrInstalment,
                        out _,
                        out maturityAmount,
                        out _,
                        out var termsError))
                    {
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem(termsError!);
                    }
                }
                else
                {
                    if (root.TryGetProperty("maturityDate", out var maturityEl) && maturityEl.ValueKind != JsonValueKind.Null)
                    {
                        return ApiMessages.ValidationProblem("Maturity date can only be set for FD and RD accounts.");
                    }

                    if (!TryParseOptionalDepositTerms(
                        root,
                        isDeposit: false,
                        out _,
                        out _,
                        out _,
                        out _,
                        out _,
                        out _,
                        out var termsError))
                    {
                        return ApiMessages.ValidationProblem(termsError!);
                    }
                }

                string? maskedIdentifier = null;
                if (root.TryGetProperty("maskedIdentifier", out var maskedEl) && maskedEl.ValueKind != JsonValueKind.Null)
                {
                    if (maskedEl.ValueKind != JsonValueKind.String
                        || maskedEl.GetString() is not { } maskedVal
                        || !MaskedDigitsRegex().IsMatch(maskedVal))
                    {
                        return ApiMessages.ValidationProblem("Last 4 digits must be exactly 4 numbers (or left blank).");
                    }

                    maskedIdentifier = maskedVal;
                }

                var currency = kind == AccountKinds.UsBroker ? "USD" : "INR";
                if (root.TryGetProperty("currency", out var currencyEl) && currencyEl.ValueKind != JsonValueKind.Null)
                {
                    if (currencyEl.ValueKind != JsonValueKind.String
                        || currencyEl.GetString() is not { } currVal
                        || !CurrencyRegex().IsMatch(currVal))
                    {
                        return ApiMessages.ValidationProblem("Currency must be a 3-letter currency code (such as INR or USD).");
                    }

                    currency = currVal;
                }

                if (!string.Equals(currency, "INR", StringComparison.Ordinal) && !openingBalance.IsZero)
                {
                    return ApiMessages.ValidationProblem("Foreign-currency accounts must start with a 0.00 opening balance.");
                }

                byte? statementDueDay = null;
                if (root.TryGetProperty("statementDueDay", out var dueEl) && dueEl.ValueKind != JsonValueKind.Null)
                {
                    if (kind != AccountKinds.CreditCard
                        || dueEl.ValueKind != JsonValueKind.Number
                        || !dueEl.TryGetInt32(out var dueInt)
                        || dueInt is < 1 or > 31)
                    {
                        return ApiMessages.ValidationProblem("Statement due day (1 to 31) can only be set for credit card accounts.");
                    }

                    statementDueDay = (byte)dueInt;
                }

                var duplicate = await db.Accounts
                    .AsNoTracking()
                    .AnyAsync(a => a.Name == name, context.RequestAborted)
                    .ConfigureAwait(false);

                if (duplicate)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status409Conflict, "conflict", "Account already exists");
                }

                var now = timeProvider.GetUtcNow();
                var account = new AccountEntity
                {
                    Kind = kind,
                    Name = name,
                    Institution = institution,
                    MaskedIdentifier = maskedIdentifier,
                    Currency = currency,
                    OpeningDate = openingDate,
                    MaturityDate = maturityDate,
                    AnnualRatePercent = annualRatePercent,
                    PrincipalOrInstalment = principalOrInstalment,
                    MaturityAmount = maturityAmount,
                    OpeningBalance = openingBalance.Amount,
                    IsSpendingAccount = kind is AccountKinds.Savings or AccountKinds.CreditCard,
                    StatementDueDay = statementDueDay,
                    CreatedAt = now,
                    UpdatedAt = now,
                };

                await using var tx = await db.Database.BeginTransactionAsync(context.RequestAborted).ConfigureAwait(false);

                db.Accounts.Add(account);
                await db.SaveChangesAsync(context.RequestAborted).ConfigureAwait(false);

                if (!openingBalance.IsZero)
                {
                    await AccountLedgerOperations.PostOpeningBalanceEntryAsync(
                        db,
                        account,
                        openingBalance,
                        description: "Opening balance",
                        now,
                        context.RequestAborted).ConfigureAwait(false);
                }

                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = "account.create",
                    SubjectTable = "accounts",
                    SubjectId = account.Id.ToString(CultureInfo.InvariantCulture),
                    BeforeJson = null,
                    AfterJson = JsonSerializer.Serialize(new { account.Id, account.Kind, account.Currency, account.OpeningBalance }),
                    CreatedAt = now,
                });

                await db.SaveChangesAsync(context.RequestAborted).ConfigureAwait(false);
                await tx.CommitAsync(context.RequestAborted).ConfigureAwait(false);

                logger.Information(
                    "Event {EventCode} account {AccountId} kind {AccountKind}",
                    LogEvents.AccountCreated,
                    account.Id,
                    account.Kind);

                var dtos = await BuildAccountDtosAsync(db, [account], timeProvider, context.RequestAborted).ConfigureAwait(false);
                return Results.Created($"/api/accounts/{account.Id}", dtos[0]);
            }
        });

        endpoints.MapPatch("/api/accounts/{accountId:int}", async (
            int accountId,
            HttpContext context,
            TrueTallyDbContext db,
            Serilog.ILogger logger,
            TimeProvider timeProvider) =>
        {
            var account = await db.Accounts
                .FirstOrDefaultAsync(a => a.Id == accountId, context.RequestAborted)
                .ConfigureAwait(false);

            if (account is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Account not found");
            }

            if (account.Kind == AccountKinds.Clearing)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "System clearing accounts cannot be modified.");
            }

            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted)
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

                var hasArchived = root.TryGetProperty("archived", out var archivedEl);
                var hasOpeningBalance = root.TryGetProperty("openingBalance", out var openingEl);
                if (hasArchived && hasOpeningBalance)
                {
                    return ApiMessages.ValidationProblem("Change the opening balance and archive in two separate steps.");
                }

                var now = timeProvider.GetUtcNow();
                var oldOpening = account.OpeningBalance;
                var oldMaturityDate = account.MaturityDate;
                var maturityChanged = false;
                var oldRate = account.AnnualRatePercent;
                var oldPrincipalOrInstalment = account.PrincipalOrInstalment;
                var oldMaturityAmount = account.MaturityAmount;
                var termsChanged = false;
                var wasArchived = account.ArchivedAt is not null;
                var archiveChanged = false;

                if (root.TryGetProperty("name", out var nameEl))
                {
                    if (nameEl.ValueKind != JsonValueKind.String
                        || nameEl.GetString()?.Trim() is not { } newName
                        || newName.Length is < 1 or > 100)
                    {
                        return ApiMessages.ValidationProblem("Account name must be between 1 and 100 characters.");
                    }

                    if (!string.Equals(newName, account.Name, StringComparison.Ordinal))
                    {
                        var duplicate = await db.Accounts
                            .AsNoTracking()
                            .AnyAsync(a => a.Id != account.Id && a.Name == newName, context.RequestAborted)
                            .ConfigureAwait(false);

                        if (duplicate)
                        {
                            return ApiMessages.ValidationProblem("Another account already uses that name.");
                        }

                        account.Name = newName;
                    }
                }

                if (root.TryGetProperty("maskedIdentifier", out var maskedEl))
                {
                    if (maskedEl.ValueKind != JsonValueKind.String
                        || maskedEl.GetString() is not { } maskedVal
                        || !MaskedDigitsRegex().IsMatch(maskedVal))
                    {
                        return ApiMessages.ValidationProblem("Last 4 digits must be exactly 4 numbers (or left blank).");
                    }

                    account.MaskedIdentifier = maskedVal;
                }

                if (root.TryGetProperty("maturityDate", out var maturityEl))
                {
                    if (account.Kind is not (AccountKinds.Fd or AccountKinds.Rd))
                    {
                        return ApiMessages.ValidationProblem("Maturity date can only be set for FD and RD accounts.");
                    }

                    if (maturityEl.ValueKind == JsonValueKind.Null)
                    {
                        return ApiMessages.ValidationProblem("Maturity date cannot be cleared.");
                    }

                    if (maturityEl.ValueKind != JsonValueKind.String
                        || !DateOnly.TryParseExact(maturityEl.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var newMaturity))
                    {
                        return ApiMessages.ValidationProblem("Maturity date must be a valid date (YYYY-MM-DD).");
                    }

                    if (newMaturity <= account.OpeningDate)
                    {
                        return ApiMessages.ValidationProblem("Maturity date must be after the opening date.");
                    }

                    if (newMaturity != account.MaturityDate)
                    {
                        maturityChanged = true;
                        account.MaturityDate = newMaturity;
                    }
                }

                if (!TryParseOptionalDepositTerms(
                    root,
                    isDeposit: account.Kind is AccountKinds.Fd or AccountKinds.Rd,
                    out var parsedRate,
                    out var hasRate,
                    out var parsedPrincipalOrInstalment,
                    out var hasPrincipalOrInstalment,
                    out var parsedMaturityAmount,
                    out var hasMaturityAmount,
                    out var patchTermsError))
                {
                    return ApiMessages.ValidationProblem(patchTermsError!);
                }

                if (hasRate && parsedRate != account.AnnualRatePercent)
                {
                    account.AnnualRatePercent = parsedRate;
                    termsChanged = true;
                }

                if (hasPrincipalOrInstalment && parsedPrincipalOrInstalment != account.PrincipalOrInstalment)
                {
                    account.PrincipalOrInstalment = parsedPrincipalOrInstalment;
                    termsChanged = true;
                }

                if (hasMaturityAmount && parsedMaturityAmount != account.MaturityAmount)
                {
                    account.MaturityAmount = parsedMaturityAmount;
                    termsChanged = true;
                }

                if (root.TryGetProperty("statementDueDay", out var dueEl))
                {
                    if (dueEl.ValueKind == JsonValueKind.Null)
                    {
                        account.StatementDueDay = null;
                    }
                    else if (account.Kind != AccountKinds.CreditCard
                        || dueEl.ValueKind != JsonValueKind.Number
                        || !dueEl.TryGetInt32(out var dueInt)
                        || dueInt is < 1 or > 31)
                    {
                        return ApiMessages.ValidationProblem("Statement due day (1 to 31, or blank) can only be set for credit card accounts.");
                    }
                    else
                    {
                        account.StatementDueDay = (byte)dueInt;
                    }
                }

                if (hasArchived)
                {
                    if (archivedEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        return ApiMessages.ValidationProblem("Archived setting must be true or false.");
                    }

                    var wantArchive = archivedEl.GetBoolean();
                    if (wantArchive && !wasArchived)
                    {
                        var balances = await ComputeAccountBalancesAsync(db, [account.Id], context.RequestAborted).ConfigureAwait(false);
                        var currentBalance = balances.TryGetValue(account.Id, out var agg) ? agg.Balance : Money.Zero;
                        if (!currentBalance.IsZero)
                        {
                            return TrueTallyProblem.Result(
                                StatusCodes.Status409Conflict,
                                "account_balance_not_zero",
                                "Balance is not zero",
                                "This account still has money in it. Label the transactions that empty it (for a matured deposit, split the maturity credit between this account and Interest), then archive it.");
                        }

                        account.ArchivedAt = now;
                        archiveChanged = true;
                    }
                    else if (!wantArchive && wasArchived)
                    {
                        account.ArchivedAt = null;
                        archiveChanged = true;
                    }
                }

                Money? openingDelta = null;
                if (hasOpeningBalance)
                {
                    if (openingEl.ValueKind != JsonValueKind.String
                        || openingEl.GetString() is not { } openingStr
                        || !Money.TryParse(openingStr, out var newOpening))
                    {
                        return ApiMessages.ValidationProblem("Opening balance must be a valid amount (for example, 0.00 or 25000.00).");
                    }

                    if (!string.Equals(account.Currency, "INR", StringComparison.Ordinal) && !newOpening.IsZero)
                    {
                        return ApiMessages.ValidationProblem("Foreign-currency opening balance changes are not supported yet.");
                    }

                    var currentOpening = Money.FromDecimal(account.OpeningBalance);
                    if (newOpening != currentOpening)
                    {
                        openingDelta = newOpening - currentOpening;
                        account.OpeningBalance = newOpening.Amount;
                    }
                }

                if (db.ChangeTracker.HasChanges() || (openingDelta is { } d && !d.IsZero))
                {
                    account.UpdatedAt = now;

                    await using var tx = await db.Database.BeginTransactionAsync(context.RequestAborted).ConfigureAwait(false);

                    if (openingDelta is { } delta && !delta.IsZero)
                    {
                        await AccountLedgerOperations.PostOpeningBalanceEntryAsync(
                            db,
                            account,
                            delta,
                            description: "Opening balance correction",
                            now,
                            context.RequestAborted).ConfigureAwait(false);

                        db.AuditLog.Add(new AuditLogEntity
                        {
                            At = now,
                            Actor = AuditActors.Owner,
                            Action = "account.opening_adjusted",
                            SubjectTable = "accounts",
                            SubjectId = account.Id.ToString(CultureInfo.InvariantCulture),
                            BeforeJson = JsonSerializer.Serialize(new { openingBalance = oldOpening }),
                            AfterJson = JsonSerializer.Serialize(new { openingBalance = account.OpeningBalance }),
                            CreatedAt = now,
                        });

                        logger.Information(
                            "Event {EventCode} account {AccountId}",
                            LogEvents.AccountOpeningAdjusted,
                            account.Id);
                    }

                    if (maturityChanged)
                    {
                        db.AuditLog.Add(new AuditLogEntity
                        {
                            At = now,
                            Actor = AuditActors.Owner,
                            Action = "account.maturity_changed",
                            SubjectTable = "accounts",
                            SubjectId = account.Id.ToString(CultureInfo.InvariantCulture),
                            BeforeJson = JsonSerializer.Serialize(new { maturityDate = oldMaturityDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }),
                            AfterJson = JsonSerializer.Serialize(new { maturityDate = account.MaturityDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }),
                            CreatedAt = now,
                        });
                    }

                    if (termsChanged)
                    {
                        db.AuditLog.Add(new AuditLogEntity
                        {
                            At = now,
                            Actor = AuditActors.Owner,
                            Action = "account.deposit_terms_changed",
                            SubjectTable = "accounts",
                            SubjectId = account.Id.ToString(CultureInfo.InvariantCulture),
                            BeforeJson = JsonSerializer.Serialize(new
                            {
                                annualRatePercent = oldRate,
                                principalOrInstalment = oldPrincipalOrInstalment,
                                maturityAmount = oldMaturityAmount,
                            }),
                            AfterJson = JsonSerializer.Serialize(new
                            {
                                annualRatePercent = account.AnnualRatePercent,
                                principalOrInstalment = account.PrincipalOrInstalment,
                                maturityAmount = account.MaturityAmount,
                            }),
                            CreatedAt = now,
                        });
                    }

                    if (archiveChanged)
                    {
                        var isArchivedNow = account.ArchivedAt is not null;
                        db.AuditLog.Add(new AuditLogEntity
                        {
                            At = now,
                            Actor = AuditActors.Owner,
                            Action = isArchivedNow ? "account.archived" : "account.unarchived",
                            SubjectTable = "accounts",
                            SubjectId = account.Id.ToString(CultureInfo.InvariantCulture),
                            BeforeJson = JsonSerializer.Serialize(new { archived = wasArchived }),
                            AfterJson = JsonSerializer.Serialize(new { archived = isArchivedNow }),
                            CreatedAt = now,
                        });
                    }

                    await db.SaveChangesAsync(context.RequestAborted).ConfigureAwait(false);
                    await tx.CommitAsync(context.RequestAborted).ConfigureAwait(false);

                    if (archiveChanged)
                    {
                        logger.Information(
                            "Event {EventCode} account {AccountId}",
                            account.ArchivedAt is not null ? LogEvents.AccountArchived : LogEvents.AccountUnarchived,
                            account.Id);
                    }
                }

                var dtos = await BuildAccountDtosAsync(db, [account], timeProvider, context.RequestAborted).ConfigureAwait(false);
                return Results.Ok(dtos[0]);
            }
        });

        return endpoints;
    }

    private sealed record AccountBalanceAggregate(Money Balance, DateOnly? MaxEntryDate);

    private static async Task<Dictionary<int, AccountBalanceAggregate>> ComputeAccountBalancesAsync(
        TrueTallyDbContext db,
        IReadOnlyList<int> accountIds,
        CancellationToken cancellationToken)
    {
        if (accountIds.Count == 0)
        {
            return [];
        }

        var rawAggs = await (
            from p in db.Postings.AsNoTracking()
            join e in db.Entries.AsNoTracking() on p.EntryId equals e.Id
            where e.Posted && p.AccountId != null && accountIds.Contains(p.AccountId.Value)
            select new
            {
                AccountId = p.AccountId!.Value,
                NativeAmount = p.OriginalAmount ?? p.Amount,
                e.EntryDate,
            })
            .GroupBy(static x => x.AccountId)
            .Select(static g => new
            {
                AccountId = g.Key,
                Balance = g.Sum(static x => x.NativeAmount),
                MaxEntryDate = g.Max(static x => x.EntryDate),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rawAggs.ToDictionary(
            static x => x.AccountId,
            static x => new AccountBalanceAggregate(
                Money.FromDecimal(decimal.Round(x.Balance, 2)),
                x.MaxEntryDate));
    }

    private static async Task<List<AccountDto>> BuildAccountDtosAsync(
        TrueTallyDbContext db,
        IReadOnlyList<AccountEntity> accounts,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (accounts.Count == 0)
        {
            return [];
        }

        var ids = accounts.Select(static a => a.Id).ToList();
        var postingAggs = await ComputeAccountBalancesAsync(db, ids, cancellationToken).ConfigureAwait(false);

        var coverageMap = await db.StatementPeriods
            .AsNoTracking()
            .Where(sp => ids.Contains(sp.AccountId))
            .GroupBy(static sp => sp.AccountId)
            .Select(static g => new
            {
                AccountId = g.Key,
                MaxEnd = g.Max(static x => x.PeriodEnd),
            })
            .ToDictionaryAsync(static x => x.AccountId, static x => x.MaxEnd, cancellationToken)
            .ConfigureAwait(false);

        var todayIst = DateOnly.FromDateTime(timeProvider.GetUtcNow().ToOffset(IndiaOffset).DateTime);
        var result = new List<AccountDto>(accounts.Count);
        foreach (var a in accounts)
        {
            var hasAgg = postingAggs.TryGetValue(a.Id, out var agg);
            var balance = hasAgg ? agg!.Balance : Money.Zero;
            var balanceAsOf = hasAgg && agg!.MaxEntryDate is { } maxDate
                ? maxDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null;
            var coveredTo = coverageMap.TryGetValue(a.Id, out var maxEnd)
                ? maxEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null;
            var matured = a.Kind is AccountKinds.Fd or AccountKinds.Rd
                && a.MaturityDate is { } maturityDate
                && maturityDate <= todayIst
                && a.ArchivedAt is null;
            var readyToArchive = matured && balance.IsZero;

            result.Add(new AccountDto(
                Id: a.Id,
                Kind: a.Kind,
                Name: a.Name,
                Institution: a.Institution,
                MaskedIdentifier: a.MaskedIdentifier,
                Currency: a.Currency,
                OpeningDate: a.OpeningDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                OpeningBalance: Money.FromDecimal(a.OpeningBalance).ToApiString(),
                MaturityDate: a.MaturityDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                AnnualRatePercent: a.AnnualRatePercent?.ToString("0.####", CultureInfo.InvariantCulture),
                PrincipalOrInstalment: a.PrincipalOrInstalment is decimal poi ? Money.FromDecimal(poi).ToApiString() : null,
                MaturityAmount: a.MaturityAmount is decimal ma ? Money.FromDecimal(ma).ToApiString() : null,
                Matured: matured,
                ReadyToArchive: readyToArchive,
                Balance: balance.ToApiString(),
                BalanceAsOf: balanceAsOf,
                IsSpendingAccount: a.IsSpendingAccount,
                StatementDueDay: a.StatementDueDay,
                CoveredTo: coveredTo,
                Archived: a.ArchivedAt is not null));
        }

        return result;
    }

    private static bool TryGetRequiredString(JsonElement root, string propertyName, out string value)
    {
        if (root.TryGetProperty(propertyName, out var el)
            && el.ValueKind == JsonValueKind.String
            && el.GetString() is { } text)
        {
            value = text;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryParseOptionalDepositTerms(
        JsonElement root,
        bool isDeposit,
        out decimal? annualRatePercent,
        out bool hasRate,
        out decimal? principalOrInstalment,
        out bool hasPrincipalOrInstalment,
        out decimal? maturityAmount,
        out bool hasMaturityAmount,
        out string? errorMessage)
    {
        annualRatePercent = null;
        hasRate = false;
        principalOrInstalment = null;
        hasPrincipalOrInstalment = false;
        maturityAmount = null;
        hasMaturityAmount = false;
        errorMessage = null;

        hasRate = root.TryGetProperty("annualRatePercent", out var rateEl);
        if (hasRate)
        {
            if (rateEl.ValueKind != JsonValueKind.Null)
            {
                if (!isDeposit)
                {
                    errorMessage = "Interest rate can only be set for FD and RD accounts.";
                    return false;
                }

                if (rateEl.ValueKind != JsonValueKind.String
                    || rateEl.GetString()?.Trim() is not { } rateStr
                    || !RatePercentRegex().IsMatch(rateStr)
                    || !decimal.TryParse(rateStr, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsedRate)
                    || parsedRate is < 0m or > 100m)
                {
                    errorMessage = "Annual interest rate must be between 0 and 100 (up to 4 decimal places).";
                    return false;
                }

                annualRatePercent = parsedRate;
            }
        }

        hasPrincipalOrInstalment = root.TryGetProperty("principalOrInstalment", out var poiEl);
        if (hasPrincipalOrInstalment)
        {
            if (poiEl.ValueKind != JsonValueKind.Null)
            {
                if (!isDeposit)
                {
                    errorMessage = "Principal or instalment can only be set for FD and RD accounts.";
                    return false;
                }

                if (poiEl.ValueKind != JsonValueKind.String
                    || !Money.TryParse(poiEl.GetString(), out var poiMoney)
                    || !poiMoney.IsPositive)
                {
                    errorMessage = "Principal or monthly instalment must be greater than 0.00.";
                    return false;
                }

                principalOrInstalment = poiMoney.Amount;
            }
        }

        hasMaturityAmount = root.TryGetProperty("maturityAmount", out var matAmtEl);
        if (hasMaturityAmount)
        {
            if (matAmtEl.ValueKind != JsonValueKind.Null)
            {
                if (!isDeposit)
                {
                    errorMessage = "Maturity amount can only be set for FD and RD accounts.";
                    return false;
                }

                if (matAmtEl.ValueKind != JsonValueKind.String
                    || !Money.TryParse(matAmtEl.GetString(), out var matMoney)
                    || !matMoney.IsPositive)
                {
                    errorMessage = "Maturity amount must be greater than 0.00.";
                    return false;
                }

                maturityAmount = matMoney.Amount;
            }
        }

        return true;
    }

    [GeneratedRegex(@"^\d{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex MaskedDigitsRegex();

    [GeneratedRegex(@"^[A-Z]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyRegex();

    [GeneratedRegex(@"^\d{1,4}(?:\.\d{1,4})?$", RegexOptions.CultureInvariant)]
    private static partial Regex RatePercentRegex();
}
