using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Endpoints;

public sealed record AccountDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("loanGroup")] string? LoanGroup,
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
    [property: JsonPropertyName("archived")] bool Archived,
    [property: JsonPropertyName("canDelete")] bool CanDelete);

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

                if (!TryParseOptionalLoanGroup(root, isMoneyLent: kind == AccountKinds.MoneyLent, out var loanGroup, out _, out var loanGroupError))
                {
                    return ApiMessages.ValidationProblem(loanGroupError!);
                }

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

                if (!TryParseMaskedIdentifier(root, required: AccountKinds.RequiresMaskedIdentifier(kind), out var maskedIdentifier, out var maskedError))
                {
                    return ApiMessages.ValidationProblem(maskedError!);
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

                if (maskedIdentifier is not null)
                {
                    var maskedConflict = await FindMaskedIdentifierConflictAsync(
                        db,
                        institution,
                        maskedIdentifier,
                        excludeAccountId: null,
                        context.RequestAborted).ConfigureAwait(false);
                    if (maskedConflict is not null)
                    {
                        return maskedConflict;
                    }
                }

                var now = timeProvider.GetUtcNow();
                var account = new AccountEntity
                {
                    Kind = kind,
                    Name = name,
                    LoanGroup = loanGroup,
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
                var hasOpeningDate = root.TryGetProperty("openingDate", out var openingDateEl);
                var hasKind = root.TryGetProperty("kind", out var kindEl);
                var hasInstitution = root.TryGetProperty("institution", out var institutionEl);
                var hasCurrency = root.TryGetProperty("currency", out var currencyEl);
                if (hasArchived && (hasOpeningBalance || hasOpeningDate || hasKind || hasInstitution || hasCurrency))
                {
                    return ApiMessages.ValidationProblem("Archive changes must be saved separately from opening or setup changes.");
                }

                var usedAccountIds = await GetUsedAccountIdsAsync(db, [account.Id], context.RequestAborted).ConfigureAwait(false);
                var hasActivity = usedAccountIds.Contains(account.Id);

                var now = timeProvider.GetUtcNow();
                var oldKind = account.Kind;
                var oldName = account.Name;
                var oldLoanGroup = account.LoanGroup;
                var oldInstitution = account.Institution;
                var oldMasked = account.MaskedIdentifier;
                var oldCurrency = account.Currency;
                var oldOpeningDate = account.OpeningDate;
                var oldOpening = account.OpeningBalance;
                var oldMaturityDate = account.MaturityDate;
                var maturityChanged = false;
                var oldRate = account.AnnualRatePercent;
                var oldPrincipalOrInstalment = account.PrincipalOrInstalment;
                var oldMaturityAmount = account.MaturityAmount;
                var oldStatementDueDay = account.StatementDueDay;
                var termsChanged = false;
                var setupChanged = false;
                var wasArchived = account.ArchivedAt is not null;
                var archiveChanged = false;

                if (hasKind)
                {
                    if (kindEl.ValueKind != JsonValueKind.String
                        || kindEl.GetString() is not { } newKind
                        || !AccountKinds.All.Contains(newKind)
                        || newKind == AccountKinds.Clearing)
                    {
                        return ApiMessages.ValidationProblem("Please select a valid account type.");
                    }

                    if (!string.Equals(newKind, account.Kind, StringComparison.Ordinal))
                    {
                        if (hasActivity)
                        {
                            return TrueTallyProblem.Result(
                                StatusCodes.Status409Conflict,
                                "account_in_use",
                                "Account is already in use",
                                "Account type cannot be changed once imported statements or transactions exist.");
                        }

                        account.Kind = newKind;
                        account.IsSpendingAccount = newKind is AccountKinds.Savings or AccountKinds.CreditCard;
                        setupChanged = true;
                    }
                }

                if (hasInstitution)
                {
                    if (institutionEl.ValueKind != JsonValueKind.String
                        || institutionEl.GetString() is not { } newInstitution
                        || !Institutions.All.Contains(newInstitution))
                    {
                        return ApiMessages.ValidationProblem("Please select a valid bank or institution.");
                    }

                    if (!string.Equals(newInstitution, account.Institution, StringComparison.Ordinal))
                    {
                        if (hasActivity)
                        {
                            return TrueTallyProblem.Result(
                                StatusCodes.Status409Conflict,
                                "account_in_use",
                                "Account is already in use",
                                "Bank or institution cannot be changed once imported statements or transactions exist.");
                        }

                        account.Institution = newInstitution;
                        setupChanged = true;
                    }
                }

                if (hasCurrency)
                {
                    if (currencyEl.ValueKind != JsonValueKind.String
                        || currencyEl.GetString() is not { } newCurrency
                        || !CurrencyRegex().IsMatch(newCurrency))
                    {
                        return ApiMessages.ValidationProblem("Currency must be a 3-letter currency code (such as INR or USD).");
                    }

                    if (!string.Equals(newCurrency, account.Currency, StringComparison.Ordinal))
                    {
                        if (hasActivity)
                        {
                            return TrueTallyProblem.Result(
                                StatusCodes.Status409Conflict,
                                "account_in_use",
                                "Account is already in use",
                                "Currency cannot be changed once imported statements or transactions exist.");
                        }

                        account.Currency = newCurrency;
                        setupChanged = true;
                    }
                }

                if (hasOpeningDate)
                {
                    if (openingDateEl.ValueKind != JsonValueKind.String
                        || !DateOnly.TryParseExact(openingDateEl.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var newOpeningDate))
                    {
                        return ApiMessages.ValidationProblem("Opening date must be a valid date (YYYY-MM-DD).");
                    }

                    if (newOpeningDate != oldOpeningDate)
                    {
                        if (hasActivity)
                        {
                            var earliestActivity = await FindEarliestAccountActivityDateAsync(db, account.Id, context.RequestAborted)
                                .ConfigureAwait(false);
                            if (earliestActivity is { } earliest && newOpeningDate > earliest)
                            {
                                return TrueTallyProblem.Result(
                                    StatusCodes.Status409Conflict,
                                    "opening_date_after_activity",
                                    "Opening date conflicts with existing activity",
                                    $"Opening date cannot be moved after the earliest statement or transaction date ({earliest:yyyy-MM-dd}).");
                            }
                        }

                        var rangeStart = newOpeningDate < oldOpeningDate ? newOpeningDate : oldOpeningDate;
                        var rangeEnd = newOpeningDate > oldOpeningDate ? newOpeningDate : oldOpeningDate;
                        var touchedMonths = MonthCoverageService.EnumerateMonths(rangeStart, rangeEnd).ToList();
                        var closedMonth = await db.MonthCloses
                            .AsNoTracking()
                            .Where(m => touchedMonths.Contains(m.YearMonth) && m.State == MonthCloseStates.Closed)
                            .OrderBy(static m => m.YearMonth)
                            .Select(static m => m.YearMonth)
                            .FirstOrDefaultAsync(context.RequestAborted)
                            .ConfigureAwait(false);

                        if (closedMonth is not null)
                        {
                            return TrueTallyProblem.Result(
                                StatusCodes.Status409Conflict,
                                "conflict",
                                "Month is closed",
                                $"Reopen closed month {closedMonth} before moving this account's opening date across it.");
                        }

                        account.OpeningDate = newOpeningDate;
                        setupChanged = true;
                    }
                }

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
                        setupChanged = true;
                    }
                }

                if (TryParseOptionalLoanGroup(
                    root,
                    isMoneyLent: account.Kind == AccountKinds.MoneyLent,
                    out var parsedLoanGroup,
                    out var hasLoanGroup,
                    out var patchLoanGroupError))
                {
                    if (hasLoanGroup && !string.Equals(parsedLoanGroup, account.LoanGroup, StringComparison.Ordinal))
                    {
                        account.LoanGroup = parsedLoanGroup;
                        setupChanged = true;
                    }
                    else if (!hasLoanGroup && account.Kind != AccountKinds.MoneyLent && account.LoanGroup is not null)
                    {
                        account.LoanGroup = null;
                        setupChanged = true;
                    }
                }
                else
                {
                    return ApiMessages.ValidationProblem(patchLoanGroupError!);
                }

                var hasMasked = root.TryGetProperty("maskedIdentifier", out var maskedEl);
                if (hasMasked)
                {
                    if (!TryParseMaskedIdentifier(root, required: false, out var nextMasked, out var maskedError))
                    {
                        return ApiMessages.ValidationProblem(maskedError!);
                    }

                    if (!string.Equals(nextMasked, account.MaskedIdentifier, StringComparison.Ordinal))
                    {
                        account.MaskedIdentifier = nextMasked;
                        setupChanged = true;
                    }
                }

                var kindChangedToRequired = !string.Equals(oldKind, account.Kind, StringComparison.Ordinal)
                    && AccountKinds.RequiresMaskedIdentifier(account.Kind);
                if (AccountKinds.RequiresMaskedIdentifier(account.Kind)
                    && account.MaskedIdentifier is null
                    && (hasMasked || kindChangedToRequired))
                {
                    return ApiMessages.ValidationProblem("Last 4 digits are required for savings, credit card, FD, RD, and loan accounts.");
                }

                if (account.MaskedIdentifier is not null
                    && (!string.Equals(account.MaskedIdentifier, oldMasked, StringComparison.Ordinal)
                        || !string.Equals(account.Institution, oldInstitution, StringComparison.Ordinal)))
                {
                    var maskedConflict = await FindMaskedIdentifierConflictAsync(
                        db,
                        account.Institution,
                        account.MaskedIdentifier,
                        excludeAccountId: account.Id,
                        context.RequestAborted).ConfigureAwait(false);
                    if (maskedConflict is not null)
                    {
                        return maskedConflict;
                    }
                }

                var isDepositAfterKind = account.Kind is AccountKinds.Fd or AccountKinds.Rd;
                var hasMaturityProp = root.TryGetProperty("maturityDate", out var maturityEl);
                if (hasMaturityProp)
                {
                    if (!isDepositAfterKind)
                    {
                        if (maturityEl.ValueKind != JsonValueKind.Null)
                        {
                            return ApiMessages.ValidationProblem("Maturity date can only be set for FD and RD accounts.");
                        }

                        if (account.MaturityDate is not null)
                        {
                            account.MaturityDate = null;
                            maturityChanged = true;
                        }
                    }
                    else
                    {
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
                }
                else if (isDepositAfterKind)
                {
                    if (account.MaturityDate is null)
                    {
                        return ApiMessages.ValidationProblem("Maturity date is required for FD and RD accounts.");
                    }

                    if (account.MaturityDate <= account.OpeningDate)
                    {
                        return ApiMessages.ValidationProblem("Maturity date must be after the opening date.");
                    }
                }
                else if (account.MaturityDate is not null)
                {
                    account.MaturityDate = null;
                    maturityChanged = true;
                }

                if (!TryParseOptionalDepositTerms(
                    root,
                    isDeposit: isDepositAfterKind,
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
                else if (!isDepositAfterKind && account.AnnualRatePercent is not null)
                {
                    account.AnnualRatePercent = null;
                    termsChanged = true;
                }

                if (hasPrincipalOrInstalment && parsedPrincipalOrInstalment != account.PrincipalOrInstalment)
                {
                    account.PrincipalOrInstalment = parsedPrincipalOrInstalment;
                    termsChanged = true;
                }
                else if (!isDepositAfterKind && account.PrincipalOrInstalment is not null)
                {
                    account.PrincipalOrInstalment = null;
                    termsChanged = true;
                }

                if (hasMaturityAmount && parsedMaturityAmount != account.MaturityAmount)
                {
                    account.MaturityAmount = parsedMaturityAmount;
                    termsChanged = true;
                }
                else if (!isDepositAfterKind && account.MaturityAmount is not null)
                {
                    account.MaturityAmount = null;
                    termsChanged = true;
                }

                if (root.TryGetProperty("statementDueDay", out var dueEl))
                {
                    byte? nextDue;
                    if (dueEl.ValueKind == JsonValueKind.Null)
                    {
                        nextDue = null;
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
                        nextDue = (byte)dueInt;
                    }

                    if (nextDue != account.StatementDueDay)
                    {
                        account.StatementDueDay = nextDue;
                        setupChanged = true;
                    }
                }
                else if (account.Kind != AccountKinds.CreditCard && account.StatementDueDay is not null)
                {
                    account.StatementDueDay = null;
                    setupChanged = true;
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
                            var detail = account.Kind == AccountKinds.MoneyLent
                                ? "This person still has an open loan balance. Record or pair repayments until the balance reaches ₹0.00, then archive them."
                                : "This account still has money in it. Label the transactions that empty it (for a matured deposit, split the maturity credit between this account and Interest), then archive it.";
                            return TrueTallyProblem.Result(
                                StatusCodes.Status409Conflict,
                                "account_balance_not_zero",
                                "Balance is not zero",
                                detail);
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

                if (!string.Equals(account.Currency, "INR", StringComparison.Ordinal) && account.OpeningBalance != 0m)
                {
                    return ApiMessages.ValidationProblem("Foreign-currency accounts must start with a 0.00 opening balance.");
                }

                var openingDateChanged = account.OpeningDate != oldOpeningDate;

                if (db.ChangeTracker.HasChanges() || (openingDelta is { } d && !d.IsZero))
                {
                    account.UpdatedAt = now;

                    await using var tx = await db.Database.BeginTransactionAsync(context.RequestAborted).ConfigureAwait(false);

                    if (openingDateChanged)
                    {
                        var existingOpeningEntries = await db.Entries
                            .Where(e => e.Kind == EntryKinds.OpeningBalance
                                && db.Postings.Any(p => p.EntryId == e.Id && p.AccountId == account.Id))
                            .ToListAsync(context.RequestAborted)
                            .ConfigureAwait(false);

                        foreach (var openingEntry in existingOpeningEntries)
                        {
                            openingEntry.EntryDate = account.OpeningDate;
                            openingEntry.UpdatedAt = now;
                        }
                    }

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

                    if (setupChanged)
                    {
                        db.AuditLog.Add(new AuditLogEntity
                        {
                            At = now,
                            Actor = AuditActors.Owner,
                            Action = "account.updated",
                            SubjectTable = "accounts",
                            SubjectId = account.Id.ToString(CultureInfo.InvariantCulture),
                            BeforeJson = JsonSerializer.Serialize(new
                            {
                                kind = oldKind,
                                name = oldName,
                                loanGroup = oldLoanGroup,
                                institution = oldInstitution,
                                maskedIdentifier = oldMasked,
                                currency = oldCurrency,
                                openingDate = oldOpeningDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                statementDueDay = oldStatementDueDay,
                            }),
                            AfterJson = JsonSerializer.Serialize(new
                            {
                                kind = account.Kind,
                                name = account.Name,
                                loanGroup = account.LoanGroup,
                                institution = account.Institution,
                                maskedIdentifier = account.MaskedIdentifier,
                                currency = account.Currency,
                                openingDate = account.OpeningDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                statementDueDay = account.StatementDueDay,
                            }),
                            CreatedAt = now,
                        });

                        logger.Information(
                            "Event {EventCode} account {AccountId} kind {AccountKind}",
                            LogEvents.AccountUpdated,
                            account.Id,
                            account.Kind);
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

        endpoints.MapDelete("/api/accounts/{accountId:int}", async (
            int accountId,
            TrueTallyDbContext db,
            Serilog.ILogger logger,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var account = await db.Accounts
                .FirstOrDefaultAsync(a => a.Id == accountId, cancellationToken)
                .ConfigureAwait(false);

            if (account is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Account not found");
            }

            if (account.Kind == AccountKinds.Clearing)
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status400BadRequest,
                    "validation_failed",
                    "Validation failed",
                    "System clearing accounts cannot be deleted.");
            }

            var usedIds = await GetUsedAccountIdsAsync(db, [account.Id], cancellationToken).ConfigureAwait(false);
            if (usedIds.Contains(account.Id))
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status409Conflict,
                    "account_in_use",
                    "Account is already in use",
                    "This account already has imported statements, transactions, rules, or portfolio records. Empty its balance to ₹0.00 and archive it instead.");
            }

            var now = timeProvider.GetUtcNow();
            await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await AccountLedgerOperations.DeleteUnusedOpeningBalanceEntriesAsync(db, account.Id, cancellationToken)
                .ConfigureAwait(false);

            var linkedDocs = await db.SourceDocuments
                .Where(d => d.AccountId == account.Id || d.SelectedAccountId == account.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var docRef in linkedDocs)
            {
                if (docRef.AccountId == account.Id)
                {
                    docRef.AccountId = null;
                }

                if (docRef.SelectedAccountId == account.Id)
                {
                    docRef.SelectedAccountId = null;
                }
            }

            var linkedSections = await db.StagedStatementSections
                .Where(s => s.MatchedAccountId == account.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var secRef in linkedSections)
            {
                secRef.MatchedAccountId = null;
            }

            var walletSetting = await db.Settings
                .FirstOrDefaultAsync(static s => s.Key == PortfolioAnalyticsService.StockWalletAccountSettingKey, cancellationToken)
                .ConfigureAwait(false);
            if (walletSetting is not null
                && int.TryParse(walletSetting.ValueJson, out var walletAccountId)
                && walletAccountId == account.Id)
            {
                db.Settings.Remove(walletSetting);
            }

            db.Accounts.Remove(account);
            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "account.deleted",
                SubjectTable = "accounts",
                SubjectId = account.Id.ToString(CultureInfo.InvariantCulture),
                BeforeJson = JsonSerializer.Serialize(new
                {
                    account.Id,
                    account.Kind,
                    account.Institution,
                    account.Currency,
                    account.OpeningBalance,
                }),
                CreatedAt = now,
            });

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

            logger.Information(
                "Event {EventCode} account {AccountId} kind {AccountKind}",
                LogEvents.AccountDeleted,
                account.Id,
                account.Kind);

            return Results.NoContent();
        });

        return endpoints;
    }

    private static async Task<HashSet<int>> GetUsedAccountIdsAsync(
        TrueTallyDbContext db,
        IReadOnlyList<int> accountIds,
        CancellationToken cancellationToken)
    {
        var used = new HashSet<int>();
        if (accountIds.Count == 0)
        {
            return used;
        }

        void AddRange(IEnumerable<int> ids)
        {
            foreach (var id in ids)
            {
                used.Add(id);
            }
        }

        AddRange(await (
            from p in db.Postings.AsNoTracking()
            join e in db.Entries.AsNoTracking() on p.EntryId equals e.Id
            where p.AccountId != null
                && accountIds.Contains(p.AccountId.Value)
                && e.Kind != EntryKinds.OpeningBalance
            select p.AccountId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.StatementLines
            .AsNoTracking()
            .Where(l => accountIds.Contains(l.AccountId))
            .Select(static l => l.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.StatementPeriods
            .AsNoTracking()
            .Where(sp => accountIds.Contains(sp.AccountId))
            .Select(static sp => sp.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        var activeDocs = await db.SourceDocuments
            .AsNoTracking()
            .Where(d => d.Status != DocumentStatuses.Undone
                && d.Status != DocumentStatuses.Rejected
                && ((d.AccountId != null && accountIds.Contains(d.AccountId.Value))
                    || (d.SelectedAccountId != null && accountIds.Contains(d.SelectedAccountId.Value))))
            .Select(static d => new { d.AccountId, d.SelectedAccountId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var doc in activeDocs)
        {
            if (doc.AccountId is int docAcctId && accountIds.Contains(docAcctId))
            {
                used.Add(docAcctId);
            }

            if (doc.SelectedAccountId is int selAcctId && accountIds.Contains(selAcctId))
            {
                used.Add(selAcctId);
            }
        }

        AddRange(await (
            from s in db.StagedStatementSections.AsNoTracking()
            join d in db.SourceDocuments.AsNoTracking() on s.DocumentId equals d.Id
            where s.MatchedAccountId != null
                && accountIds.Contains(s.MatchedAccountId.Value)
                && d.Status != DocumentStatuses.Undone
                && d.Status != DocumentStatuses.Rejected
            select s.MatchedAccountId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.LabelSplits
            .AsNoTracking()
            .Where(ls => ls.AccountId != null && accountIds.Contains(ls.AccountId.Value))
            .Select(static ls => ls.AccountId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.Counterparties
            .AsNoTracking()
            .Where(c => c.OwnAccountId != null && accountIds.Contains(c.OwnAccountId.Value))
            .Select(static c => c.OwnAccountId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.CounterpartyRules
            .AsNoTracking()
            .Where(r => r.AccountId != null && accountIds.Contains(r.AccountId.Value))
            .Select(static r => r.AccountId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.CoverageExemptions
            .AsNoTracking()
            .Where(ce => accountIds.Contains(ce.AccountId))
            .Select(static ce => ce.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.ValuationSnapshots
            .AsNoTracking()
            .Where(v => accountIds.Contains(v.AccountId))
            .Select(static v => v.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.FixedDeposits
            .AsNoTracking()
            .Where(fd => accountIds.Contains(fd.AccountId))
            .Select(static fd => fd.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.Loans
            .AsNoTracking()
            .Where(l => accountIds.Contains(l.AccountId))
            .Select(static l => l.AccountId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        AddRange(await db.InstrumentCostAllocations
            .AsNoTracking()
            .Where(a => a.SourceAccountId != null && accountIds.Contains(a.SourceAccountId.Value))
            .Select(static a => a.SourceAccountId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false));

        var transferRefs = await db.TransferLinks
            .AsNoTracking()
            .Where(t => accountIds.Contains(t.FromAccountId)
                || (t.ToAccountId != null && accountIds.Contains(t.ToAccountId.Value)))
            .Select(static t => new { t.FromAccountId, t.ToAccountId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var t in transferRefs)
        {
            if (accountIds.Contains(t.FromAccountId))
            {
                used.Add(t.FromAccountId);
            }

            if (t.ToAccountId is int toId && accountIds.Contains(toId))
            {
                used.Add(toId);
            }
        }

        return used;
    }

    private static async Task<DateOnly?> FindEarliestAccountActivityDateAsync(
        TrueTallyDbContext db,
        int accountId,
        CancellationToken cancellationToken)
    {
        var minLineDate = await db.StatementLines
            .AsNoTracking()
            .Where(l => l.AccountId == accountId)
            .MinAsync(static l => (DateOnly?)l.PostingDate, cancellationToken)
            .ConfigureAwait(false);

        var minPeriodDate = await db.StatementPeriods
            .AsNoTracking()
            .Where(sp => sp.AccountId == accountId)
            .MinAsync(static sp => (DateOnly?)sp.PeriodStart, cancellationToken)
            .ConfigureAwait(false);

        var minEntryDate = await (
            from p in db.Postings.AsNoTracking()
            join e in db.Entries.AsNoTracking() on p.EntryId equals e.Id
            where p.AccountId == accountId && e.Kind != EntryKinds.OpeningBalance
            select (DateOnly?)e.EntryDate)
            .MinAsync(cancellationToken)
            .ConfigureAwait(false);

        DateOnly? earliest = minLineDate;
        if (minPeriodDate is { } pDate && (earliest is null || pDate < earliest.Value))
        {
            earliest = pDate;
        }

        if (minEntryDate is { } eDate && (earliest is null || eDate < earliest.Value))
        {
            earliest = eDate;
        }

        return earliest;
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
        var usedAccountIds = await GetUsedAccountIdsAsync(db, ids, cancellationToken).ConfigureAwait(false);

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
                LoanGroup: a.LoanGroup,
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
                Archived: a.ArchivedAt is not null,
                CanDelete: a.Kind != AccountKinds.Clearing && !usedAccountIds.Contains(a.Id)));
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

    private static bool TryParseOptionalLoanGroup(
        JsonElement root,
        bool isMoneyLent,
        out string? loanGroup,
        out bool hasLoanGroup,
        out string? errorMessage)
    {
        loanGroup = null;
        errorMessage = null;
        hasLoanGroup = root.TryGetProperty("loanGroup", out var groupEl);
        if (!hasLoanGroup || groupEl.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (groupEl.ValueKind != JsonValueKind.String)
        {
            errorMessage = "Loan group must be text (up to 60 characters), or left blank.";
            return false;
        }

        var trimmed = groupEl.GetString()?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (!isMoneyLent)
        {
            errorMessage = "Loan group can only be set for Money lent accounts.";
            return false;
        }

        if (trimmed.Length > 60)
        {
            errorMessage = "Loan group must be 60 characters or fewer.";
            return false;
        }

        loanGroup = trimmed;
        return true;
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

    private static bool TryParseMaskedIdentifier(
        JsonElement root,
        bool required,
        out string? maskedIdentifier,
        out string? errorMessage)
    {
        maskedIdentifier = null;
        errorMessage = null;

        if (!root.TryGetProperty("maskedIdentifier", out var maskedEl) || maskedEl.ValueKind == JsonValueKind.Null)
        {
            if (required)
            {
                errorMessage = "Last 4 digits are required for savings, credit card, FD, RD, and loan accounts.";
                return false;
            }

            return true;
        }

        if (maskedEl.ValueKind != JsonValueKind.String)
        {
            errorMessage = required
                ? "Last 4 digits must be exactly 4 numbers."
                : "Last 4 digits must be exactly 4 numbers (or left blank).";
            return false;
        }

        var trimmed = maskedEl.GetString()?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            if (required)
            {
                errorMessage = "Last 4 digits are required for savings, credit card, FD, RD, and loan accounts.";
                return false;
            }

            return true;
        }

        if (!MaskedDigitsRegex().IsMatch(trimmed))
        {
            errorMessage = required
                ? "Last 4 digits must be exactly 4 numbers."
                : "Last 4 digits must be exactly 4 numbers (or left blank).";
            return false;
        }

        maskedIdentifier = trimmed;
        return true;
    }

    private static async Task<IResult?> FindMaskedIdentifierConflictAsync(
        TrueTallyDbContext db,
        string institution,
        string maskedIdentifier,
        int? excludeAccountId,
        CancellationToken cancellationToken)
    {
        var existing = await db.Accounts
            .AsNoTracking()
            .Where(a => a.Institution == institution
                && a.MaskedIdentifier == maskedIdentifier
                && (excludeAccountId == null || a.Id != excludeAccountId.Value))
            .Select(a => new { a.Name, IsArchived = a.ArchivedAt != null })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (existing is null)
        {
            return null;
        }

        var institutionLabel = FormatInstitutionLabel(institution);
        var detail = existing.IsArchived
            ? $"An archived {institutionLabel} account (\"{existing.Name}\") already uses last 4 digits {maskedIdentifier}. Unarchive it instead of creating a duplicate."
            : $"A {institutionLabel} account (\"{existing.Name}\") already uses last 4 digits {maskedIdentifier}.";

        return TrueTallyProblem.Result(
            StatusCodes.Status409Conflict,
            "conflict",
            "Duplicate last 4 digits",
            detail);
    }

    private static string FormatInstitutionLabel(string institution) => institution switch
    {
        Institutions.Sbi => "SBI",
        Institutions.Axis => "Axis",
        Institutions.SbiCard => "SBI Card",
        Institutions.Icici => "ICICI",
        Institutions.Indmoney => "INDmoney",
        Institutions.Cdsl => "CDSL",
        Institutions.Epfo => "EPFO",
        Institutions.PpfBank => "PPF",
        Institutions.Self => "Self",
        _ => institution,
    };

    [GeneratedRegex(@"^\d{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex MaskedDigitsRegex();

    [GeneratedRegex(@"^[A-Z]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyRegex();

    [GeneratedRegex(@"^\d{1,4}(?:\.\d{1,4})?$", RegexOptions.CultureInvariant)]
    private static partial Regex RatePercentRegex();
}
