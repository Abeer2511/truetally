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

public sealed record FixedDepositDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("principalOrInstalment")] string PrincipalOrInstalment,
    [property: JsonPropertyName("annualRatePercent")] string AnnualRatePercent,
    [property: JsonPropertyName("compounding")] string Compounding,
    [property: JsonPropertyName("startDate")] string StartDate,
    [property: JsonPropertyName("maturityDate")] string MaturityDate,
    [property: JsonPropertyName("maturityAmount")] string? MaturityAmount,
    [property: JsonPropertyName("createdAt")] string CreatedAt,
    [property: JsonPropertyName("updatedAt")] string UpdatedAt);

public sealed record FixedDepositInputDto(
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("kind")] string? Kind,
    [property: JsonPropertyName("principalOrInstalment")] string? PrincipalOrInstalment,
    [property: JsonPropertyName("annualRatePercent")] string? AnnualRatePercent,
    [property: JsonPropertyName("compounding")] string? Compounding,
    [property: JsonPropertyName("startDate")] string? StartDate,
    [property: JsonPropertyName("maturityDate")] string? MaturityDate,
    [property: JsonPropertyName("maturityAmount")] string? MaturityAmount);

public sealed record FixedDepositPatchDto(
    [property: JsonPropertyName("principalOrInstalment")] string? PrincipalOrInstalment,
    [property: JsonPropertyName("annualRatePercent")] string? AnnualRatePercent,
    [property: JsonPropertyName("compounding")] string? Compounding,
    [property: JsonPropertyName("maturityDate")] string? MaturityDate,
    [property: JsonPropertyName("maturityAmount")] string? MaturityAmount);

public sealed record InsurancePolicyDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("insurer")] string Insurer,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("sumAssured")] string SumAssured,
    [property: JsonPropertyName("premium")] string Premium,
    [property: JsonPropertyName("frequency")] string Frequency,
    [property: JsonPropertyName("renewalDate")] string? RenewalDate,
    [property: JsonPropertyName("createdAt")] string CreatedAt,
    [property: JsonPropertyName("updatedAt")] string UpdatedAt);

public sealed record InsurancePolicyInputDto(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("insurer")] string? Insurer,
    [property: JsonPropertyName("kind")] string? Kind,
    [property: JsonPropertyName("sumAssured")] string? SumAssured,
    [property: JsonPropertyName("premium")] string? Premium,
    [property: JsonPropertyName("frequency")] string? Frequency,
    [property: JsonPropertyName("renewalDate")] string? RenewalDate);

public sealed record InsurancePolicyPatchDto(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("insurer")] string? Insurer,
    [property: JsonPropertyName("kind")] string? Kind,
    [property: JsonPropertyName("sumAssured")] string? SumAssured,
    [property: JsonPropertyName("premium")] string? Premium,
    [property: JsonPropertyName("frequency")] string? Frequency,
    [property: JsonPropertyName("renewalDate")] string? RenewalDate);

public sealed record LoanDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("counterpartyId")] int? CounterpartyId,
    [property: JsonPropertyName("principal")] string Principal,
    [property: JsonPropertyName("annualRatePercent")] string AnnualRatePercent,
    [property: JsonPropertyName("startDate")] string StartDate,
    [property: JsonPropertyName("emi")] string? Emi,
    [property: JsonPropertyName("tenureMonths")] int? TenureMonths,
    [property: JsonPropertyName("purpose")] string? Purpose,
    [property: JsonPropertyName("createdAt")] string CreatedAt,
    [property: JsonPropertyName("updatedAt")] string UpdatedAt);

public sealed record LoanInputDto(
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("counterpartyId")] int? CounterpartyId,
    [property: JsonPropertyName("principal")] string? Principal,
    [property: JsonPropertyName("annualRatePercent")] string? AnnualRatePercent,
    [property: JsonPropertyName("startDate")] string? StartDate,
    [property: JsonPropertyName("emi")] string? Emi,
    [property: JsonPropertyName("tenureMonths")] int? TenureMonths,
    [property: JsonPropertyName("purpose")] string? Purpose);

public sealed record LoanPatchDto(
    [property: JsonPropertyName("counterpartyId")] int? CounterpartyId,
    [property: JsonPropertyName("principal")] string? Principal,
    [property: JsonPropertyName("annualRatePercent")] string? AnnualRatePercent,
    [property: JsonPropertyName("emi")] string? Emi,
    [property: JsonPropertyName("tenureMonths")] int? TenureMonths,
    [property: JsonPropertyName("purpose")] string? Purpose);

