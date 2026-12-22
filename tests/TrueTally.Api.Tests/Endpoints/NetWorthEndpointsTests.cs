using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;

namespace TrueTally.Api.Tests.Endpoints;

public sealed class NetWorthEndpointsTests
{
    [Fact]
    public async Task Computes_net_worth_with_snapshot_precedence_cost_aware_gains_and_excludes_clearing_and_archived()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 20, 6, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var savings = new AccountEntity
            {
                Kind = AccountKinds.Savings,
                Name = "SBI Savings",
                Institution = Institutions.Sbi,
                MaskedIdentifier = "1111",
                Currency = "INR",
                OpeningDate = new DateOnly(2026, 4, 1),
                OpeningBalance = 0m,
                IsSpendingAccount = true,
            };
            var card = new AccountEntity
            {
                Kind = AccountKinds.CreditCard,
                Name = "Axis Card",
                Institution = Institutions.Axis,
                MaskedIdentifier = "2222",
                Currency = "INR",
                OpeningDate = new DateOnly(2026, 4, 1),
                OpeningBalance = 0m,
                IsSpendingAccount = true,
            };
            var fd = new AccountEntity
            {
                Kind = AccountKinds.Fd,
                Name = "SBI FD",
                Institution = Institutions.Sbi,
                MaskedIdentifier = "3333",
                Currency = "INR",
                OpeningDate = new DateOnly(2026, 4, 1),
                MaturityDate = new DateOnly(2027, 4, 1),
                OpeningBalance = 0m,
                IsSpendingAccount = false,
            };
            var cdsl = new AccountEntity
            {
                Kind = AccountKinds.Investment,
                Name = "CDSL Demat",
                Institution = Institutions.Cdsl,
                Currency = "INR",
                OpeningDate = new DateOnly(2026, 4, 1),
                OpeningBalance = 0m,
                IsSpendingAccount = false,
            };
            var epf = new AccountEntity
            {
                Kind = AccountKinds.Epf,
                Name = "EPFO",
                Institution = Institutions.Epfo,
                Currency = "INR",
                OpeningDate = new DateOnly(2026, 4, 1),
                OpeningBalance = 0m,
                IsSpendingAccount = false,
            };
            var usBroker = new AccountEntity
            {
                Kind = AccountKinds.UsBroker,
                Name = "INDmoney US",
                Institution = Institutions.Indmoney,
                Currency = "USD",
                OpeningDate = new DateOnly(2026, 4, 1),
                OpeningBalance = 0m,
                IsSpendingAccount = false,
            };
            var archived = new AccountEntity
            {
                Kind = AccountKinds.Savings,
                Name = "Closed Account",
                Institution = Institutions.Axis,
                MaskedIdentifier = "4444",
                Currency = "INR",
                OpeningDate = new DateOnly(2026, 1, 1),
                OpeningBalance = 0m,
                ArchivedAt = new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero),
                IsSpendingAccount = false,
            };
            var loanAcct = new AccountEntity
            {
                Kind = AccountKinds.Loan,
                Name = "Car Loan",
                Institution = Institutions.Sbi,
                MaskedIdentifier = "5555",
                Currency = "INR",
                OpeningDate = new DateOnly(2026, 4, 1),
                OpeningBalance = 0m,
                IsSpendingAccount = false,
            };
            db.Accounts.AddRange(savings, card, fd, cdsl, epf, usBroker, archived, loanAcct);
            await db.SaveChangesAsync();

            var clearing = await db.Accounts.SingleAsync(a => a.Name == SystemNames.TransfersInTransitAccount);
            var openingCategory = await db.Categories.SingleAsync(c => c.Name == SystemNames.OpeningBalanceCategory);

            await AddPostedOpeningEntryAsync(db, savings.Id, openingCategory.Id, 100000m, new DateOnly(2026, 12, 1));
            await AddPostedOpeningEntryAsync(db, card.Id, openingCategory.Id, -12000m, new DateOnly(2026, 12, 10));
            await AddPostedOpeningEntryAsync(db, fd.Id, openingCategory.Id, 50000m, new DateOnly(2026, 11, 1));
            await AddPostedOpeningEntryAsync(db, loanAcct.Id, openingCategory.Id, -80000m, new DateOnly(2026, 12, 5));
            await AddPostedOpeningEntryAsync(db, clearing.Id, openingCategory.Id, 99999m, new DateOnly(2026, 12, 1));
            await AddPostedOpeningEntryAsync(db, archived.Id, openingCategory.Id, 55555m, new DateOnly(2026, 4, 1));

            // Multi-currency ledger posting: INR Amount = 8500.00, USD OriginalAmount = 100.00
            var fxEntry = new EntryEntity
            {
                Origin = EntryOrigins.Manual,
                Kind = EntryKinds.OpeningBalance,
                EntryDate = new DateOnly(2026, 12, 2),
                Description = "US cash opening",
                Posted = false,
                CreatedAt = clock.GetUtcNow(),
                UpdatedAt = clock.GetUtcNow(),
            };
            db.Entries.Add(fxEntry);
            await db.SaveChangesAsync();
            db.Postings.AddRange(
                new PostingEntity
                {
                    EntryId = fxEntry.Id,
                    AccountId = usBroker.Id,
                    Amount = 8500m,
                    OriginalAmount = 100m,
                    OriginalCurrency = "USD",
                    FxRate = 85m,
                    FxSource = FxSources.Manual,
                },
                new PostingEntity
                {
                    EntryId = fxEntry.Id,
                    CategoryId = openingCategory.Id,
                    Amount = -8500m,
                });
            await db.SaveChangesAsync();
            fxEntry.Posted = true;
            await db.SaveChangesAsync();

            var mf = new InstrumentEntity
            {
                Kind = InstrumentKinds.Mf,
                Isin = "INF846K01DP8",
                Symbol = "120503",
                Name = "Sample Index MF",
                Currency = "INR",
            };
            var stock = new InstrumentEntity
            {
                Kind = InstrumentKinds.StockIn,
                Isin = "INE002A01018",
                Symbol = "SAMPLE",
                Name = "Sample Equity",
                Currency = "INR",
            };
            db.Instruments.AddRange(mf, stock);
            await db.SaveChangesAsync();

            // CDSL: MF has older snapshot (superseded) + newer snapshot with costInr.
            // Stock has NO costInr (must NOT inflate unrealisedGainInr!).
            db.ValuationSnapshots.AddRange(
                new ValuationSnapshotEntity
                {
                    AccountId = cdsl.Id,
                    InstrumentId = mf.Id,
                    AsOf = new DateOnly(2026, 10, 31),
                    Units = 100m,
                    Price = 100m,
                    Value = 10000m,
                    Currency = "INR",
                    ValueInr = 10000m,
                    CostInr = 9000m,
                    Origin = ValuationOrigins.Statement,
                },
                new ValuationSnapshotEntity
                {
                    AccountId = cdsl.Id,
                    InstrumentId = mf.Id,
                    AsOf = new DateOnly(2026, 11, 30),
                    Units = 120m,
                    Price = 125m,
                    Value = 15000m,
                    Currency = "INR",
                    ValueInr = 15000m,
                    CostInr = 12000m,
                    Origin = ValuationOrigins.Statement,
                },
                new ValuationSnapshotEntity
                {
                    AccountId = cdsl.Id,
                    InstrumentId = stock.Id,
                    AsOf = new DateOnly(2026, 11, 30),
                    Units = 10m,
                    Price = 2500m,
                    Value = 25000m,
                    Currency = "INR",
                    ValueInr = 25000m,
                    CostInr = null,
                    Origin = ValuationOrigins.Statement,
                },
                // Whole-account EPF: on 2026-11-30, statement (210000) beats estimate (200000) and manual (205000).
                new ValuationSnapshotEntity
                {
                    AccountId = epf.Id,
                    InstrumentId = null,
                    AsOf = new DateOnly(2026, 11, 30),
                    Value = 200000m,
                    Currency = "INR",
                    ValueInr = 200000m,
                    Origin = ValuationOrigins.Estimate,
                },
                new ValuationSnapshotEntity
                {
                    AccountId = epf.Id,
                    InstrumentId = null,
                    AsOf = new DateOnly(2026, 11, 30),
                    Value = 205000m,
                    Currency = "INR",
                    ValueInr = 205000m,
                    Origin = ValuationOrigins.Manual,
                },
                new ValuationSnapshotEntity
                {
                    AccountId = epf.Id,
                    InstrumentId = null,
                    AsOf = new DateOnly(2026, 11, 30),
                    Value = 210000m,
                    Currency = "INR",
                    ValueInr = 210000m,
                    Origin = ValuationOrigins.Statement,
                },
                // Future snapshot on 2026-12-25 (must be excluded when asOf=2026-12-20).
                new ValuationSnapshotEntity
                {
                    AccountId = epf.Id,
                    InstrumentId = null,
                    AsOf = new DateOnly(2026, 12, 25),
                    Value = 999999m,
                    Currency = "INR",
                    ValueInr = 999999m,
                    Origin = ValuationOrigins.Statement,
                });

            db.InsurancePolicies.Add(new InsurancePolicyEntity
            {
                Name = "Term Cover",
                Insurer = "LIC",
                Kind = InsurancePolicyKinds.Term,
                SumAssured = 10000000m,
                Premium = 12000m,
                Frequency = PremiumFrequencies.Yearly,
            });
            db.Loans.Add(new LoanEntity
            {
                AccountId = loanAcct.Id,
                Principal = 500000m,
                AnnualRatePercent = 9m,
                StartDate = new DateOnly(2024, 1, 1),
            });
            await db.SaveChangesAsync();
        }

        // Invalid asOf returns 400
        using (var badResp = await harness.Client.GetAsync("/api/net-worth?asOf=not-a-date"))
        {
            badResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Default asOf = 2026-12-20 (IST)
        var summary = await harness.Client.GetFromJsonAsync<NetWorthSummaryDto>("/api/net-worth");
        summary.ShouldNotBeNull();
        summary.AsOf.ShouldBe("2026-12-20");

        // Assets: savings 100000 + fd 50000 + usBroker 8500 (INR!) + cdsl 40000 (15000 + 25000) + epf 210000 = 408500.00
        summary.TotalAssetsInr.ShouldBe("408500.00");
        // Liabilities: card 12000 + loan 80000 = 92000.00
        summary.TotalLiabilitiesInr.ShouldBe("92000.00");
        summary.NetWorthInr.ShouldBe("316500.00");

        // Cost / unrealised gain ONLY from snapshots with costInr (MF: 15000 - 12000 = 3000; stock excluded from gain!)
        summary.TotalCostInr.ShouldBe("12000.00");
        summary.UnrealisedGainInr.ShouldBe("3000.00");

        summary.Accounts.Any(a => a.AccountName == "Closed Account").ShouldBeFalse();
        summary.Accounts.Any(a => a.AccountKind == AccountKinds.Clearing).ShouldBeFalse();

        var epfRow = summary.Accounts.Single(a => a.AccountName == "EPFO");
        epfRow.ValueInr.ShouldBe("210000.00");
        epfRow.Source.ShouldBe(ValuationOrigins.Statement);
        epfRow.AgeDays.ShouldBe(20);

        var cdslRow = summary.Accounts.Single(a => a.AccountName == "CDSL Demat");
        cdslRow.ValueInr.ShouldBe("40000.00");
        cdslRow.CostInr.ShouldBe("12000.00");
        cdslRow.UnrealisedGainInr.ShouldBe("3000.00");
        cdslRow.Source.ShouldBe(ValuationOrigins.Statement);

        var usRow = summary.Accounts.Single(a => a.AccountName == "INDmoney US");
        usRow.ValueInr.ShouldBe("8500.00");
        usRow.Source.ShouldBe("ledger");

        summary.Snapshots.Count.ShouldBe(3); // winning MF + winning stock + winning EPF
        summary.FixedDepositsCount.ShouldBe(1);
        summary.InsurancePoliciesCount.ShouldBe(1);
        summary.LoansCount.ShouldBe(1);

        // Historical asOf = 2026-11-15 picks older MF snapshot (10000, cost 9000, gain 1000) and excludes Dec entries
        var historical = await harness.Client.GetFromJsonAsync<NetWorthSummaryDto>("/api/net-worth?asOf=2026-11-15");
        historical.ShouldNotBeNull();
        historical.TotalAssetsInr.ShouldBe("60000.00"); // FD 50000 + old MF 10000
        historical.TotalLiabilitiesInr.ShouldBe("0.00");
        historical.NetWorthInr.ShouldBe("60000.00");
        historical.TotalCostInr.ShouldBe("9000.00");
        historical.UnrealisedGainInr.ShouldBe("1000.00");

        LogScan.AssertClean(harness.LogSink);
    }

    private static async Task AddPostedOpeningEntryAsync(
        TrueTallyDbContext db,
        int accountId,
        int openingCategoryId,
        decimal amount,
        DateOnly date)
    {
        var now = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var entry = new EntryEntity
        {
            Origin = EntryOrigins.Manual,
            Kind = EntryKinds.OpeningBalance,
            EntryDate = date,
            Description = "Opening balance",
            Posted = false,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Entries.Add(entry);
        await db.SaveChangesAsync();

        db.Postings.AddRange(
            new PostingEntity { EntryId = entry.Id, AccountId = accountId, Amount = amount },
            new PostingEntity { EntryId = entry.Id, CategoryId = openingCategoryId, Amount = -amount });
        await db.SaveChangesAsync();

        entry.Posted = true;
        await db.SaveChangesAsync();
    }
}
