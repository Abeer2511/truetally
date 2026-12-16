using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Jobs;

namespace TrueTally.Api.Tests.Documents;

public sealed class IndmoneyImportTests
{
    [Fact]
    public async Task Lrs_commit_creates_usd_broker_posting_gst_fee_and_matches_bank_debit_as_lrs_transfer_with_undo()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var bankId = await CreateAccountAsync(harness, AccountKinds.Savings, "Primary Savings", Institutions.Sbi, "5951", "2026-04-01", "50000.00");
        var brokerId = await CreateAccountAsync(harness, AccountKinds.UsBroker, "INDmoney US", Institutions.Indmoney, null, "2026-04-01", "0.00");

        // 1. Import bank statement with a ₹10,000.00 LRS debit and label it as Transfer (Transfers in transit).
        var sbiPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX5951",
            opening: 50000.00m,
            rows: [("01-05-26", "NEFT/LRS/INDMONEY OUTWARD", "REF9001", 0m, 10000.00m, 40000.00m)],
            closingDate: "31-05-26",
            closing: 40000.00m);

        var bankDocId = await UploadParseAndCommitAsync(harness, "sbi-may.pdf", sbiPdf, bankId);
        bankDocId.ShouldBeGreaterThan(0);

        var bankLines = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={bankId}");
        bankLines.ShouldNotBeNull();
        bankLines.Items.Count.ShouldBe(1);
        var bankLineKey = bankLines.Items[0].LineKey;

        var labelResp = await harness.Client.PutAsJsonAsync($"/api/lines/{bankId}/{bankLineKey}/label", new
        {
            entryKind = EntryKinds.Transfer,
        });
        labelResp.StatusCode.ShouldBe(HttpStatusCode.OK);

        // 2. Upload, parse, and commit synthetic LRS workbook (INR 9,955.00 + GST 45.00 = ₹10,000.00, USD 110.29 @ 90.26).
        var lrsBytes = BuildSyntheticLrsXlsx(
            depositDate: new DateOnly(2026, 5, 1),
            inrAmount: 9955.00m,
            gstCharged: 45.00m,
            exchangeRate: 90.26m,
            usdAmount: 110.29m);

        var lrsUpload = await UploadSingleFileAsync(harness, "indmoney-lrs.xlsx", lrsBytes);
        lrsUpload.Count.ShouldBe(1);
        lrsUpload[0].Outcome.ShouldBe("queued");
        var lrsDocId = lrsUpload[0].DocumentId!.Value;

        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var preview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{lrsDocId}/preview");
        preview.ShouldNotBeNull();
        preview.DocType.ShouldBe(DocTypes.IndmoneyLrs);
        preview.AccountId.ShouldBe(brokerId);
        preview.TotalLines.ShouldBe(1);

        var commitResp = await harness.Client.PostAsJsonAsync($"/api/documents/{lrsDocId}/commit", new { });
        commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var commitResult = await commitResp.Content.ReadFromJsonAsync<ImportResultDto>();
        commitResult!.LinesAdded.ShouldBe(1);

        // Verify US broker balance is 110.29 USD, Bank and card fees got 45.00 INR, Transfers in transit nets to 0.00 INR,
        // and TransferMatcher proposed an lrs link between the bank debit and LRS deposit.
        var brokerAccount = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{brokerId}");
        brokerAccount.ShouldNotBeNull();
        brokerAccount.Currency.ShouldBe("USD");
        brokerAccount.Balance.ShouldBe("110.29");

        var transfers = await harness.Client.GetFromJsonAsync<List<TransferLinkDto>>("/api/transfers");
        transfers.ShouldNotBeNull();
        var lrsLink = transfers.SingleOrDefault(t => t.From.AccountId == bankId && t.To?.AccountId == brokerId);
        lrsLink.ShouldNotBeNull();
        lrsLink.Kind.ShouldBe(TransferKinds.Lrs);
        lrsLink.State.ShouldBe(TransferStates.Suggested);

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var transitAccId = await db.Accounts
                .Where(static a => a.Name == SystemNames.TransfersInTransitAccount)
                .Select(static a => a.Id)
                .SingleAsync();
            var transitSum = await db.Postings
                .Where(p => p.AccountId == transitAccId)
                .SumAsync(static p => p.Amount);
            transitSum.ShouldBe(0.00m);

            var feeCatId = await db.Categories
                .Where(static c => c.Name == "Bank and card fees")
                .Select(static c => c.Id)
                .SingleAsync();
            var feeSum = await db.Postings
                .Where(p => p.CategoryId == feeCatId)
                .SumAsync(static p => p.Amount);
            feeSum.ShouldBe(45.00m);
        }

        // Undo removes LRS line + LRS GST fee cleanly.
        var undoResp = await harness.Client.PostAsync($"/api/documents/{lrsDocId}/undo", content: null);
        undoResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var brokerAfterUndo = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{brokerId}");
        brokerAfterUndo!.Balance.ShouldBe("0.00");

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var feeCatId = await db.Categories
                .Where(static c => c.Name == "Bank and card fees")
                .Select(static c => c.Id)
                .SingleAsync();
            var feeSumAfterUndo = await db.Postings
                .Where(p => p.CategoryId == feeCatId)
                .SumAsync(static p => p.Amount);
            feeSumAfterUndo.ShouldBe(0.00m);
        }

        LogScan.AssertClean(harness.LogSink, forbiddenLiterals: ["SYNTHETIC", "Synthetic Owner", "SYNTHBANK"]);
    }

    [Fact]
    public async Task Wallet_and_holdings_enforce_fx_rate_ten_cent_reconciliation_review_and_snapshot_commit()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var brokerId = await CreateAccountAsync(harness, AccountKinds.UsBroker, "INDmoney US", Institutions.Indmoney, null, "2026-04-01", "0.00");
        var jobRunner = harness.Services.GetRequiredService<JobRunner>();

        // 1. Wallet uploaded & parsed: BUY 1.0 AAPL ($100.00) + COMMISSION ($0.25) + DIVIDEND ($0.50) + DEPOSIT SETTLEMENT duplicate.
        var walletBytes = BuildSyntheticWalletXlsx(
            rows:
            [
                (new DateOnly(2026, 5, 1), "DEPOSIT", "Deposit of $110", "Money In", 110.00m, null, 0m, 0m, 0m, 110.00m),
                (new DateOnly(2026, 5, 1), "DEPOSIT SETTLEMENT", "Deposit Settlement of $110", "Money In", 110.00m, null, 0m, 0m, 0m, 110.00m),
                (new DateOnly(2026, 5, 2), "BUY", "Bought 1.0 AAPL", "Money Out", 100.00m, "AAPL", 1.00000000m, 100.00m, 0m, 10.00m),
                (new DateOnly(2026, 5, 3), "COMMISSION", "Commission fee", "Money Out", 0.25m, null, 0m, 0m, 0.25m, 9.75m),
                (new DateOnly(2026, 5, 10), "DIVIDEND", "Dividend for AAPL", "Money In", 0.50m, "AAPL", 0m, 0m, 0m, 10.25m),
            ],
            totalIn: 110.50m,
            totalOut: 100.25m);

        var walletUpload = await UploadSingleFileAsync(harness, "indmoney-wallet.xlsx", walletBytes);
        var walletDocId = walletUpload[0].DocumentId!.Value;
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        // Committing wallet without any LRS rate or usdInrRate fails cleanly with 400.
        var noRateCommit = await harness.Client.PostAsJsonAsync($"/api/documents/{walletDocId}/commit", new { });
        noRateCommit.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Commit wallet with explicit usdInrRate = "90.00".
        var walletCommit = await harness.Client.PostAsJsonAsync($"/api/documents/{walletDocId}/commit", new
        {
            usdInrRate = "90.00",
        });
        walletCommit.StatusCode.ShouldBe(HttpStatusCode.OK);
        var walletResult = await walletCommit.Content.ReadFromJsonAsync<ImportResultDto>();
        // Only COMMISSION and DIVIDEND become statement lines (DEPOSIT/DEPOSIT SETTLEMENT/BUY do not double-post).
        walletResult!.LinesAdded.ShouldBe(2);

        // 2. Holdings with > $0.10 gap vs wallet (1.0200 AAPL vs 1.0000 -> $2.00 gap) routes to extraction_reviews.
        var mismatchedHoldings = BuildSyntheticHoldingsXlsx(
            qty: 1.02000000m,
            marketPrice: 100.00m,
            marketValue: 102.0000m,
            invested: 100.00m,
            unrealized: 2.0000m);

        var badHoldingsUpload = await UploadSingleFileAsync(harness, "holdings-mismatch.xlsx", mismatchedHoldings);
        var badHoldingsDocId = badHoldingsUpload[0].DocumentId!.Value;
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var badDoc = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{badHoldingsDocId}");
        badDoc!.Status.ShouldBe(DocumentStatuses.Rejected);
        badDoc.RejectCode.ShouldBe("extraction_review_required");

        var reviews = await harness.Client.GetFromJsonAsync<List<ExtractionReviewDto>>("/api/extraction-reviews?state=open");
        reviews.ShouldNotBeNull();
        reviews.Count.ShouldBe(1);
        reviews[0].FailedCheck.ShouldBe("holdings_wallet_reconciliation");

        // Accepting reconciliation gap STILL enforces 4-decimal holdings math checks.
        var brokenMathJson = JsonSerializer.Serialize(new
        {
            asOfDate = "2026-05-31",
            accountNumber = "99001122",
            rows = new[]
            {
                new
                {
                    rowNumber = 7,
                    symbol = "AAPL",
                    name = "Apple Inc",
                    quantity = 1.02000000m,
                    costPriceUsd = 98.039216m,
                    investedUsd = 100.0000m,
                    marketPriceUsd = 100.000000m,
                    marketValueUsd = 150.0000m,
                    unrealizedReturnsUsd = 50.0000m,
                    broker = "INDMONEY GLOBAL",
                },
            },
        });
        var badMathAcceptResp = await harness.Client.PutAsJsonAsync($"/api/extraction-reviews/{reviews[0].Id}", new
        {
            extractedJson = brokenMathJson,
            acceptReconciliationGap = true,
        });
        badMathAcceptResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var badMathReview = await badMathAcceptResp.Content.ReadFromJsonAsync<ExtractionReviewDto>();
        badMathReview!.State.ShouldBe(ExtractionReviewStates.Open);
        badMathReview.FailedCheck.ShouldBe("holdings_market_value_math");

        // Accepting reconciliation gap with valid 4-decimal math stages the unedited holdings (1.0200 AAPL) cleanly.
        var acceptGapResp = await harness.Client.PutAsJsonAsync($"/api/extraction-reviews/{reviews[0].Id}", new
        {
            extractedJson = reviews[0].ExtractedJson,
            acceptReconciliationGap = true,
        });
        acceptGapResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var fixedReview = await acceptGapResp.Content.ReadFromJsonAsync<ExtractionReviewDto>();
        fixedReview!.State.ShouldBe(ExtractionReviewStates.Fixed);

        // 3. Committing holdings requires usdInrRate and writes Instruments + ValuationSnapshots.
        var missingRateHoldings = await harness.Client.PostAsJsonAsync($"/api/documents/{badHoldingsDocId}/commit", new { });
        missingRateHoldings.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var invalidRateHoldings = await harness.Client.PostAsJsonAsync($"/api/documents/{badHoldingsDocId}/commit", new
        {
            usdInrRate = "0",
        });
        invalidRateHoldings.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var commitHoldingsResp = await harness.Client.PostAsJsonAsync($"/api/documents/{badHoldingsDocId}/commit", new
        {
            usdInrRate = "86.5000",
        });
        commitHoldingsResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var holdingsResult = await commitHoldingsResp.Content.ReadFromJsonAsync<ImportResultDto>();
        holdingsResult!.LinesAdded.ShouldBe(1);

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var inst = await db.Instruments.SingleAsync(static i => i.Symbol == "AAPL" && i.Kind == InstrumentKinds.StockUs);
            var snap = await db.ValuationSnapshots.SingleAsync(v => v.AccountId == brokerId && v.InstrumentId == inst.Id);
            snap.Units.ShouldBe(1.02000000m);
            snap.Price.ShouldBe(100.000000m);
            snap.Value.ShouldBe(102.000000m);
            snap.Currency.ShouldBe("USD");
            snap.FxRate.ShouldBe(86.500000m);
            snap.ValueInr.ShouldBe(8823.00m);
            snap.CostInr.ShouldBe(8650.00m);
            snap.Origin.ShouldBe(ValuationOrigins.Statement);
            snap.DocumentId.ShouldBe(badHoldingsDocId);
        }

        // Undo removes the snapshot cleanly.
        var undoHoldingsResp = await harness.Client.PostAsync($"/api/documents/{badHoldingsDocId}/undo", content: null);
        undoHoldingsResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.ValuationSnapshots.CountAsync()).ShouldBe(0);
        }

        // Also verify direct passing upload (<= $0.10) succeeds without review.
        var passingHoldings = BuildSyntheticHoldingsXlsx(
            qty: 1.00040000m,
            marketPrice: 100.00m,
            marketValue: 100.0400m,
            invested: 100.00m,
            unrealized: 0.0400m);
        var okHoldingsUpload = await UploadSingleFileAsync(harness, "holdings-ok.xlsx", passingHoldings);
        var okDocId = okHoldingsUpload[0].DocumentId!.Value;
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();
        var okDoc = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{okDocId}");
        okDoc!.Status.ShouldBe(DocumentStatuses.Parsed);

        LogScan.AssertClean(harness.LogSink, forbiddenLiterals: ["99001122"]);
    }

    private static async Task<int> CreateAccountAsync(
        ApiTestHostHarness harness,
        string kind,
        string name,
        string institution,
        string? maskedIdentifier,
        string openingDate,
        string openingBalance)
    {
        var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind,
            name,
            institution,
            maskedIdentifier,
            openingDate,
            openingBalance,
        });
        resp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var dto = await resp.Content.ReadFromJsonAsync<AccountDto>();
        return dto!.Id;
    }

    private static async Task<int> UploadParseAndCommitAsync(
        ApiTestHostHarness harness,
        string fileName,
        byte[] bytes,
        int accountId)
    {
        var uploaded = await UploadSingleFileAsync(harness, fileName, bytes);
        var docId = uploaded[0].DocumentId!.Value;
        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();
        var commit = await harness.Client.PostAsJsonAsync($"/api/documents/{docId}/commit", new { accountId });
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        return docId;
    }

    private static async Task<List<UploadResultDto>> UploadSingleFileAsync(
        ApiTestHostHarness harness,
        string fileName,
        byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "files", fileName);
        using var response = await harness.Client.PostAsync("/api/documents", form);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        return (await response.Content.ReadFromJsonAsync<List<UploadResultDto>>())!;
    }

    private static byte[] BuildSyntheticLrsXlsx(
        DateOnly depositDate,
        decimal inrAmount,
        decimal gstCharged,
        decimal exchangeRate,
        decimal usdAmount)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("LRS Report");
        ws.Cell(1, 1).Value = "Name";
        ws.Cell(1, 2).Value = "Synthetic Owner";
        ws.Cell(3, 1).Value = "Total funds converted(INR)";
        ws.Cell(3, 2).Value = inrAmount;
        ws.Cell(6, 1).Value = "Total GST paid(INR)";
        ws.Cell(6, 2).Value = gstCharged;
        ws.Cell(9, 1).Value = "Total funds(USD)";
        ws.Cell(9, 2).Value = usdAmount;

        string[] headers =
        [
            "Transaction Date", "Bank Used", "Money Movement", "INR Amount",
            "GST Charged", "TCS Charged(Indicative)", "Bank Fixed Fee",
            "Exchange Rate", "USD Amount", "Broker",
        ];
        for (var c = 0; c < headers.Length; c++)
        {
            ws.Cell(14, c + 1).Value = headers[c];
        }

        ws.Cell(15, 1).Value = depositDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ws.Cell(15, 2).Value = "SYNTHBANK";
        ws.Cell(15, 3).Value = "Deposit";
        ws.Cell(15, 4).Value = inrAmount;
        ws.Cell(15, 5).Value = gstCharged;
        ws.Cell(15, 6).Value = "-";
        ws.Cell(15, 7).Value = "-";
        ws.Cell(15, 8).Value = exchangeRate;
        ws.Cell(15, 9).Value = usdAmount;
        ws.Cell(15, 10).Value = "INDMONEY GLOBAL";

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static byte[] BuildSyntheticWalletXlsx(
        IReadOnlyList<(DateOnly Date, string Type, string Desc, string Movement, decimal Amount, string? Ticker, decimal Qty, decimal Price, decimal Comm, decimal Balance)> rows,
        decimal totalIn,
        decimal totalOut)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Wallet Statement");
        ws.Cell(1, 1).Value = "Statement Details";
        ws.Cell(2, 1).Value = "Period From";
        ws.Cell(2, 2).Value = rows.Min(static r => r.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ws.Cell(3, 1).Value = "Period To";
        ws.Cell(3, 2).Value = rows.Max(static r => r.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ws.Cell(4, 1).Value = "Total Money In ($)";
        ws.Cell(4, 2).Value = totalIn;
        ws.Cell(5, 1).Value = "Total Money Out ($)";
        ws.Cell(5, 2).Value = totalOut;

        string[] headers =
        [
            "Date", "Type", "Description", "Money Movement", "($) Amount",
            "Ticker", "Quantity", "($) Price", "($) Commission",
            "($) Updated Trade Balance", "($) Updated Withdrawable Balance",
        ];
        for (var c = 0; c < headers.Length; c++)
        {
            ws.Cell(8, c + 1).Value = headers[c];
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var r = 9 + i;
            var row = rows[i];
            ws.Cell(r, 1).Value = row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ws.Cell(r, 2).Value = row.Type;
            ws.Cell(r, 3).Value = row.Desc;
            ws.Cell(r, 4).Value = row.Movement;
            ws.Cell(r, 5).Value = row.Amount;
            ws.Cell(r, 6).Value = row.Ticker ?? string.Empty;
            ws.Cell(r, 7).Value = row.Qty;
            ws.Cell(r, 8).Value = row.Price;
            ws.Cell(r, 9).Value = row.Comm;
            ws.Cell(r, 10).Value = row.Balance;
            ws.Cell(r, 11).Value = row.Balance;
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static byte[] BuildSyntheticHoldingsXlsx(
        decimal qty,
        decimal marketPrice,
        decimal marketValue,
        decimal invested,
        decimal unrealized)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Holdings Report");
        ws.Cell(1, 1).Value = "Holdings Details";
        ws.Cell(2, 1).Value = "As Of Date";
        ws.Cell(2, 2).Value = "2026-05-31";
        ws.Cell(3, 1).Value = "Account Number";
        ws.Cell(3, 2).Value = "99001122";

        string[] headers =
        [
            "Symbol", "Name", "Quantity", "($) Cost Price", "($) Invested Value",
            "($) Market Price", "($) Market Value", "($) Unrealized Returns", "Broker",
        ];
        for (var c = 0; c < headers.Length; c++)
        {
            ws.Cell(6, c + 1).Value = headers[c];
        }

        ws.Cell(7, 1).Value = "AAPL";
        ws.Cell(7, 2).Value = "Apple Inc";
        ws.Cell(7, 3).Value = qty;
        ws.Cell(7, 4).Value = decimal.Round(invested / qty, 6);
        ws.Cell(7, 5).Value = invested;
        ws.Cell(7, 6).Value = marketPrice;
        ws.Cell(7, 7).Value = marketValue;
        ws.Cell(7, 8).Value = unrealized;
        ws.Cell(7, 9).Value = "INDMONEY GLOBAL";

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