public sealed record ValuationSnapshotDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("instrumentId")] int? InstrumentId,
    [property: JsonPropertyName("instrumentName")] string? InstrumentName,
    [property: JsonPropertyName("instrumentKind")] string? InstrumentKind,
    [property: JsonPropertyName("isin")] string? Isin,
    [property: JsonPropertyName("symbol")] string? Symbol,
    [property: JsonPropertyName("asOf")] string AsOf,
    [property: JsonPropertyName("units")] string? Units,
    [property: JsonPropertyName("price")] string? Price,
    [property: JsonPropertyName("value")] string Value,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("valueInr")] string ValueInr,
    [property: JsonPropertyName("fxRate")] string? FxRate,
    [property: JsonPropertyName("fxSource")] string? FxSource,
    [property: JsonPropertyName("costInr")] string? CostInr,
    [property: JsonPropertyName("unrealisedGainInr")] string? UnrealisedGainInr,
    [property: JsonPropertyName("origin")] string Origin,
    [property: JsonPropertyName("documentId")] int? DocumentId,
    [property: JsonPropertyName("ageDays")] int AgeDays);

public sealed record ManualValuationInputDto(
    [property: JsonPropertyName("accountId")] int AccountId,
    [property: JsonPropertyName("asOf")] string? AsOf,
    [property: JsonPropertyName("valueInr")] string? ValueInr,
    [property: JsonPropertyName("costInr")] string? CostInr,
    [property: JsonPropertyName("instrumentName")] string? InstrumentName,
    [property: JsonPropertyName("symbol")] string? Symbol,
    [property: JsonPropertyName("isin")] string? Isin,
    [property: JsonPropertyName("instrumentKind")] string? InstrumentKind);

