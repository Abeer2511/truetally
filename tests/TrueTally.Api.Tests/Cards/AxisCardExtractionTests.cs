using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using TrueTally.Api.Documents;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Jobs;
using TrueTally.Llm;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace TrueTally.Api.Tests.Cards;

public sealed class AxisCardExtractionTests
{
    [Fact]
    public async Task Upload_axis_myzone_and_flipkart_replays_llm_stages_commits_reconciles_liability_and_pairs_repayment()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var replay = new QueuedLlmGateway();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 14, 30, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            configureServices: (services, _) =>
            {
                services.RemoveAll<ILlmGateway>();
                services.AddSingleton<ILlmGateway>(replay);
            });
        await harness.UnlockAsync();

        int sbiAccountId;
        int myZoneAccountId;
        int flipkartAccountId;

        using (var r1 = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "SBI Savings",
            institution = Institutions.Sbi,
            maskedIdentifier = "5951",
            openingDate = "2026-09-01",
            openingBalance = "25000.00",
        }))
        {
            r1.StatusCode.ShouldBe(HttpStatusCode.Created);
            sbiAccountId = (await r1.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        using (var r2 = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.CreditCard,
            name = "Axis My Zone",
            institution = Institutions.Axis,
            maskedIdentifier = "7161",
            openingDate = "2026-09-11",
            openingBalance = "-4608.97",
        }))
        {
            r2.StatusCode.ShouldBe(HttpStatusCode.Created);
            myZoneAccountId = (await r2.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        using (var r3 = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.CreditCard,
            name = "Axis Flipkart",
            institution = Institutions.Axis,
            maskedIdentifier = "4511",
            openingDate = "2026-06-11",
            openingBalance = "-538.86",
        }))
        {
            r3.StatusCode.ShouldBe(HttpStatusCode.Created);
            flipkartAccountId = (await r3.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "623564******7161",
              "periodStart": "2026-09-12",
              "periodEnd": "2026-10-10",
              "openingBalance": "4608.97",
              "closingBalance": "3729.52",
              "totalDebits": "3729.52",
              "totalCredits": "4608.97",
              "lines": [
                { "postingDate": "2026-09-19", "amount": "4608.97", "direction": "C", "reference": null, "description": "GREL PAYMENT VERINZEN - VQ974546P1PXL5S1NBUR", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-09-30", "amount": "3729.52", "direction": "D", "reference": null, "description": "GRELME INDIA BORE XE,NINDEL RIVO WAVER", "page": 1, "rowOnPage": 2 }
              ]
            }
            """);

        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "824338******4511",
              "periodStart": "2026-09-12",
              "periodEnd": "2026-10-31",
              "openingBalance": "538.86",
              "closingBalance": "48.75",
              "summaryDebitParts": ["3186.30", "0.00", "0.00"],
              "summaryCreditParts": ["538.86", "3137.55"],
              "lines": [
                { "postingDate": "2026-09-14", "amount": "538.86", "direction": "C", "reference": null, "description": "XERO PAYMENT BRENDQUE - PQ543023DBWKNHU973EO", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-09-22", "amount": "3094.00", "direction": "D", "reference": null, "description": "FENDELSO STORE", "page": 1, "rowOnPage": 2 },
                { "postingDate": "2026-09-22", "amount": "3093.35", "direction": "C", "reference": null, "description": "FENDELSO STORE", "page": 1, "rowOnPage": 3 },
                { "postingDate": "2026-09-26", "amount": "92.30", "direction": "D", "reference": null, "description": "WAVERW SHOP", "page": 1, "rowOnPage": 4 },
                { "postingDate": "2026-10-06", "amount": "44.20", "direction": "C", "reference": null, "description": "CASHBACK CREDIT CIS59", "page": 1, "rowOnPage": 5 }
              ]
            }
            """);

        var sbiPdf = BuildSyntheticSbiSavingsPdf();
        var myZonePdf = BuildSyntheticAxisCardPdf("7161", "12/09/2026 - 10/10/2026", "4,608.97 Dr", "3,729.52 Dr");
        var flipkartPdf = BuildSyntheticAxisCardPdf("4511", "12/09/2026 - 31/10/2026", "538.86 Dr", "48.75 Dr", isFlipkart: true);

        int sbiDocId;
        int myZoneDocId;
        int flipkartDocId;

        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(sbiPdf), "files", "sbi-oct.pdf");
            form.Add(new ByteArrayContent(myZonePdf), "files", "axis-myzone-oct.pdf");
            form.Add(new ByteArrayContent(flipkartPdf), "files", "axis-flipkart-oct.pdf");

            using var uploadResp = await harness.Client.PostAsync("/api/documents", form);
            uploadResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var uploaded = await uploadResp.Content.ReadFromJsonAsync<List<UploadResultDto>>();
            uploaded!.Count.ShouldBe(3);
            uploaded.ShouldAllBe(static u => u.Outcome == "queued");
            sbiDocId = uploaded[0].DocumentId!.Value;
            myZoneDocId = uploaded[1].DocumentId!.Value;
            flipkartDocId = uploaded[2].DocumentId!.Value;
        }

        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        while (await jobRunner.ProcessNextPendingJobAsync())
        {
        }

        replay.Requests.Count.ShouldBe(2);
        replay.Requests.ShouldAllBe(static r => r.Purpose == LlmCallPurposes.ExtractCard);

        // Previews auto-match SBI Savings + Axis My Zone + Axis Flipkart by last-4.
        var myZonePreview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{myZoneDocId}/preview");
        myZonePreview!.AccountId.ShouldBe(myZoneAccountId);
        myZonePreview.ClosingBalance.ShouldBe("3729.52");
        myZonePreview.Checks.ShouldAllBe(static c => c.Passed);

        var flipkartPreview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{flipkartDocId}/preview");
        flipkartPreview!.AccountId.ShouldBe(flipkartAccountId);
        flipkartPreview.ClosingBalance.ShouldBe("48.75");

        foreach (var (docId, acctId) in new[] { (sbiDocId, sbiAccountId), (myZoneDocId, myZoneAccountId), (flipkartDocId, flipkartAccountId) })
        {
            using var commitResp = await harness.Client.PostAsJsonAsync($"/api/documents/{docId}/commit", new
            {
                accountId = acctId,
                sectionIndex = 0,
                duplicateDecisions = Array.Empty<object>(),
            });
            commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // Negative liability sign convention (D-052): balances owe -3729.52 and -48.75.
        var myZoneAcc = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{myZoneAccountId}");
        var flipkartAcc = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{flipkartAccountId}");
        myZoneAcc!.Balance.ShouldBe("-3729.52");
        flipkartAcc!.Balance.ShouldBe("-48.75");

        // Label the SBI bank CRED outflow & Axis My Zone payment inflow as card_payment and confirm pairing.
        var linesPage = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>("/api/lines?limit=200");
        var sbiCredOutflow = linesPage!.Items.Single(l => l.AccountId == sbiAccountId && l.Amount == "4608.97" && l.Direction == "D");
        var cardPaymentInflow = linesPage.Items.Single(l => l.AccountId == myZoneAccountId && l.Amount == "4608.97" && l.Direction == "C");

        using (var labelBank = await harness.Client.PutAsJsonAsync($"/api/lines/{sbiAccountId}/{Uri.EscapeDataString(sbiCredOutflow.LineKey)}/label", new
        {
            entryKind = EntryKinds.CardPayment,
            categoryId = (int?)null,
            bucketOverride = (string?)null,
            note = "CRED repayment",
            decideLater = false,
        }))
        {
            labelBank.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var labelCard = await harness.Client.PutAsJsonAsync($"/api/lines/{myZoneAccountId}/{Uri.EscapeDataString(cardPaymentInflow.LineKey)}/label", new
        {
            entryKind = EntryKinds.CardPayment,
            categoryId = (int?)null,
            bucketOverride = (string?)null,
            note = "Card receipt",
            decideLater = false,
        }))
        {
            labelCard.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var suggestedLinks = await harness.Client.GetFromJsonAsync<List<TransferLinkDto>>("/api/transfers?state=suggested");
        var matchingCardPair = suggestedLinks!.FirstOrDefault(t =>
            t.From.AccountId == sbiAccountId && t.From.LineKey == sbiCredOutflow.LineKey
            && t.To is not null && t.To.AccountId == myZoneAccountId && t.To.LineKey == cardPaymentInflow.LineKey);
        matchingCardPair.ShouldNotBeNull();

        using (var confirmResp = await harness.Client.PostAsync($"/api/transfers/{matchingCardPair.Id}/confirm", content: null))
        {
            confirmResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // Card payments in transit clearing account nets back to 0.00 after confirmation (D-056).
        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var transitAcct = await db.Accounts.SingleAsync(a => a.Name == SystemNames.CardPaymentsInTransitAccount);
            var transitSum = await db.Postings
                .Where(p => p.AccountId == transitAcct.Id)
                .Join(db.Entries.Where(e => e.Posted), p => p.EntryId, e => e.Id, (p, _) => p.Amount)
                .SumAsync();
            transitSum.ShouldBe(0.00m);
        }

        // Close checklist confirms Flipkart (covered to 2026-10-31) matches statement closing balance,
        // and My Zone (cycle ended 2026-10-10) matches its statement balance (-3729.52) while showing cycle coverage to Oct 10.
        var checklist = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-10/checklist");
        var myZoneChecklist = checklist!.Accounts.Single(a => a.AccountId == myZoneAccountId);
        myZoneChecklist.CoveredTo.ShouldBe("2026-10-10");
        myZoneChecklist.LedgerBalance.ShouldBe("-3729.52");
        checklist.Accounts.Single(a => a.AccountId == flipkartAccountId).BalancesMatch.ShouldBe(true);

        LogScan.AssertClean(harness.LogSink, ["VRIN", "FENDELSO"]);
    }

    [Fact]
    public async Task Tampered_axis_card_llm_output_enters_extraction_review_queue_without_posting_entries()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var replay = new QueuedLlmGateway();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            configureServices: (services, _) =>
            {
                services.RemoveAll<ILlmGateway>();
                services.AddSingleton<ILlmGateway>(replay);
            });
        await harness.UnlockAsync();

        int cardAccountId;
        using (var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.CreditCard,
            name = "Axis Flipkart",
            institution = Institutions.Axis,
            maskedIdentifier = "4511",
            openingDate = "2026-06-11",
            openingBalance = "-500.00",
        }))
        {
            resp.StatusCode.ShouldBe(HttpStatusCode.Created);
            cardAccountId = (await resp.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        // Deliberate closing balance mismatch: 500.00 + 250.00 != 900.00.
        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "824338******4511",
              "periodStart": "2026-06-12",
              "periodEnd": "2026-07-10",
              "openingBalance": "500.00",
              "closingBalance": "900.00",
              "totalDebits": "250.00",
              "totalCredits": "0.00",
              "lines": [
                { "postingDate": "2026-06-22", "amount": "250.00", "direction": "D", "reference": null, "description": "ONLINE STORE", "page": 1, "rowOnPage": 1 }
              ]
            }
            """);

        var pdfBytes = BuildSyntheticAxisCardPdf("4511", "12/06/2026 - 10/07/2026", "500.00 Dr", "750.00 Dr", isFlipkart: true);
        int docId;
        int jobId;
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(pdfBytes), "files", "axis-flipkart-tampered.pdf");
            using var uploadResp = await harness.Client.PostAsync("/api/documents", form);
            uploadResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var uploaded = await uploadResp.Content.ReadFromJsonAsync<List<UploadResultDto>>();
            docId = uploaded![0].DocumentId!.Value;
            jobId = uploaded[0].JobId!.Value;
        }

        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        while (await jobRunner.ProcessNextPendingJobAsync())
        {
        }

        var job = await harness.Client.GetFromJsonAsync<JobDto>($"/api/jobs/{jobId}");
        job!.Status.ShouldBe(JobStatuses.Done);

        var doc = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{docId}");
        doc!.Status.ShouldBe(DocumentStatuses.Rejected);
        doc.RejectCode.ShouldBe("extraction_review_required");

        var reviews = await harness.Client.GetFromJsonAsync<List<ExtractionReviewDto>>("/api/extraction-reviews?state=open");
        reviews!.Count.ShouldBe(1);
        reviews[0].DocumentId.ShouldBe(docId);
        reviews[0].FailedCheck.ShouldBe("closing_balance");

        // Zero derived ledger entries posted while review stays open.
        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.Entries.CountAsync(e => e.Origin == EntryOrigins.Derived)).ShouldBe(0);
        }

        // Fixing closingBalance to 750.00 promotes to Parsed preview -> commit works cleanly.
        using (var fixResp = await harness.Client.PutAsJsonAsync($"/api/extraction-reviews/{reviews[0].Id}", new
        {
            extractedJson = """
                {
                  "accountType": "CREDIT CARD",
                  "maskedAccountNumber": "824338******4511",
                  "periodStart": "2026-06-12",
                  "periodEnd": "2026-07-10",
                  "openingBalance": "500.00",
                  "closingBalance": "750.00",
                  "totalDebits": "250.00",
                  "totalCredits": "0.00",
                  "lines": [
                    { "postingDate": "2026-06-22", "amount": "250.00", "direction": "D", "reference": null, "description": "ONLINE STORE", "page": 1, "rowOnPage": 1 }
                  ]
                }
                """,
        }))
        {
            fixResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var fixedDto = await fixResp.Content.ReadFromJsonAsync<ExtractionReviewDto>();
            fixedDto!.State.ShouldBe(ExtractionReviewStates.Fixed);
        }

        using (var commitResp = await harness.Client.PostAsJsonAsync($"/api/documents/{docId}/commit", new
        {
            accountId = cardAccountId,
            sectionIndex = 0,
            duplicateDecisions = Array.Empty<object>(),
        }))
        {
            commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var updatedAccount = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{cardAccountId}");
        updatedAccount!.Balance.ShouldBe("-750.00");

        LogScan.AssertClean(harness.LogSink, ["ONLINE STORE"]);
    }

    private static byte[] BuildSyntheticAxisCardPdf(
        string last4,
        string periodText,
        string prevBal,
        string dueBal,
        bool isFlipkart = false)
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText(isFlipkart ? "Flipkart Axis Bank VISA Credit Card Statement" : "Axis Bank CREDIT CARD STATEMENT", 11, new PdfPoint(40, 770), font);
        p1.AddText($"Card No: 623564******{last4}", 9, new PdfPoint(40, 745), font);
        p1.AddText($"Statement Period {periodText}", 9, new PdfPoint(40, 725), font);
        p1.AddText($"Previous Balance {prevBal} Total Payment Due {dueBal}", 9, new PdfPoint(40, 700), font);
        p1.AddText(isFlipkart
            ? "DATE TRANSACTION DETAILS MERCHANT CATEGORY AMOUNT (Rs.) CASHBACK EARNED"
            : "DATE TRANSACTION DETAILS MERCHANT CATEGORY AMOUNT (Rs.)", 8, new PdfPoint(40, 660), font);
        p1.AddText("axis.bank.in", 8, new PdfPoint(40, 40), font);
        return builder.Build();
    }

    private static byte[] BuildSyntheticSbiSavingsPdf()
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText("TRANSACTION DETAILS", 11, new PdfPoint(10, 760), font);
        p1.AddText("SAVING ACCOUNT", 10, new PdfPoint(15, 740), font);
        p1.AddText("XXXXXXX5951", 10, new PdfPoint(15, 720), font);
        AddSbiRow(p1, font, 700, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        p1.AddText("Your Opening Balance on 01-10-26: 25,000.00", 8, new PdfPoint(12, 680), font);
        AddSbiRow(p1, font, 650, "02-10-26", "UPI/DR/112233445566/CRED/UTIB/cred@axb/Card", "-", "0", "4,608.97", "20,391.03");
        p1.AddText("Your Closing Balance on 31-10-26: 20,391.03", 8, new PdfPoint(12, 620), font);
        return builder.Build();
    }

    private static void AddSbiRow(
        PdfPageBuilder page,
        PdfDocumentBuilder.AddedFont font,
        double y,
        string date,
        string narration,
        string refNo,
        string credit,
        string debit,
        string balance)
    {
        page.AddText(date, 9, new PdfPoint(19, y), font);
        page.AddText(narration, 9, new PdfPoint(62, y), font);
        page.AddText(refNo, 9, new PdfPoint(295, y), font);
        page.AddText(credit, 9, new PdfPoint(405, y), font);
        page.AddText(debit, 9, new PdfPoint(465, y), font);
        page.AddText(balance, 9, new PdfPoint(520, y), font);
    }

    private sealed class QueuedLlmGateway : ILlmGateway
    {
        private readonly Queue<string> _responses = new();
        public List<LlmStructuredRequest> Requests { get; } = [];

        public void Enqueue(string json) => _responses.Enqueue(json);

        public Task<LlmStructuredResult> ExtractCardStatementAsync(
            LlmStructuredRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var next = _responses.Dequeue();
            return Task.FromResult(new LlmStructuredResult(
                LlmCallId: 0,
                JsonPayload: next,
                ModelReturned: LlmGateway.DefaultModel,
                InputTokens: 1500,
                OutputTokens: 300,
                CostUsd: 0.0010m,
                LatencyMs: 120,
                Attempts: 1));
        }

        public Task<LlmStructuredResult> ExtractPayslipAsync(LlmStructuredRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LlmStructuredResult> ExtractForm16Async(LlmStructuredRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LlmStructuredResult> ExtractEpfPassbookAsync(LlmStructuredRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LlmStructuredResult> ExtractPpfStatementAsync(LlmStructuredRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<LlmKbChatResult> AskKnowledgeBaseAsync(LlmKbChatRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
