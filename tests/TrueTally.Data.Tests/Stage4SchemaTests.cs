using Microsoft.EntityFrameworkCore;
using Shouldly;
using TrueTally.Core;
using TrueTally.Data.Entities;

namespace TrueTally.Data.Tests;

public sealed class Stage4SchemaTests(LocalDbDatabaseFixture fixture)
    : LocalDbTestBase(fixture)
{
    private static readonly DateOnly SampleDate = new(2026, 12, 1);
    private static readonly DateTimeOffset SampleNow = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Stage4_constraints_precision_and_filtered_unique_indexes_hold()
    {
        await using var db = CreateDbContext();

        var account = new AccountEntity
        {
            Kind = AccountKinds.Investment,
            Name = "Stage4 Broker",
            Institution = Institutions.Indmoney,
            Currency = "USD",
            OpeningDate = SampleDate,
            OpeningBalance = 0m,
            IsSpendingAccount = false,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        };
        db.Accounts.Add(account);

        var instrument = new InstrumentEntity
        {
            Kind = InstrumentKinds.StockUs,
            Symbol = "MSFT",
            Isin = "US5949181045",
            Name = "Microsoft Corp",
            Currency = "USD",
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        };
        db.Instruments.Add(instrument);
        await db.SaveChangesAsync();

        var call = new LlmCallEntity
        {
            Purpose = LlmCallPurposes.ExtractCard,
            ModelRequested = "gpt-6-luna",
            ModelReturned = "gpt-6-luna",
            PromptVersion = "v1",
            SchemaVersion = "1",
            InputTokens = 1200,
            OutputTokens = 300,
            CostUsd = 0.001234m,
            LatencyMs = 450,
            Outcome = LlmCallOutcomes.Ok,
            Attempt = 1,
            At = SampleNow,
        };
        db.LlmCalls.Add(call);
        await db.SaveChangesAsync();

        db.ValuationSnapshots.Add(new ValuationSnapshotEntity
        {
            AccountId = account.Id,
            InstrumentId = instrument.Id,
            AsOf = SampleDate,
            Units = 1.23456789m,
            Price = 425.123456m,
            Value = 524.843210m,
            Currency = "USD",
            ValueInr = 44611.67m,
            FxRate = 85.000000m,
            FxSource = FxSources.Indmoney,
            CostInr = 40000.00m,
            Origin = ValuationOrigins.Statement,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        });
        await db.SaveChangesAsync();

        // Duplicate snapshot for same (account, instrument, as_of, origin) must violate filtered unique index.
        db.ValuationSnapshots.Add(new ValuationSnapshotEntity
        {
            AccountId = account.Id,
            InstrumentId = instrument.Id,
            AsOf = SampleDate,
            Value = 100m,
            Currency = "USD",
            ValueInr = 8500m,
            Origin = ValuationOrigins.Statement,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        });
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // Whole-account (null instrument_id) enforces separate filtered unique index per (account, as_of, origin).
        db.ValuationSnapshots.Add(new ValuationSnapshotEntity
        {
            AccountId = account.Id,
            InstrumentId = null,
            AsOf = SampleDate,
            Value = 10000m,
            Currency = "INR",
            ValueInr = 10000m,
            Origin = ValuationOrigins.Manual,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        });
        await db.SaveChangesAsync();

        db.ValuationSnapshots.Add(new ValuationSnapshotEntity
        {
            AccountId = account.Id,
            InstrumentId = null,
            AsOf = SampleDate,
            Value = 12000m,
            Currency = "INR",
            ValueInr = 12000m,
            Origin = ValuationOrigins.Manual,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        });
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // Invalid check constraints must fail cleanly.
        db.FixedDeposits.Add(new FixedDepositEntity
        {
            AccountId = account.Id,
            Kind = FixedDepositKinds.Fd,
            PrincipalOrInstalment = 50000m,
            AnnualRatePercent = 7.25m,
            Compounding = CompoundingFrequencies.Quarterly,
            StartDate = SampleDate,
            MaturityDate = SampleDate.AddDays(-1),
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        });
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        db.Loans.Add(new LoanEntity
        {
            AccountId = account.Id,
            Principal = -100m,
            AnnualRatePercent = 9m,
            StartDate = SampleDate,
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        });
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        db.InsurancePolicies.Add(new InsurancePolicyEntity
        {
            Name = "Term Shield",
            Insurer = "HDFC Life",
            Kind = InsurancePolicyKinds.Term,
            SumAssured = 10000000m,
            Premium = 24000m,
            Frequency = PremiumFrequencies.Yearly,
            RenewalDate = SampleDate.AddYears(1),
            CreatedAt = SampleNow,
            UpdatedAt = SampleNow,
        });
        await db.SaveChangesAsync();
    }
}
