using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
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

public sealed class SbiAndIciciCardExtractionTests
{
    [Fact]
    public async Task Upload_sbi_card_valid_and_mismatched_statements_handle_preview_commit_and_review()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var replay = new QueuedLlmGateway();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 16, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            configureServices: (services, _) =>
            {
                services.RemoveAll<ILlmGateway>();
                services.AddSingleton<ILlmGateway>(replay);
            });
        await harness.UnlockAsync();

        int sbiCardAccountId;
        using (var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.CreditCard,
            name = "SBI Pulse",
            institution = Institutions.SbiCard,
            maskedIdentifier = "9032",
            openingDate = "2026-07-08",
            openingBalance = "-9782.51",
        }))
        {
            resp.StatusCode.ShouldBe(HttpStatusCode.Created);
            sbiCardAccountId = (await resp.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        // First upload: valid SBI Card JSON.
        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "XXXX XXXX XXXX XX32",
              "periodStart": "2026-07-09",
              "periodEnd": "2026-08-31",
              "openingBalance": "9782.51",
              "closingBalance": "16478.02",
              "totalDebits": "16478.02",
              "totalCredits": "9782.51",
              "lines": [
                { "postingDate": "2026-07-25", "amount": "9782.51", "direction": "C", "reference": null, "description": "DIRECT DEBIT PAYMENT(ACH)", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-08-11", "amount": "16478.02", "direction": "D", "reference": null, "description": "PHARMACY STORE", "page": 1, "rowOnPage": 2 }
              ]
            }
            """);

        // Second upload: tampered closing balance fails deterministic check -> extraction_reviews.
        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "XXXX XXXX XXXX XX32",
              "periodStart": "2026-09-01",
              "periodEnd": "2026-09-30",
              "openingBalance": "16478.02",
              "closingBalance": "19000.00",
              "totalDebits": "1500.00",
              "totalCredits": "0.00",
              "lines": [
                { "postingDate": "2026-09-12", "amount": "1500.00", "direction": "D", "reference": null, "description": "BOOKSHOP", "page": 1, "rowOnPage": 1 }
              ]
            }
            """);

        var validPdf = BuildSyntheticSbiCardPdf("Aug 2026", "9,782.51", "16,478.02");
        var badPdf = BuildSyntheticSbiCardPdf("Sep 2026", "16,478.02", "17,978.02");

        int validDocId;
        int badDocId;

        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(validPdf), "files", "sbi-pulse-aug.pdf");
            form.Add(new ByteArrayContent(badPdf), "files", "sbi-pulse-sep.pdf");
            using var uploadResp = await harness.Client.PostAsync("/api/documents", form);
            uploadResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var results = await uploadResp.Content.ReadFromJsonAsync<List<UploadResultDto>>();
            results!.Count.ShouldBe(2);
            validDocId = results[0].DocumentId!.Value;
            badDocId = results[1].DocumentId!.Value;
        }

        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        while (await jobRunner.ProcessNextPendingJobAsync())
        {
        }

        var preview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{validDocId}/preview");
        preview!.DocType.ShouldBe(DocTypes.SbiCard);
        preview.AccountId.ShouldBe(sbiCardAccountId);
        preview.CandidateAccountIds.ShouldContain(sbiCardAccountId);
        preview.ClosingBalance.ShouldBe("16478.02");

        using (var commitResp = await harness.Client.PostAsJsonAsync($"/api/documents/{validDocId}/commit", new
        {
            accountId = sbiCardAccountId,
            sectionIndex = 0,
            duplicateDecisions = Array.Empty<object>(),
        }))
        {
            commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var cardAccount = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{sbiCardAccountId}");
        cardAccount!.Balance.ShouldBe("-16478.02");

        var checklist = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-08/checklist");
        checklist!.Accounts.Single(a => a.AccountId == sbiCardAccountId).BalancesMatch.ShouldBe(true);

        // Mismatched second statement sits in extraction_reviews without modifying account balance.
        var badDoc = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{badDocId}");
        badDoc!.Status.ShouldBe(DocumentStatuses.Rejected);
        badDoc.RejectCode.ShouldBe("extraction_review_required");

        var reviews = await harness.Client.GetFromJsonAsync<List<ExtractionReviewDto>>("/api/extraction-reviews?state=open");
        reviews!.Count.ShouldBe(1);
        reviews[0].DocumentId.ShouldBe(badDocId);
        reviews[0].FailedCheck.ShouldBe("closing_balance");

        // Concern 9: Retrying a rejected extraction_review_required document via POST /api/documents/{id}/retry
        // discards the open review and re-queues extraction cleanly.
        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "XXXX XXXX XXXX XX32",
              "periodStart": "2026-09-01",
              "periodEnd": "2026-09-30",
              "openingBalance": "16478.02",
              "closingBalance": "17978.02",
              "totalDebits": "1500.00",
              "totalCredits": "0.00",
              "lines": [
                { "postingDate": "2026-09-12", "amount": "1500.00", "direction": "D", "reference": null, "description": "BOOKSHOP", "page": 1, "rowOnPage": 1 }
              ]
            }
            """);

        using (var retryResp = await harness.Client.PostAsJsonAsync($"/api/documents/{badDocId}/retry", new { }))
        {
            retryResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        var openReviewsAfterRetry = await harness.Client.GetFromJsonAsync<List<ExtractionReviewDto>>("/api/extraction-reviews?state=open");
        openReviewsAfterRetry!.ShouldBeEmpty();

        while (await jobRunner.ProcessNextPendingJobAsync())
        {
        }

        var retriedDoc = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{badDocId}");
        retriedDoc!.Status.ShouldBe(DocumentStatuses.Parsed);

        // Also test re-uploading a rejected file re-queues it as "queued" (not duplicate_file).
        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "XXXX XXXX XXXX XX32",
              "periodStart": "2026-10-01",
              "periodEnd": "2026-10-31",
              "openingBalance": "17978.02",
              "closingBalance": "19000.00",
              "totalDebits": "100.00",
              "totalCredits": "0.00",
              "lines": [
                { "postingDate": "2026-10-12", "amount": "100.00", "direction": "D", "reference": null, "description": "TEA SHOP", "page": 1, "rowOnPage": 1 }
              ]
            }
            """);
        var rejectThenReuploadPdf = BuildSyntheticSbiCardPdf("Oct 2026", "17,978.02", "18,078.02");
        int thirdDocId;
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(rejectThenReuploadPdf), "files", "sbi-pulse-oct-retry.pdf");
            using var uResp = await harness.Client.PostAsync("/api/documents", form);
            uResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            thirdDocId = (await uResp.Content.ReadFromJsonAsync<List<UploadResultDto>>())![0].DocumentId!.Value;
        }
        while (await jobRunner.ProcessNextPendingJobAsync()) { }
        (await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{thirdDocId}"))!.Status.ShouldBe(DocumentStatuses.Rejected);

        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "XXXX XXXX XXXX XX32",
              "periodStart": "2026-10-01",
              "periodEnd": "2026-10-31",
              "openingBalance": "17978.02",
              "closingBalance": "18078.02",
              "totalDebits": "100.00",
              "totalCredits": "0.00",
              "lines": [
                { "postingDate": "2026-10-12", "amount": "100.00", "direction": "D", "reference": null, "description": "TEA SHOP", "page": 1, "rowOnPage": 1 }
              ]
            }
            """);
        using (var reupForm = new MultipartFormDataContent())
        {
            reupForm.Add(new ByteArrayContent(rejectThenReuploadPdf), "files", "sbi-pulse-oct-retry.pdf");
            using var uResp2 = await harness.Client.PostAsync("/api/documents", reupForm);
            uResp2.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var uRes2 = (await uResp2.Content.ReadFromJsonAsync<List<UploadResultDto>>())![0];
            uRes2.Outcome.ShouldBe("queued");
            uRes2.DocumentId.ShouldBe(thirdDocId);
        }
        while (await jobRunner.ProcessNextPendingJobAsync()) { }
        (await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{thirdDocId}"))!.Status.ShouldBe(DocumentStatuses.Parsed);

        LogScan.AssertClean(harness.LogSink, ["PHARMACY STORE", "BOOKSHOP", "TEA SHOP"]);
    }

    [Fact]
    public async Task Upload_icici_card_valid_and_mismatched_statements_handle_preview_commit_and_review()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var replay = new QueuedLlmGateway();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 16, 15, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            configureServices: (services, _) =>
            {
                services.RemoveAll<ILlmGateway>();
                services.AddSingleton<ILlmGateway>(replay);
            });
        await harness.UnlockAsync();

        int iciciAccountId;
        using (var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.CreditCard,
            name = "ICICI Amazon Pay",
            institution = Institutions.Icici,
            maskedIdentifier = "4727",
            openingDate = "2026-09-11",
            openingBalance = "-11584.56",
        }))
        {
            resp.StatusCode.ShouldBe(HttpStatusCode.Created);
            iciciAccountId = (await resp.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "6500XXXXXXXX4727",
              "periodStart": "2026-09-12",
              "periodEnd": "2026-10-31",
              "openingBalance": "11584.56",
              "closingBalance": "3527.82",
              "totalDebits": "3527.82",
              "totalCredits": "11584.56",
              "lines": [
                { "postingDate": "2026-09-19", "amount": "11584.56", "direction": "C", "reference": "69539249968", "description": "BBPS PAYMENT", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-10-09", "amount": "3527.82", "direction": "D", "reference": "72479928764", "description": "AMAZON RETAIL IN", "page": 1, "rowOnPage": 2 }
              ]
            }
            """);

        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "6500XXXXXXXX4727",
              "periodStart": "2026-11-01",
              "periodEnd": "2026-11-30",
              "openingBalance": "3527.82",
              "closingBalance": "9999.00",
              "totalDebits": "400.00",
              "totalCredits": "0.00",
              "lines": [
                { "postingDate": "2026-11-05", "amount": "400.00", "direction": "D", "reference": "81916981971", "description": "AMAZON PRIME", "page": 1, "rowOnPage": 1 }
              ]
            }
            """);

        var validPdf = BuildSyntheticIciciCardPdf("11,584.56", "3,527.82");
        var badPdf = BuildSyntheticIciciCardPdf("3,527.82", "3,927.82");

        int validDocId;
        int badDocId;

        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(validPdf), "files", "icici-amazon-oct.pdf");
            form.Add(new ByteArrayContent(badPdf), "files", "icici-amazon-nov.pdf");
            using var uploadResp = await harness.Client.PostAsync("/api/documents", form);
            uploadResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var results = await uploadResp.Content.ReadFromJsonAsync<List<UploadResultDto>>();
            validDocId = results![0].DocumentId!.Value;
            badDocId = results[1].DocumentId!.Value;
        }

        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        while (await jobRunner.ProcessNextPendingJobAsync())
        {
        }

        var preview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{validDocId}/preview");
        preview!.DocType.ShouldBe(DocTypes.IciciCard);
        preview.AccountId.ShouldBe(iciciAccountId);
        preview.ClosingBalance.ShouldBe("3527.82");

        using (var commitResp = await harness.Client.PostAsJsonAsync($"/api/documents/{validDocId}/commit", new
        {
            accountId = iciciAccountId,
            sectionIndex = 0,
            duplicateDecisions = Array.Empty<object>(),
        }))
        {
            commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var cardAccount = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{iciciAccountId}");
        cardAccount!.Balance.ShouldBe("-3527.82");

        var checklist = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-10/checklist");
        checklist!.Accounts.Single(a => a.AccountId == iciciAccountId).BalancesMatch.ShouldBe(true);

        var badDoc = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{badDocId}");
        badDoc!.Status.ShouldBe(DocumentStatuses.Rejected);
        badDoc.RejectCode.ShouldBe("extraction_review_required");

        var reviews = await harness.Client.GetFromJsonAsync<List<ExtractionReviewDto>>("/api/extraction-reviews?state=open");
        reviews!.Count.ShouldBe(1);
        reviews[0].DocumentId.ShouldBe(badDocId);
        reviews[0].FailedCheck.ShouldBe("closing_balance");

        LogScan.AssertClean(harness.LogSink, ["AMAZON RETAIL IN", "AMAZON PRIME"]);
    }

    [Fact]
    public async Task Upload_sbi_card_with_rounded_Total_Outstanding_preserves_unrounded_balance_across_cycles()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var replay = new QueuedLlmGateway();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 14, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock,
            configureServices: (services, _) =>
            {
                services.RemoveAll<ILlmGateway>();
                services.AddSingleton<ILlmGateway>(replay);
            });
        await harness.UnlockAsync();

        int sbiCardAccountId;
        using (var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.CreditCard,
            name = "SBI Pulse EMI",
            institution = Institutions.SbiCard,
            maskedIdentifier = "9032",
            openingDate = "2026-10-05",
            openingBalance = "-58148.44",
        }))
        {
            resp.StatusCode.ShouldBe(HttpStatusCode.Created);
            sbiCardAccountId = (await resp.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        // Cycle 1: 58,148.44 - 17,691.08 + 3,332.25 = 43,789.61 exact vs 43,789.00 printed rounded Total Outstanding.
        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "XXXX XXXX XXXX XX32",
              "periodStart": "2026-10-06",
              "periodEnd": "2026-11-30",
              "openingBalance": "58148.44",
              "closingBalance": "43789.00",
              "summaryDebitParts": ["1559.30", "1772.95"],
              "summaryCreditParts": ["17691.08"],
              "lines": [
                { "postingDate": "2026-10-09", "amount": "17691.08", "direction": "C", "reference": null, "description": "DIRECT DEBIT PAYMENT(ACH)", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-11-05", "amount": "929.38", "direction": "D", "reference": null, "description": "ANNUAL FEE", "page": 1, "rowOnPage": 2 },
                { "postingDate": "2026-11-05", "amount": "573.12", "direction": "D", "reference": null, "description": "INTEREST ON EMI", "page": 1, "rowOnPage": 3 },
                { "postingDate": "2026-11-05", "amount": "270.45", "direction": "D", "reference": null, "description": "IGST DB", "page": 1, "rowOnPage": 4 },
                { "postingDate": "2026-10-17", "amount": "1559.30", "direction": "D", "reference": null, "description": "MERCHANT SHOP", "page": 1, "rowOnPage": 5 }
              ]
            }
            """);

        // Cycle 2: SBI carries exact unrounded 43,789.61 forward into next month's Previous Balance ->
        // fee reversal (1499.00 C, EXCL TAX 269.82) + payment (11,197.82 C) + skipped EMI (EXCL TAX 134.04) ->
        // net IGST CR @ 18.00% (135.78 C) + INTEREST ON EMI (744.67 D) + purchase (2,500.00 D).
        // Summary credits = 12,966.64 vs C lines = 12,832.60 (gap 134.04); summary debits = 2,634.04 + 744.67 = 3,378.71 vs D lines = 3,244.67 (gap 134.04).
        // Exact closing = 43,789.61 - 12,832.60 + 3,244.67 = 34,201.68 vs printed rounded 34,202.00.
        replay.Enqueue("""
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "XXXX XXXX XXXX XX32",
              "periodStart": "2026-12-01",
              "periodEnd": "2026-12-31",
              "openingBalance": "43789.61",
              "closingBalance": "34202.00",
              "summaryDebitParts": ["2634.04", "744.67"],
              "summaryCreditParts": ["12966.64"],
              "taxHints": ["134.04"],
              "lines": [
                { "postingDate": "2026-12-01", "amount": "1499.00", "direction": "C", "reference": null, "description": "SBR ANNUAL FEE REVERSA(EXCL TAX 269.82)", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-12-10", "amount": "11197.82", "direction": "C", "reference": null, "description": "DIRECT DEBIT PAYMENT(ACH)", "page": 1, "rowOnPage": 2 },
                { "postingDate": "2026-12-31", "amount": "744.67", "direction": "D", "reference": null, "description": "INTEREST ON EMI", "page": 1, "rowOnPage": 4 },
                { "postingDate": "2026-12-31", "amount": "135.78", "direction": "C", "reference": null, "description": "IGST CR @ 18.00%", "page": 1, "rowOnPage": 5 },
                { "postingDate": "2026-12-15", "amount": "2500.00", "direction": "D", "reference": null, "description": "GROCERY MART", "page": 1, "rowOnPage": 6 }
              ]
            }
            """);

        var pdf1 = BuildSyntheticSbiCardPdf("Nov 2026", "58,148.44", "43,789.00");
        var pdf2 = BuildSyntheticSbiCardPdf("Dec 2026", "43,789.61", "34,202.00");

        int doc1Id;
        int doc2Id;
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(pdf1), "files", "sbi-nov-emi.pdf");
            form.Add(new ByteArrayContent(pdf2), "files", "sbi-dec-emi.pdf");
            using var uploadResp = await harness.Client.PostAsync("/api/documents", form);
            uploadResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var uploaded = await uploadResp.Content.ReadFromJsonAsync<List<UploadResultDto>>();
            doc1Id = uploaded![0].DocumentId!.Value;
            doc2Id = uploaded[1].DocumentId!.Value;
        }

        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        while (await jobRunner.ProcessNextPendingJobAsync())
        {
        }

        var preview1 = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{doc1Id}/preview");
        preview1!.ClosingBalance.ShouldBe("43789.61");
        preview1.RoundingAdjustments.ShouldBeEmpty();

        foreach (var docId in new[] { doc1Id, doc2Id })
        {
            using var commitResp = await harness.Client.PostAsJsonAsync($"/api/documents/{docId}/commit", new
            {
                accountId = sbiCardAccountId,
                sectionIndex = 0,
                duplicateDecisions = Array.Empty<object>(),
            });
            commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var accountAfterDec = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{sbiCardAccountId}");
        accountAfterDec!.Balance.ShouldBe("-34201.68");

        var novChecklist = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-11/checklist");
        novChecklist!.Accounts.Single(a => a.AccountId == sbiCardAccountId).BalancesMatch.ShouldBe(true);

        var decChecklist = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-12/checklist");
        decChecklist!.Accounts.Single(a => a.AccountId == sbiCardAccountId).BalancesMatch.ShouldBe(true);

        LogScan.AssertClean(harness.LogSink, ["MERCHANT SHOP", "GROCERY MART"]);
    }

    private static byte[] BuildSyntheticIciciCardPdf(string prevBal, string totalDue)
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText("ICICI Bank CREDIT CARD STATEMENT", 10, new PdfPoint(40, 770), font);
        p1.AddText("STATEMENT SUMMARY Previous Balance Total Amount due", 9, new PdfPoint(40, 745), font);
        p1.AddText($"{prevBal} {totalDue}", 9, new PdfPoint(40, 725), font);
        p1.AddText("Date SerNo. Transaction Details Reward Intl. Amount", 9, new PdfPoint(40, 680), font);
        p1.AddText("6500XXXXXXXX4727", 9, new PdfPoint(40, 660), font);
        p1.AddText("icici.bank.in", 8, new PdfPoint(40, 40), font);
        return builder.Build();
    }

    private static byte[] BuildSyntheticSbiCardPdf(string periodLabel, string prevBal, string totalDue)
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText("SBI Card Credit Card Number", 10, new PdfPoint(40, 770), font);
        p1.AddText("XXXX XXXX XXXX XX32", 9, new PdfPoint(40, 750), font);
        p1.AddText($"Previous Balance {prevBal} Total Outstanding {totalDue}", 9, new PdfPoint(40, 720), font);
        p1.AddText($"Date Transaction Details Amount (Rs.) ({periodLabel})", 9, new PdfPoint(40, 680), font);
        p1.AddText("C=Credit; D=Debit; TAD=Total Amount Due;", 8, new PdfPoint(40, 60), font);
        builder.AddPage(PageSize.A4); // blank promo page (just like SBI Pulse)
        return builder.Build();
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
            return Task.FromResult(new LlmStructuredResult(
                LlmCallId: 0,
                JsonPayload: _responses.Dequeue(),
                ModelReturned: LlmGateway.DefaultModel,
                InputTokens: 1800,
                OutputTokens: 320,
                CostUsd: 0.0012m,
                LatencyMs: 140,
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