public static partial class PortfolioManualEndpoints
{
    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);

    public static IEndpointRouteBuilder MapPortfolioManualEndpoints(this IEndpointRouteBuilder endpoints)
    {
        MapFixedDepositEndpoints(endpoints);
        MapInsuranceEndpoints(endpoints);
        MapLoanEndpoints(endpoints);
        MapValuationEndpoints(endpoints);
        return endpoints;
    }

    private static void MapFixedDepositEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/fixed-deposits", async (TrueTallyDbContext db, CancellationToken cancellationToken) =>
        {
            var rows = await db.FixedDeposits
                .AsNoTracking()
                .OrderBy(static f => f.MaturityDate)
                .ThenBy(static f => f.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(rows.Select(ToDto).ToList());
        });

        endpoints.MapPost("/api/fixed-deposits", async (
            FixedDepositInputDto input,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var account = await db.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == input.AccountId, cancellationToken)
                .ConfigureAwait(false);
            if (account is null || account.ArchivedAt is not null || account.Kind == AccountKinds.Clearing)
            {
                return ApiMessages.ValidationProblem("Select an active personal account for this deposit.");
            }

            if (string.IsNullOrWhiteSpace(input.Kind) || !FixedDepositKinds.All.Contains(input.Kind))
            {
                return ApiMessages.ValidationProblem("Deposit type must be FD or RD.");
            }

            if (!Money.TryParse(input.PrincipalOrInstalment, out var principal) || !principal.IsPositive)
            {
                return ApiMessages.ValidationProblem("Principal or monthly instalment must be greater than 0.00.");
            }

            if (!TryParseAnnualRate(input.AnnualRatePercent, out var annualRate))
            {
                return ApiMessages.ValidationProblem("Annual interest rate must be between 0 and 100 with up to 4 decimals.");
            }

            if (string.IsNullOrWhiteSpace(input.Compounding) || !CompoundingFrequencies.All.Contains(input.Compounding))
            {
                return ApiMessages.ValidationProblem("Select a valid compounding schedule.");
            }

            if (!TryParseDate(input.StartDate, out var startDate) || !TryParseDate(input.MaturityDate, out var maturityDate))
            {
                return ApiMessages.ValidationProblem("Start date and maturity date must use YYYY-MM-DD format.");
            }

            if (maturityDate < startDate)
            {
                return ApiMessages.ValidationProblem("Maturity date cannot be earlier than the start date.");
            }

            decimal? maturityAmount = null;
            if (!string.IsNullOrWhiteSpace(input.MaturityAmount))
            {
                if (!Money.TryParse(input.MaturityAmount, out var parsedMat) || !parsedMat.IsPositive)
                {
                    return ApiMessages.ValidationProblem("Expected maturity amount must be greater than 0.00.");
                }

                maturityAmount = parsedMat.Amount;
            }

            var now = timeProvider.GetUtcNow();
            var entity = new FixedDepositEntity
            {
                AccountId = input.AccountId,
                Kind = input.Kind,
                PrincipalOrInstalment = principal.Amount,
                AnnualRatePercent = annualRate,
                Compounding = input.Compounding,
                StartDate = startDate,
                MaturityDate = maturityDate,
                MaturityAmount = maturityAmount,
                CreatedAt = now,
                UpdatedAt = now,
            };

            db.FixedDeposits.Add(entity);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "fixed_deposit.create",
                SubjectTable = "fixed_deposits",
                SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
                AfterJson = JsonSerializer.Serialize(new { entity.Id, entity.AccountId, entity.Kind }),
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.Information("Event {EventCode} fixedDeposit {Id} action create", LogEvents.FixedDepositChanged, entity.Id);
            return Results.Created($"/api/fixed-deposits/{entity.Id}", ToDto(entity));
        });

        endpoints.MapPatch("/api/fixed-deposits/{fixedDepositId:int}", async (
            int fixedDepositId,
            HttpContext context,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var doc = await TryParseObjectBodyAsync(context, cancellationToken).ConfigureAwait(false);
            if (doc is null)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                var entity = await db.FixedDeposits.FirstOrDefaultAsync(f => f.Id == fixedDepositId, cancellationToken).ConfigureAwait(false);
                if (entity is null)
                {
                    return ApiMessages.NotFoundProblem("Fixed deposit not found.");
                }

                var root = doc.RootElement;
                if (root.TryGetProperty("principalOrInstalment", out var pEl))
                {
                    if (pEl.ValueKind != JsonValueKind.String || !Money.TryParse(pEl.GetString(), out var p) || !p.IsPositive)
                    {
                        return ApiMessages.ValidationProblem("Principal or monthly instalment must be greater than 0.00.");
                    }

                    entity.PrincipalOrInstalment = p.Amount;
                }

                if (root.TryGetProperty("annualRatePercent", out var rEl))
                {
                    if (rEl.ValueKind != JsonValueKind.String || !TryParseAnnualRate(rEl.GetString(), out var r))
                    {
                        return ApiMessages.ValidationProblem("Annual interest rate must be between 0 and 100 with up to 4 decimals.");
                    }

                    entity.AnnualRatePercent = r;
                }

                if (root.TryGetProperty("compounding", out var cEl))
                {
                    var comp = cEl.ValueKind == JsonValueKind.String ? cEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(comp) || !CompoundingFrequencies.All.Contains(comp))
                    {
                        return ApiMessages.ValidationProblem("Select a valid compounding schedule.");
                    }

                    entity.Compounding = comp;
                }

                if (root.TryGetProperty("maturityDate", out var mEl))
                {
                    if (mEl.ValueKind != JsonValueKind.String || !TryParseDate(mEl.GetString(), out var md))
                    {
                        return ApiMessages.ValidationProblem("Maturity date must use YYYY-MM-DD format.");
                    }

                    if (md < entity.StartDate)
                    {
                        return ApiMessages.ValidationProblem("Maturity date cannot be earlier than the start date.");
                    }

                    entity.MaturityDate = md;
                }

                if (root.TryGetProperty("maturityAmount", out var maEl))
                {
                    if (maEl.ValueKind == JsonValueKind.Null)
                    {
                        entity.MaturityAmount = null;
                    }
                    else if (maEl.ValueKind == JsonValueKind.String && Money.TryParse(maEl.GetString(), out var ma) && ma.IsPositive)
                    {
                        entity.MaturityAmount = ma.Amount;
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Expected maturity amount must be greater than 0.00 (or null).");
                    }
                }

                var now = timeProvider.GetUtcNow();
                entity.UpdatedAt = now;
                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = "fixed_deposit.update",
                    SubjectTable = "fixed_deposits",
                    SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
                    AfterJson = JsonSerializer.Serialize(new { entity.Id, entity.MaturityDate }),
                    CreatedAt = now,
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                logger.Information("Event {EventCode} fixedDeposit {Id} action update", LogEvents.FixedDepositChanged, entity.Id);
                return Results.Ok(ToDto(entity));
            }
        });

        endpoints.MapDelete("/api/fixed-deposits/{fixedDepositId:int}", async (
            int fixedDepositId,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var entity = await db.FixedDeposits.FirstOrDefaultAsync(f => f.Id == fixedDepositId, cancellationToken).ConfigureAwait(false);
            if (entity is null)
            {
                return ApiMessages.NotFoundProblem("Fixed deposit not found.");
            }

            var now = timeProvider.GetUtcNow();
            db.FixedDeposits.Remove(entity);
            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "fixed_deposit.delete",
                SubjectTable = "fixed_deposits",
                SubjectId = fixedDepositId.ToString(CultureInfo.InvariantCulture),
                BeforeJson = JsonSerializer.Serialize(new { entity.Id, entity.AccountId }),
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.Information("Event {EventCode} fixedDeposit {Id} action delete", LogEvents.FixedDepositChanged, fixedDepositId);
            return Results.NoContent();
        });
    }

    private static void MapInsuranceEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/insurance-policies", async (TrueTallyDbContext db, CancellationToken cancellationToken) =>
        {
            var rows = await db.InsurancePolicies
                .AsNoTracking()
                .OrderBy(static p => p.RenewalDate)
                .ThenBy(static p => p.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(rows.Select(ToDto).ToList());
        });

        endpoints.MapPost("/api/insurance-policies", async (
            InsurancePolicyInputDto input,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var name = input.Name?.Trim();
            var insurer = input.Insurer?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 120)
            {
                return ApiMessages.ValidationProblem("Policy name must be between 1 and 120 characters.");
            }

            if (string.IsNullOrEmpty(insurer) || insurer.Length > 100)
            {
                return ApiMessages.ValidationProblem("Insurer name must be between 1 and 100 characters.");
            }

            if (string.IsNullOrWhiteSpace(input.Kind) || !InsurancePolicyKinds.All.Contains(input.Kind))
            {
                return ApiMessages.ValidationProblem("Policy type must be term, health, vehicle, or other.");
            }

            if (!Money.TryParse(input.SumAssured, out var sumAssured) || sumAssured.IsNegative)
            {
                return ApiMessages.ValidationProblem("Sum assured must be a non-negative rupee amount.");
            }

            if (!Money.TryParse(input.Premium, out var premium) || premium.IsNegative)
            {
                return ApiMessages.ValidationProblem("Premium amount must be a non-negative rupee amount.");
            }

            if (string.IsNullOrWhiteSpace(input.Frequency) || !PremiumFrequencies.All.Contains(input.Frequency))
            {
                return ApiMessages.ValidationProblem("Select a valid premium payment frequency.");
            }

            DateOnly? renewalDate = null;
            if (!string.IsNullOrWhiteSpace(input.RenewalDate))
            {
                if (!TryParseDate(input.RenewalDate, out var parsedRenewal))
                {
                    return ApiMessages.ValidationProblem("Renewal date must use YYYY-MM-DD format.");
                }

                renewalDate = parsedRenewal;
            }

            var now = timeProvider.GetUtcNow();
            var entity = new InsurancePolicyEntity
            {
                Name = name,
                Insurer = insurer,
                Kind = input.Kind,
                SumAssured = sumAssured.Amount,
                Premium = premium.Amount,
                Frequency = input.Frequency,
                RenewalDate = renewalDate,
                CreatedAt = now,
                UpdatedAt = now,
            };

            db.InsurancePolicies.Add(entity);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "insurance_policy.create",
                SubjectTable = "insurance_policies",
                SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
                AfterJson = JsonSerializer.Serialize(new { entity.Id, entity.Kind }),
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.Information("Event {EventCode} policy {Id} action create", LogEvents.InsurancePolicyChanged, entity.Id);
            return Results.Created($"/api/insurance-policies/{entity.Id}", ToDto(entity));
        });

        endpoints.MapPatch("/api/insurance-policies/{policyId:int}", async (
            int policyId,
            HttpContext context,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var doc = await TryParseObjectBodyAsync(context, cancellationToken).ConfigureAwait(false);
            if (doc is null)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                var entity = await db.InsurancePolicies.FirstOrDefaultAsync(p => p.Id == policyId, cancellationToken).ConfigureAwait(false);
                if (entity is null)
                {
                    return ApiMessages.NotFoundProblem("Insurance policy not found.");
                }

                var root = doc.RootElement;
                if (root.TryGetProperty("name", out var nEl))
                {
                    var name = nEl.ValueKind == JsonValueKind.String ? nEl.GetString()?.Trim() : null;
                    if (string.IsNullOrEmpty(name) || name.Length > 120)
                    {
                        return ApiMessages.ValidationProblem("Policy name must be between 1 and 120 characters.");
                    }

                    entity.Name = name;
                }

                if (root.TryGetProperty("insurer", out var iEl))
                {
                    var insurer = iEl.ValueKind == JsonValueKind.String ? iEl.GetString()?.Trim() : null;
                    if (string.IsNullOrEmpty(insurer) || insurer.Length > 100)
                    {
                        return ApiMessages.ValidationProblem("Insurer name must be between 1 and 100 characters.");
                    }

                    entity.Insurer = insurer;
                }

                if (root.TryGetProperty("kind", out var kEl))
                {
                    var kind = kEl.ValueKind == JsonValueKind.String ? kEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(kind) || !InsurancePolicyKinds.All.Contains(kind))
                    {
                        return ApiMessages.ValidationProblem("Policy type must be term, health, vehicle, or other.");
                    }

                    entity.Kind = kind;
                }

                if (root.TryGetProperty("sumAssured", out var sEl))
                {
                    if (sEl.ValueKind != JsonValueKind.String || !Money.TryParse(sEl.GetString(), out var sa) || sa.IsNegative)
                    {
                        return ApiMessages.ValidationProblem("Sum assured must be a non-negative rupee amount.");
                    }

                    entity.SumAssured = sa.Amount;
                }

                if (root.TryGetProperty("premium", out var pEl))
                {
                    if (pEl.ValueKind != JsonValueKind.String || !Money.TryParse(pEl.GetString(), out var pr) || pr.IsNegative)
                    {
                        return ApiMessages.ValidationProblem("Premium amount must be a non-negative rupee amount.");
                    }

                    entity.Premium = pr.Amount;
                }

                if (root.TryGetProperty("frequency", out var fEl))
                {
                    var freq = fEl.ValueKind == JsonValueKind.String ? fEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(freq) || !PremiumFrequencies.All.Contains(freq))
                    {
                        return ApiMessages.ValidationProblem("Select a valid premium payment frequency.");
                    }

                    entity.Frequency = freq;
                }

                if (root.TryGetProperty("renewalDate", out var rEl))
                {
                    if (rEl.ValueKind == JsonValueKind.Null)
                    {
                        entity.RenewalDate = null;
                    }
                    else if (rEl.ValueKind == JsonValueKind.String && TryParseDate(rEl.GetString(), out var rd))
                    {
                        entity.RenewalDate = rd;
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Renewal date must use YYYY-MM-DD format (or null).");
                    }
                }

                var now = timeProvider.GetUtcNow();
                entity.UpdatedAt = now;
                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = "insurance_policy.update",
                    SubjectTable = "insurance_policies",
                    SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
                    AfterJson = JsonSerializer.Serialize(new { entity.Id, entity.Kind }),
                    CreatedAt = now,
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                logger.Information("Event {EventCode} policy {Id} action update", LogEvents.InsurancePolicyChanged, entity.Id);
                return Results.Ok(ToDto(entity));
            }
        });

        endpoints.MapDelete("/api/insurance-policies/{policyId:int}", async (
            int policyId,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var entity = await db.InsurancePolicies.FirstOrDefaultAsync(p => p.Id == policyId, cancellationToken).ConfigureAwait(false);
            if (entity is null)
            {
                return ApiMessages.NotFoundProblem("Insurance policy not found.");
            }

            var now = timeProvider.GetUtcNow();
            db.InsurancePolicies.Remove(entity);
            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "insurance_policy.delete",
                SubjectTable = "insurance_policies",
                SubjectId = policyId.ToString(CultureInfo.InvariantCulture),
                BeforeJson = JsonSerializer.Serialize(new { entity.Id, entity.Kind }),
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.Information("Event {EventCode} policy {Id} action delete", LogEvents.InsurancePolicyChanged, policyId);
            return Results.NoContent();
        });
    }

    private static void MapLoanEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/loans", async (TrueTallyDbContext db, CancellationToken cancellationToken) =>
        {
            var rows = await db.Loans
                .AsNoTracking()
                .OrderByDescending(static l => l.StartDate)
                .ThenByDescending(static l => l.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(rows.Select(ToDto).ToList());
        });

        endpoints.MapPost("/api/loans", async (
            LoanInputDto input,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var account = await db.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == input.AccountId, cancellationToken)
                .ConfigureAwait(false);
            if (account is null
                || account.ArchivedAt is not null
                || account.Kind is not (AccountKinds.Loan or AccountKinds.MoneyLent))
            {
                return ApiMessages.ValidationProblem("Select an active Loan or Money lent account.");
            }

            if (input.CounterpartyId is int cpId)
            {
                var cpExists = await db.Counterparties
                    .AsNoTracking()
                    .AnyAsync(c => c.Id == cpId && c.ArchivedAt == null, cancellationToken)
                    .ConfigureAwait(false);
                if (!cpExists)
                {
                    return ApiMessages.ValidationProblem("The selected counterparty was not found or is archived.");
                }
            }

            if (!Money.TryParse(input.Principal, out var principal) || !principal.IsPositive)
            {
                return ApiMessages.ValidationProblem("Loan principal must be greater than 0.00.");
            }

            if (!TryParseAnnualRate(input.AnnualRatePercent, out var rate))
            {
                return ApiMessages.ValidationProblem("Annual interest rate must be between 0 and 100 with up to 4 decimals.");
            }

            if (!TryParseDate(input.StartDate, out var startDate))
            {
                return ApiMessages.ValidationProblem("Start date must use YYYY-MM-DD format.");
            }

            decimal? emi = null;
            if (!string.IsNullOrWhiteSpace(input.Emi))
            {
                if (!Money.TryParse(input.Emi, out var parsedEmi) || !parsedEmi.IsPositive)
                {
                    return ApiMessages.ValidationProblem("EMI amount must be greater than 0.00.");
                }

                emi = parsedEmi.Amount;
            }

            if (input.TenureMonths is int t && (t < 1 || t > 600))
            {
                return ApiMessages.ValidationProblem("Loan tenure must be between 1 and 600 months.");
            }

            var purpose = string.IsNullOrWhiteSpace(input.Purpose) ? null : input.Purpose.Trim();
            if (purpose is not null && purpose.Length > 200)
            {
                return ApiMessages.ValidationProblem("Purpose cannot exceed 200 characters.");
            }

            var now = timeProvider.GetUtcNow();
            var entity = new LoanEntity
            {
                AccountId = input.AccountId,
                CounterpartyId = input.CounterpartyId,
                Principal = principal.Amount,
                AnnualRatePercent = rate,
                StartDate = startDate,
                Emi = emi,
                TenureMonths = input.TenureMonths,
                Purpose = purpose,
                CreatedAt = now,
                UpdatedAt = now,
            };

            db.Loans.Add(entity);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "loan.create",
                SubjectTable = "loans",
                SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
                AfterJson = JsonSerializer.Serialize(new { entity.Id, entity.AccountId }),
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.Information("Event {EventCode} loan {Id} action create", LogEvents.LoanChanged, entity.Id);
            return Results.Created($"/api/loans/{entity.Id}", ToDto(entity));
        });

        endpoints.MapPatch("/api/loans/{loanId:int}", async (
            int loanId,
            HttpContext context,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var doc = await TryParseObjectBodyAsync(context, cancellationToken).ConfigureAwait(false);
            if (doc is null)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            using (doc)
            {
                var entity = await db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, cancellationToken).ConfigureAwait(false);
                if (entity is null)
                {
                    return ApiMessages.NotFoundProblem("Loan record not found.");
                }

                var root = doc.RootElement;
                if (root.TryGetProperty("counterpartyId", out var cpEl))
                {
                    if (cpEl.ValueKind == JsonValueKind.Null)
                    {
                        entity.CounterpartyId = null;
                    }
                    else if (cpEl.ValueKind == JsonValueKind.Number && cpEl.TryGetInt32(out var cpId))
                    {
                        var cpExists = await db.Counterparties
                            .AsNoTracking()
                            .AnyAsync(c => c.Id == cpId && c.ArchivedAt == null, cancellationToken)
                            .ConfigureAwait(false);
                        if (!cpExists)
                        {
                            return ApiMessages.ValidationProblem("The selected counterparty was not found or is archived.");
                        }

                        entity.CounterpartyId = cpId;
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Counterparty ID must be an integer or null.");
                    }
                }

                if (root.TryGetProperty("principal", out var pEl))
                {
                    if (pEl.ValueKind != JsonValueKind.String || !Money.TryParse(pEl.GetString(), out var p) || !p.IsPositive)
                    {
                        return ApiMessages.ValidationProblem("Loan principal must be greater than 0.00.");
                    }

                    entity.Principal = p.Amount;
                }

                if (root.TryGetProperty("annualRatePercent", out var rEl))
                {
                    if (rEl.ValueKind != JsonValueKind.String || !TryParseAnnualRate(rEl.GetString(), out var r))
                    {
                        return ApiMessages.ValidationProblem("Annual interest rate must be between 0 and 100 with up to 4 decimals.");
                    }

                    entity.AnnualRatePercent = r;
                }

                if (root.TryGetProperty("emi", out var eEl))
                {
                    if (eEl.ValueKind == JsonValueKind.Null)
                    {
                        entity.Emi = null;
                    }
                    else if (eEl.ValueKind == JsonValueKind.String && Money.TryParse(eEl.GetString(), out var emi) && emi.IsPositive)
                    {
                        entity.Emi = emi.Amount;
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("EMI amount must be greater than 0.00 (or null).");
                    }
                }

                if (root.TryGetProperty("tenureMonths", out var tEl))
                {
                    if (tEl.ValueKind == JsonValueKind.Null)
                    {
                        entity.TenureMonths = null;
                    }
                    else if (tEl.ValueKind == JsonValueKind.Number && tEl.TryGetInt32(out var tenure) && tenure is >= 1 and <= 600)
                    {
                        entity.TenureMonths = tenure;
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Loan tenure must be between 1 and 600 months (or null).");
                    }
                }

                if (root.TryGetProperty("purpose", out var purpEl))
                {
                    if (purpEl.ValueKind == JsonValueKind.Null)
                    {
                        entity.Purpose = null;
                    }
                    else if (purpEl.ValueKind == JsonValueKind.String)
                    {
                        var purpose = purpEl.GetString()?.Trim();
                        if (!string.IsNullOrEmpty(purpose) && purpose.Length > 200)
                        {
                            return ApiMessages.ValidationProblem("Purpose cannot exceed 200 characters.");
                        }

                        entity.Purpose = string.IsNullOrEmpty(purpose) ? null : purpose;
                    }
                    else
                    {
                        return ApiMessages.ValidationProblem("Purpose must be text or null.");
                    }
                }

                var now = timeProvider.GetUtcNow();
                entity.UpdatedAt = now;
                db.AuditLog.Add(new AuditLogEntity
                {
                    At = now,
                    Actor = AuditActors.Owner,
                    Action = "loan.update",
                    SubjectTable = "loans",
                    SubjectId = entity.Id.ToString(CultureInfo.InvariantCulture),
                    AfterJson = JsonSerializer.Serialize(new { entity.Id, entity.AccountId }),
                    CreatedAt = now,
                });
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                logger.Information("Event {EventCode} loan {Id} action update", LogEvents.LoanChanged, entity.Id);
                return Results.Ok(ToDto(entity));
            }
        });

        endpoints.MapDelete("/api/loans/{loanId:int}", async (
            int loanId,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var entity = await db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, cancellationToken).ConfigureAwait(false);
            if (entity is null)
            {
                return ApiMessages.NotFoundProblem("Loan record not found.");
            }

            var now = timeProvider.GetUtcNow();
            db.Loans.Remove(entity);
            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "loan.delete",
                SubjectTable = "loans",
                SubjectId = loanId.ToString(CultureInfo.InvariantCulture),
                BeforeJson = JsonSerializer.Serialize(new { entity.Id, entity.AccountId }),
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.Information("Event {EventCode} loan {Id} action delete", LogEvents.LoanChanged, loanId);
            return Results.NoContent();
        });
    }

    private static void MapValuationEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/valuations", async (
            int? accountId,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var query = db.ValuationSnapshots.AsNoTracking();
            if (accountId is int acctId)
            {
                query = query.Where(v => v.AccountId == acctId);
            }

            var rows = await query
                .OrderByDescending(static v => v.AsOf)
                .ThenByDescending(static v => v.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var instrumentIds = rows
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

            var todayIst = DateOnly.FromDateTime(timeProvider.GetUtcNow().ToOffset(IndiaOffset).DateTime);
            return Results.Ok(rows.Select(v => ToDto(v, v.InstrumentId is int iid ? instrumentsById.GetValueOrDefault(iid) : null, todayIst)).ToList());
        });

        endpoints.MapPost("/api/valuations", async (
            ManualValuationInputDto input,
            TrueTallyDbContext db,
            TimeProvider timeProvider,
            Serilog.ILogger logger,
            CancellationToken cancellationToken) =>
        {
            var account = await db.Accounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == input.AccountId, cancellationToken)
                .ConfigureAwait(false);
            if (account is null || account.ArchivedAt is not null || account.Kind == AccountKinds.Clearing)
            {
                return ApiMessages.ValidationProblem("Select an active personal account for this valuation.");
            }

            if (!TryParseDate(input.AsOf, out var asOf))
            {
                return ApiMessages.ValidationProblem("Valuation date (asOf) must use YYYY-MM-DD format.");
            }

            if (!Money.TryParse(input.ValueInr, out var valueInr))
            {
                return ApiMessages.ValidationProblem("Valuation INR amount must use two decimal places (for example 125000.00).");
            }

            decimal? costInr = null;
            if (!string.IsNullOrWhiteSpace(input.CostInr))
            {
                if (!Money.TryParse(input.CostInr, out var parsedCost))
                {
                    return ApiMessages.ValidationProblem("Cost basis must use two decimal places.");
                }

                costInr = parsedCost.Amount;
            }

            var instrumentName = string.IsNullOrWhiteSpace(input.InstrumentName) ? null : input.InstrumentName.Trim();
            var symbol = string.IsNullOrWhiteSpace(input.Symbol) ? null : input.Symbol.Trim().ToUpperInvariant();
            var isin = string.IsNullOrWhiteSpace(input.Isin) ? null : input.Isin.Trim().ToUpperInvariant();
            if (isin is not null && !IsinRegex().IsMatch(isin))
            {
                return ApiMessages.ValidationProblem("ISIN must be exactly 12 alphanumeric characters.");
            }

            var now = timeProvider.GetUtcNow();
            InstrumentEntity? instrument = null;
            if (instrumentName is not null || isin is not null || symbol is not null)
            {
                var instKind = string.IsNullOrWhiteSpace(input.InstrumentKind)
                    ? InstrumentKinds.Other
                    : input.InstrumentKind;
                if (!InstrumentKinds.All.Contains(instKind))
                {
                    return ApiMessages.ValidationProblem("Select a valid instrument kind.");
                }

                if (instrumentName is null)
                {
                    instrumentName = symbol ?? isin!;
                }

                if (instrumentName.Length > 150)
                {
                    return ApiMessages.ValidationProblem("Instrument name cannot exceed 150 characters.");
                }

                if (isin is not null)
                {
                    instrument = await db.Instruments.FirstOrDefaultAsync(i => i.Isin == isin, cancellationToken).ConfigureAwait(false);
                }

                instrument ??= await db.Instruments
                    .FirstOrDefaultAsync(i => i.Name == instrumentName && i.Kind == instKind && i.Currency == "INR", cancellationToken)
                    .ConfigureAwait(false);

                if (instrument is null)
                {
                    instrument = new InstrumentEntity
                    {
                        Kind = instKind,
                        Symbol = symbol is not null && symbol.Length > 20 ? symbol[..20] : symbol,
                        Isin = isin,
                        Name = instrumentName,
                        Currency = "INR",
                        CreatedAt = now,
                        UpdatedAt = now,
                    };
                    db.Instruments.Add(instrument);
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            var existing = await db.ValuationSnapshots
                .FirstOrDefaultAsync(
                    v => v.AccountId == input.AccountId
                        && v.InstrumentId == (instrument == null ? null : (int?)instrument.Id)
                        && v.AsOf == asOf
                        && v.Origin == ValuationOrigins.Manual,
                    cancellationToken)
                .ConfigureAwait(false);

            ValuationSnapshotEntity snapshot;
            if (existing is not null)
            {
                existing.Value = valueInr.Amount;
                existing.Currency = "INR";
                existing.ValueInr = valueInr.Amount;
                existing.CostInr = costInr;
                existing.UpdatedAt = now;
                snapshot = existing;
            }
            else
            {
                snapshot = new ValuationSnapshotEntity
                {
                    AccountId = input.AccountId,
                    InstrumentId = instrument?.Id,
                    AsOf = asOf,
                    Value = valueInr.Amount,
                    Currency = "INR",
                    ValueInr = valueInr.Amount,
                    CostInr = costInr,
                    Origin = ValuationOrigins.Manual,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.ValuationSnapshots.Add(snapshot);
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            db.AuditLog.Add(new AuditLogEntity
            {
                At = now,
                Actor = AuditActors.Owner,
                Action = "valuation.manual_upsert",
                SubjectTable = "valuation_snapshots",
                SubjectId = snapshot.Id.ToString(CultureInfo.InvariantCulture),
                AfterJson = JsonSerializer.Serialize(new { snapshot.Id, snapshot.AccountId, AsOf = snapshot.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }),
                CreatedAt = now,
            });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.Information("Event {EventCode} valuation {Id} account {AccountId}", LogEvents.ValuationRecorded, snapshot.Id, snapshot.AccountId);

            var todayIst = DateOnly.FromDateTime(now.ToOffset(IndiaOffset).DateTime);
            return Results.Created($"/api/valuations/{snapshot.Id}", ToDto(snapshot, instrument, todayIst));
        });
    }

    private static async Task<JsonDocument?> TryParseObjectBodyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        try
        {
            var doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return null;
            }

            return doc;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryParseDate(string? raw, out DateOnly date) =>
        DateOnly.TryParseExact(raw?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static bool TryParseAnnualRate(string? raw, out decimal rate)
    {
        rate = 0m;
        if (string.IsNullOrWhiteSpace(raw) || !RateRegex().IsMatch(raw.Trim()))
        {
            return false;
        }

        if (!decimal.TryParse(raw.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out rate))
        {
            return false;
        }

        return rate >= 0m && rate <= 100m;
    }

    private static FixedDepositDto ToDto(FixedDepositEntity f) =>
        new(
            Id: f.Id,
            AccountId: f.AccountId,
            Kind: f.Kind,
            PrincipalOrInstalment: Money.FromDecimal(f.PrincipalOrInstalment).ToApiString(),
            AnnualRatePercent: f.AnnualRatePercent.ToString("0.####", CultureInfo.InvariantCulture),
            Compounding: f.Compounding,
            StartDate: f.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            MaturityDate: f.MaturityDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            MaturityAmount: f.MaturityAmount is decimal ma ? Money.FromDecimal(ma).ToApiString() : null,
            CreatedAt: f.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            UpdatedAt: f.UpdatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

    private static InsurancePolicyDto ToDto(InsurancePolicyEntity p) =>
        new(
            Id: p.Id,
            Name: p.Name,
            Insurer: p.Insurer,
            Kind: p.Kind,
            SumAssured: Money.FromDecimal(p.SumAssured).ToApiString(),
            Premium: Money.FromDecimal(p.Premium).ToApiString(),
            Frequency: p.Frequency,
            RenewalDate: p.RenewalDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            CreatedAt: p.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            UpdatedAt: p.UpdatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

    private static LoanDto ToDto(LoanEntity l) =>
        new(
            Id: l.Id,
            AccountId: l.AccountId,
            CounterpartyId: l.CounterpartyId,
            Principal: Money.FromDecimal(l.Principal).ToApiString(),
            AnnualRatePercent: l.AnnualRatePercent.ToString("0.####", CultureInfo.InvariantCulture),
            StartDate: l.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Emi: l.Emi is decimal e ? Money.FromDecimal(e).ToApiString() : null,
            TenureMonths: l.TenureMonths,
            Purpose: l.Purpose,
            CreatedAt: l.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            UpdatedAt: l.UpdatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

    private static ValuationSnapshotDto ToDto(ValuationSnapshotEntity v, InstrumentEntity? instrument, DateOnly todayIst)
    {
        var ageDays = Math.Max(0, todayIst.DayNumber - v.AsOf.DayNumber);
        string? gain = v.CostInr is decimal cost ? Money.FromDecimal(v.ValueInr - cost).ToApiString() : null;
        return new(
            Id: v.Id,
            AccountId: v.AccountId,
            InstrumentId: v.InstrumentId,
            InstrumentName: instrument?.Name,
            InstrumentKind: instrument?.Kind,
            Isin: instrument?.Isin,
            Symbol: instrument?.Symbol,
            AsOf: v.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Units: v.Units?.ToString("0.########", CultureInfo.InvariantCulture),
            Price: v.Price?.ToString("0.######", CultureInfo.InvariantCulture),
            Value: v.Value.ToString("0.######", CultureInfo.InvariantCulture),
            Currency: v.Currency,
            ValueInr: Money.FromDecimal(v.ValueInr).ToApiString(),
            FxRate: v.FxRate?.ToString("0.######", CultureInfo.InvariantCulture),
            FxSource: v.FxSource,
            CostInr: v.CostInr is decimal c ? Money.FromDecimal(c).ToApiString() : null,
            UnrealisedGainInr: gain,
            Origin: v.Origin,
            DocumentId: v.DocumentId,
            AgeDays: ageDays);
    }

    [GeneratedRegex(@"^\d{1,4}(?:\.\d{1,4})?$", RegexOptions.CultureInvariant)]
    private static partial Regex RateRegex();

    [GeneratedRegex(@"^[A-Z0-9]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex IsinRegex();
}
