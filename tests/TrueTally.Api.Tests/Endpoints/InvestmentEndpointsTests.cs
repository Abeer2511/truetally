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

public sealed class InvestmentEndpointsTests
{
    [Fact]
    public async Task Lists_holdings_with_deltas_manages_sips_and_matches_bank_lines_without_gateway_collision()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        int bankId;
        int cdslId;
        int mf1Id;
        int mf2Id;
        int stockId;

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var bank = new AccountEntity
            {
                Kind = AccountKinds.Savings,
                Name = "Primary SBI",
                Institution = Institutions.Sbi,
                MaskedIdentifier = "5951",
                Currency = "INR",
                OpeningDate = new DateOnly(2026, 4, 1),
                OpeningBalance = 0m,
                IsSpendingAccount = true,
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
            db.Accounts.AddRange(bank, cdsl);
            await db.SaveChangesAsync();
            bankId = bank.Id;
            cdslId = cdsl.Id;

            var mf1 = new InstrumentEntity
            {
                Kind = InstrumentKinds.Mf,
                Isin = "INF846K01DP8",
                Symbol = "120503",
                Name = "Axis ELSS Direct Growth",
                Currency = "INR",
            };
            var mf2 = new InstrumentEntity
            {
                Kind = InstrumentKinds.Mf,
                Isin = "INF879O01027",
                Symbol = "122639",
                Name = "Parag Parikh Flexi Cap Direct",
                Currency = "INR",
            };
            var stock = new InstrumentEntity
            {
                Kind = InstrumentKinds.StockIn,
                Isin = "INE002A01018",
                Symbol = "RELIANCE",
                Name = "Reliance Industries Ltd",
                Currency = "INR",
            };
            db.Instruments.AddRange(mf1, mf2, stock);
            await db.SaveChangesAsync();
            mf1Id = mf1.Id;
            mf2Id = mf2.Id;
            stockId = stock.Id;

            db.ValuationSnapshots.AddRange(
                new ValuationSnapshotEntity
                {
                    AccountId = cdslId,
                    InstrumentId = mf1Id,
                    AsOf = new DateOnly(2026, 10, 31),
                    Units = 100m,
                    Price = 90m,
                    Value = 9000m,
                    Currency = "INR",
                    ValueInr = 9000m,
                    CostInr = 7000m,
                    Origin = ValuationOrigins.Statement,
                },
                new ValuationSnapshotEntity
                {
                    AccountId = cdslId,
                    InstrumentId = mf1Id,
                    AsOf = new DateOnly(2026, 11, 30),
                    Units = 150m,
                    Price = 95m,
                    Value = 14250m,
                    Currency = "INR",
                    ValueInr = 14250m,
                    CostInr = 12000m,
                    Origin = ValuationOrigins.Statement,
                },
                new ValuationSnapshotEntity
                {
                    AccountId = cdslId,
                    InstrumentId = mf2Id,
                    AsOf = new DateOnly(2026, 11, 30),
                    Units = 100m,
                    Price = 80m,
                    Value = 8000m,
                    Currency = "INR",
                    ValueInr = 8000m,
                    CostInr = 6500m,
                    Origin = ValuationOrigins.Statement,
                },
                new ValuationSnapshotEntity
                {
                    AccountId = cdslId,
                    InstrumentId = stockId,
                    AsOf = new DateOnly(2026, 11, 30),
                    Units = 10m,
                    Price = 1300m,
                    Value = 13000m,
                    Currency = "INR",
                    ValueInr = 13000m,
                    CostInr = null,
                    Origin = ValuationOrigins.Statement,
                });

            var doc = new SourceDocumentEntity
            {
                Sha256 = new byte[32],
                DocType = DocTypes.SbiStatement,
                AccountId = bankId,
                OriginalFilename = "sbi-nov-2026.pdf",
                SizeBytes = 100,
                PageCount = 1,
                Status = DocumentStatuses.Committed,
                ReceivedAt = clock.GetUtcNow(),
                CommittedAt = clock.GetUtcNow(),
            };
            db.SourceDocuments.Add(doc);
            await db.SaveChangesAsync();

            // Two SIP debits sharing the exact same ICCL gateway narration, distinguished by exact amount.
            db.StatementLines.AddRange(
                new StatementLineEntity
                {
                    AccountId = bankId,
                    LineKey = "a".PadRight(64, '1'),
                    PostingDate = new DateOnly(2026, 11, 5),
                    Amount = 5000m,
                    Direction = LineDirections.Debit,
                    Currency = "INR",
                    Occurrence = 1,
                    Description = "ACH/ICCL MUTUAL FUND SIP",
                    CounterpartyName = "ICCL",
                    Channel = Channels.Ach,
                    ParserName = "test",
                    ParserVersion = "1.0",
                    FirstDocumentId = doc.Id,
                },
                new StatementLineEntity
                {
                    AccountId = bankId,
                    LineKey = "b".PadRight(64, '2'),
                    PostingDate = new DateOnly(2026, 11, 10),
                    Amount = 10000m,
                    Direction = LineDirections.Debit,
                    Currency = "INR",
                    Occurrence = 1,
                    Description = "ACH/ICCL MUTUAL FUND SIP",
                    CounterpartyName = "ICCL",
                    Channel = Channels.Ach,
                    ParserName = "test",
                    ParserVersion = "1.0",
                    FirstDocumentId = doc.Id,
                });
            await db.SaveChangesAsync();
        }

