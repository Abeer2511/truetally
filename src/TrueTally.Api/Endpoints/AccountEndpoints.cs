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
    [property: JsonPropertyName("balance")] string Balance,
    [property: JsonPropertyName("balanceAsOf")] string? BalanceAsOf,
    [property: JsonPropertyName("isSpendingAccount")] bool IsSpendingAccount,
    [property: JsonPropertyName("statementDueDay")] int? StatementDueDay,
    [property: JsonPropertyName("coveredTo")] string? CoveredTo,
    [property: JsonPropertyName("archived")] bool Archived);

public static partial class AccountEndpoints
{
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/accounts", async (
            bool? includeArchived,
            TrueTallyDbContext db,
            CancellationToken cancellationToken) =>
        {
            var showArchived = includeArchived ?? false;
            var accounts = await db.Accounts
                .AsNoTracking()
                .Where(a => showArchived || a.ArchivedAt == null)
                .OrderBy(static a => a.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var result = await BuildAccountDtosAsync(db, accounts, cancellationToken).ConfigureAwait(false);
            return Results.Ok(result);
        });

        endpoints.MapGet("/api/accounts/{accountId:int}", async (
            int accountId,
            TrueTallyDbContext db,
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

            var dtos = await BuildAccountDtosAsync(db, [account], cancellationToken).ConfigureAwait(false);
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
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Request body must be valid JSON.");
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Account input must be a JSON object.");
                }

                if (!TryGetRequiredString(root, "kind", out var kind)
                    || !AccountKinds.All.Contains(kind)
                    || kind == AccountKinds.Clearing)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Valid non-clearing account kind is required.");
                }

                if (!TryGetRequiredString(root, "name", out var rawName)
                    || rawName.Trim().Length is < 1 or > 100)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Account name must be 1 to 100 characters.");
                }

                var name = rawName.Trim();

                if (!TryGetRequiredString(root, "institution", out var institution)
                    || !Institutions.All.Contains(institution))
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Valid institution is required.");
                }

                if (!TryGetRequiredString(root, "openingDate", out var openingDateStr)
                    || !DateOnly.TryParseExact(openingDateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var openingDate))
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "openingDate must be YYYY-MM-DD.");
                }

                if (!TryGetRequiredString(root, "openingBalance", out var openingBalStr)
                    || !Money.TryParse(openingBalStr, out var openingBalance))
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "openingBalance must be a valid decimal money string.");
                }

                string? maskedIdentifier = null;
                if (root.TryGetProperty("maskedIdentifier", out var maskedEl) && maskedEl.ValueKind != JsonValueKind.Null)
                {
                    if (maskedEl.ValueKind != JsonValueKind.String
                        || maskedEl.GetString() is not { } maskedVal
                        || !MaskedDigitsRegex().IsMatch(maskedVal))
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "maskedIdentifier must be 4 digits.");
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
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "currency must be a 3-letter uppercase ISO code.");
                    }

                    currency = currVal;
                }

                if (!string.Equals(currency, "INR", StringComparison.Ordinal) && !openingBalance.IsZero)
                {
                    return TrueTallyProblem.Result(
                        StatusCodes.Status400BadRequest,
                        "validation_failed",
                        "Validation failed",
                        "Non-INR accounts must be created with 0.00 openingBalance; FX opening entries require an exchange rate.");
                }

                byte? statementDueDay = null;
                if (root.TryGetProperty("statementDueDay", out var dueEl) && dueEl.ValueKind != JsonValueKind.Null)
                {
                    if (kind != AccountKinds.CreditCard
                        || dueEl.ValueKind != JsonValueKind.Number
                        || !dueEl.TryGetInt32(out var dueInt)
                        || dueInt is < 1 or > 31)
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "statementDueDay (1-31) applies to credit cards only.");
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
                    await PostOpeningBalanceEntryAsync(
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

                var dtos = await BuildAccountDtosAsync(db, [account], context.RequestAborted).ConfigureAwait(false);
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
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Request body must be valid JSON.");
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Patch body must be a JSON object.");
                }

                var now = timeProvider.GetUtcNow();
                var oldOpening = account.OpeningBalance;

                if (root.TryGetProperty("name", out var nameEl))
                {
                    if (nameEl.ValueKind != JsonValueKind.String
                        || nameEl.GetString()?.Trim() is not { } newName
                        || newName.Length is < 1 or > 100)
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Account name must be 1 to 100 characters.");
                    }

                    if (!string.Equals(newName, account.Name, StringComparison.Ordinal))
                    {
                        var duplicate = await db.Accounts
                            .AsNoTracking()
                            .AnyAsync(a => a.Id != account.Id && a.Name == newName, context.RequestAborted)
                            .ConfigureAwait(false);

                        if (duplicate)
                        {
                            return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Another account already uses that name.");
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
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "maskedIdentifier must be 4 digits.");
                    }

                    account.MaskedIdentifier = maskedVal;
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
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "statementDueDay (1-31 or null) applies to credit cards only.");
                    }
                    else
                    {
                        account.StatementDueDay = (byte)dueInt;
                    }
                }

                if (root.TryGetProperty("archived", out var archivedEl))
                {
                    if (archivedEl.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "archived must be boolean.");
                    }

                    var archive = archivedEl.GetBoolean();
                    account.ArchivedAt = archive ? (account.ArchivedAt ?? now) : null;
                }

                Money? openingDelta = null;
                if (root.TryGetProperty("openingBalance", out var openingEl))
                {
                    if (openingEl.ValueKind != JsonValueKind.String
                        || openingEl.GetString() is not { } openingStr
                        || !Money.TryParse(openingStr, out var newOpening))
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "openingBalance must be a valid decimal money string.");
                    }

                    if (!string.Equals(account.Currency, "INR", StringComparison.Ordinal) && !newOpening.IsZero)
                    {
                        return TrueTallyProblem.Result(
                            StatusCodes.Status400BadRequest,
                            "validation_failed",
                            "Validation failed",
                            "Non-INR opening balance adjustments require FX rate support.");
                    }

                    var currentOpening = Money.FromDecimal(account.OpeningBalance);
                    if (newOpening != currentOpening)
                    {
                        openingDelta = newOpening - currentOpening;
                        account.OpeningBalance = newOpening.Amount;
                    }
                }

                account.UpdatedAt = now;

                await using var tx = await db.Database.BeginTransactionAsync(context.RequestAborted).ConfigureAwait(false);

                if (openingDelta is { } delta && !delta.IsZero)
                {
                    await PostOpeningBalanceEntryAsync(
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

                await db.SaveChangesAsync(context.RequestAborted).ConfigureAwait(false);
                await tx.CommitAsync(context.RequestAborted).ConfigureAwait(false);

                var dtos = await BuildAccountDtosAsync(db, [account], context.RequestAborted).ConfigureAwait(false);
                return Results.Ok(dtos[0]);
            }
        });

        return endpoints;
    }

    private static async Task PostOpeningBalanceEntryAsync(
        TrueTallyDbContext db,
        AccountEntity account,
        Money delta,
        string description,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var equityCategory = await db.Categories
            .AsNoTracking()
            .SingleAsync(
                static c => c.Kind == CategoryKinds.Equity && c.Name == SystemNames.OpeningBalanceCategory,
                cancellationToken)
            .ConfigureAwait(false);

        var built = EntryBuilder
            .Create(account.OpeningDate, EntryKinds.OpeningBalance, EntryOrigins.Manual, description)
            .AddAccountPosting(account.Id, account.Kind, delta)
            .AddCategoryPosting(
                equityCategory.Id,
                equityCategory.Kind,
                equityCategory.Name,
                LedgerSignConventions.OpeningBalanceEquityPosting(delta))
            .Build();

        var entry = new EntryEntity
        {
            EntryDate = built.EntryDate,
            Kind = built.Kind,
            Origin = built.Origin,
            Description = built.Description,
            Posted = false,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.Entries.Add(entry);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        foreach (var posting in built.Postings)
        {
            db.Postings.Add(new PostingEntity
            {
                EntryId = entry.Id,
                AccountId = posting.Target is PostingTarget.Account a ? a.AccountId : null,
                CategoryId = posting.Target is PostingTarget.Category c ? c.CategoryId : null,
                Amount = posting.Amount.Amount,
                BucketOverride = posting.BucketOverride,
                Memo = posting.Memo,
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        entry.Posted = true;
        entry.PostedAt = now;
        entry.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<List<AccountDto>> BuildAccountDtosAsync(
        TrueTallyDbContext db,
        IReadOnlyList<AccountEntity> accounts,
        CancellationToken cancellationToken)
    {
        if (accounts.Count == 0)
        {
            return [];
        }

        var ids = accounts.Select(static a => a.Id).ToList();

        var postingAggs = await (
            from p in db.Postings.AsNoTracking()
            join e in db.Entries.AsNoTracking() on p.EntryId equals e.Id
            where e.Posted && p.AccountId != null && ids.Contains(p.AccountId.Value)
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
            .ToDictionaryAsync(static x => x.AccountId, cancellationToken)
            .ConfigureAwait(false);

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

        var result = new List<AccountDto>(accounts.Count);
        foreach (var a in accounts)
        {
            var hasAgg = postingAggs.TryGetValue(a.Id, out var agg);
            var balance = hasAgg ? Money.FromDecimal(decimal.Round(agg!.Balance, 2)) : Money.Zero;
            var balanceAsOf = hasAgg ? agg!.MaxEntryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
            var coveredTo = coverageMap.TryGetValue(a.Id, out var maxEnd)
                ? maxEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : null;

            result.Add(new AccountDto(
                Id: a.Id,
                Kind: a.Kind,
                Name: a.Name,
                Institution: a.Institution,
                MaskedIdentifier: a.MaskedIdentifier,
                Currency: a.Currency,
                OpeningDate: a.OpeningDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                OpeningBalance: Money.FromDecimal(a.OpeningBalance).ToApiString(),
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

    [GeneratedRegex(@"^\d{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex MaskedDigitsRegex();

    [GeneratedRegex(@"^[A-Z]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyRegex();
}