        // SIPs cannot be attached to stocks.
        using (var badSip = await harness.Client.PostAsJsonAsync("/api/sips", new
               {
                   instrumentId = stockId,
                   labelPattern = "RELIANCE",
                   amount = "5000.00",
                   frequency = "monthly",
               }))
        {
            badSip.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Create two SIPs sharing "ICCL" text, separated by exact amount.
        SipDto sip1;
        using (var resp1 = await harness.Client.PostAsJsonAsync("/api/sips", new
               {
                   instrumentId = mf1Id,
                   accountId = cdslId,
                   sourceAccountId = bankId,
                   labelPattern = "ICCL",
                   amount = "5000.00",
                   matchExactAmount = true,
                   debitDay = 5,
                   frequency = "monthly",
                   active = true,
               }))
        {
            resp1.StatusCode.ShouldBe(HttpStatusCode.Created);
            sip1 = (await resp1.Content.ReadFromJsonAsync<SipDto>())!;
            sip1.MatchedLinesCount.ShouldBe(1);
        }

        using (var resp2 = await harness.Client.PostAsJsonAsync("/api/sips", new
               {
                   instrumentId = mf2Id,
                   accountId = cdslId,
                   sourceAccountId = bankId,
                   labelPattern = "ICCL",
                   amount = "10000.00",
                   matchExactAmount = true,
                   debitDay = 10,
                   frequency = "monthly",
                   active = true,
               }))
        {
            resp2.StatusCode.ShouldBe(HttpStatusCode.Created);
            var sip2 = (await resp2.Content.ReadFromJsonAsync<SipDto>())!;
            sip2.MatchedLinesCount.ShouldBe(1);
        }

        // Check holdings list deltas and active SIP summary.
        var holdings = await harness.Client.GetFromJsonAsync<List<InvestmentHoldingDto>>("/api/investments");
        holdings.ShouldNotBeNull();
        holdings.Count.ShouldBe(3);

        var mf1Holding = holdings.Single(h => h.InstrumentId == mf1Id);
        mf1Holding.ValueInr.ShouldBe("14250.00");
        mf1Holding.CostInr.ShouldBe("12000.00");
        mf1Holding.UnrealisedGainInr.ShouldBe("2250.00");
        mf1Holding.UnrealisedGainPercent.ShouldBe(18.75);
        mf1Holding.PreviousValueInr.ShouldBe("9000.00");
        mf1Holding.ValueChangeInr.ShouldBe("5250.00");
        mf1Holding.ActiveSipCount.ShouldBe(1);
        mf1Holding.MonthlySipTotal.ShouldBe("5000.00");
        mf1Holding.HistoryCount.ShouldBe(2);

        // Open MF1 detail and verify ONLY the ₹5,000.00 ICCL line matched.
        var mf1Detail = await harness.Client.GetFromJsonAsync<InvestmentDetailDto>($"/api/investments/{mf1Id}");
        mf1Detail.ShouldNotBeNull();
        mf1Detail.Snapshots.Count.ShouldBe(2);
        mf1Detail.Sips.Count.ShouldBe(1);
        mf1Detail.MatchedSipLines.Count.ShouldBe(1);
        mf1Detail.MatchedSipLines[0].Amount.ShouldBe("5000.00");
        mf1Detail.MatchedSipLines[0].SourceFilename.ShouldBe("sbi-nov-2026.pdf");

        // Pause and delete SIP1.
        using (var patchResp = await harness.Client.PatchAsJsonAsync($"/api/sips/{sip1.Id}", new { active = false }))
        {
            patchResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var patched = await patchResp.Content.ReadFromJsonAsync<SipDto>();
            patched!.Active.ShouldBeFalse();
        }

        using (var delResp = await harness.Client.DeleteAsync($"/api/sips/{sip1.Id}"))
        {
            delResp.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        // Legacy instruments containing CDSL corporate-action strings are returned cleanly by both Investments and Net Worth endpoints.
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var splitStock = new InstrumentEntity
            {
                Kind = InstrumentKinds.StockIn,
                Isin = "INE999Z01099",
                Symbol = "ACMEFIN",
                Name = "EQUITY SHARES WITH FACE VALUE RE. 1/- AFTER ACME FINANCE LIMITED#NEW",
                Currency = "INR",
            };
            db.Instruments.Add(splitStock);
            await db.SaveChangesAsync();

            db.ValuationSnapshots.Add(new ValuationSnapshotEntity
            {
                AccountId = cdslId,
                InstrumentId = splitStock.Id,
                AsOf = new DateOnly(2026, 12, 1),
                Units = 10m,
                Price = 500m,
                Value = 5000m,
                Currency = "INR",
                ValueInr = 5000m,
                Origin = ValuationOrigins.Statement,
            });
            await db.SaveChangesAsync();

            var refreshed = await harness.Client.GetFromJsonAsync<List<InvestmentHoldingDto>>("/api/investments");
            var splitHolding = refreshed!.Single(h => h.InstrumentId == splitStock.Id);
            splitHolding.Name.ShouldBe("Acme Finance Limited");

            var detail = await harness.Client.GetFromJsonAsync<InvestmentDetailDto>($"/api/investments/{splitStock.Id}");
            detail!.Holding.Name.ShouldBe("Acme Finance Limited");

            var netWorth = await harness.Client.GetFromJsonAsync<NetWorthSummaryDto>("/api/net-worth?asOf=2026-12-05");
            netWorth!.Snapshots.Single(s => s.InstrumentId == splitStock.Id).InstrumentName.ShouldBe("Acme Finance Limited");
        }

        LogScan.AssertClean(harness.LogSink);
    }
}
