using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Documents;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace TrueTally.Api.Tests.Documents;

public sealed class ExtractionReviewEndpointsTests
{
    [Fact]
    public async Task Failed_extraction_enters_review_queue_displays_source_pages_rechecks_and_promotes_on_fix()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        int cardAccountId;
        using (var acctResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.CreditCard,
            name = "Axis Flipkart Card",
            institution = Institutions.Axis,
            maskedIdentifier = "4455",
            openingDate = "2026-10-31",
            openingBalance = "-500.00",
        }))
        {
            acctResp.StatusCode.ShouldBe(HttpStatusCode.Created);
            cardAccountId = (await acctResp.Content.ReadFromJsonAsync<AccountDto>())!.Id;
        }

        var pdfBytes = BuildSyntheticCardPdf("Card XXXX4455", "Statement Period 01 Nov 2026 - 30 Nov 2026", "500.00", "250.00", "750.00");

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        int docId;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var doc = new SourceDocumentEntity
            {
                Sha256 = SHA256.HashData(pdfBytes),
                DocType = DocTypes.AxisCard,
                OriginalFilename = "axis-card-nov.pdf",
                SizeBytes = pdfBytes.Length,
                Status = DocumentStatuses.Parsing,
                ReceivedAt = clock.GetUtcNow(),
                CreatedAt = clock.GetUtcNow(),
                UpdatedAt = clock.GetUtcNow(),
            };
            db.SourceDocuments.Add(doc);
            await db.SaveChangesAsync();
            db.SourceDocumentContents.Add(new SourceDocumentContentEntity
            {
                SourceDocumentId = doc.Id,
                Content = pdfBytes,
                CreatedAt = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync();
            docId = doc.Id;
        }

        var reviewService = harness.Services.GetRequiredService<ExtractionReviewService>();
        var created = await reviewService.CreateOpenReviewAsync(
            docId,
            llmCallId: null,
            extractedJson: """
                {
                  "accountType": "CREDIT CARD",
                  "maskedAccountNumber": "XXXX4455",
                  "periodStart": "2026-11-01",
                  "periodEnd": "2026-11-30",
                  "openingBalance": "500.00",
                  "closingBalance": "999.00",
                  "lines": [
                    { "postingDate": "2026-11-10", "amount": "250.00", "direction": "D", "description": "UPI/P2M/123456789012/STORE/note/AXIS BANK", "page": 1, "rowOnPage": 1 }
                  ]
                }
                """,
            failedCheck: "closing_balance",
            failedDetail: "closing_balance at document: expected 750.00, found 999.00",
            CancellationToken.None);

        created.State.ShouldBe(ExtractionReviewStates.Open);
        created.SourcePages.Count.ShouldBe(1);
        created.SourcePages[0].Lines.ShouldContain(static l => l.Contains("Card XXXX4455", StringComparison.Ordinal));

        // Document stays rejected with zero ledger postings while review is open,
        // and diagnostics returns extracted JSON + visual source pages sent for parsing.
        var rejectedDoc = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{docId}");
        rejectedDoc!.Status.ShouldBe(DocumentStatuses.Rejected);
        rejectedDoc.RejectCode.ShouldBe("extraction_review_required");

        var diagnostics = await harness.Client.GetFromJsonAsync<DocumentParseDiagnosticsDto>($"/api/documents/{docId}/diagnostics");
        diagnostics.ShouldNotBeNull();
        diagnostics.DocumentId.ShouldBe(docId);
        diagnostics.ExtractionReviewId.ShouldBe(created.Id);
        diagnostics.FailedCheck.ShouldBe("closing_balance");
        diagnostics.ExtractedJson.ShouldNotBeNullOrWhiteSpace();
        diagnostics.SourcePages.Count.ShouldBe(1);
        diagnostics.SourcePages[0].Lines.ShouldContain(static l => l.Contains("Card XXXX4455", StringComparison.Ordinal));

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.Entries.CountAsync(e => e.Origin == EntryOrigins.Derived)).ShouldBe(0);
        }

        // Editing with still-wrong balance leaves review open with updated check detail.
        using (var badEditResp = await harness.Client.PutAsJsonAsync($"/api/extraction-reviews/{created.Id}", new
        {
            extractedJson = """
                {
                  "accountType": "CREDIT CARD",
                  "maskedAccountNumber": "XXXX4455",
                  "periodStart": "2026-11-01",
                  "periodEnd": "2026-11-30",
                  "openingBalance": "500.00",
                  "closingBalance": "888.00",
                  "lines": [
                    { "postingDate": "2026-11-10", "amount": "250.00", "direction": "D", "description": "UPI/P2M/123456789012/STORE/note/AXIS BANK", "page": 1, "rowOnPage": 1 }
                  ]
                }
                """,
        }))
        {
            badEditResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var badDto = await badEditResp.Content.ReadFromJsonAsync<ExtractionReviewDto>();
            badDto!.State.ShouldBe(ExtractionReviewStates.Open);
            badDto.FailedCheck.ShouldBe("closing_balance");
        }

        // Fixing closingBalance to 750.00 passes deterministic check -> marks fixed and stages lines for preview & commit.
        using (var fixResp = await harness.Client.PutAsJsonAsync($"/api/extraction-reviews/{created.Id}", new
        {
            extractedJson = """
                {
                  "accountType": "CREDIT CARD",
                  "maskedAccountNumber": "XXXX4455",
                  "periodStart": "2026-11-01",
                  "periodEnd": "2026-11-30",
                  "openingBalance": "500.00",
                  "closingBalance": "750.00",
                  "lines": [
                    { "postingDate": "2026-11-10", "amount": "250.00", "direction": "D", "description": "UPI/P2M/123456789012/STORE/note/AXIS BANK", "page": 1, "rowOnPage": 1 }
                  ]
                }
                """,
        }))
        {
            fixResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var fixedDto = await fixResp.Content.ReadFromJsonAsync<ExtractionReviewDto>();
            fixedDto!.State.ShouldBe(ExtractionReviewStates.Fixed);
            fixedDto.FailedCheck.ShouldBeNull();
        }

        var preview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{docId}/preview");
        preview.ShouldNotBeNull();
        preview.AccountId.ShouldBe(cardAccountId);
        preview.TotalLines.ShouldBe(1);

        using (var commitResp = await harness.Client.PostAsJsonAsync($"/api/documents/{docId}/commit", new { accountId = cardAccountId, sectionIndex = 0 }))
        {
            commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var checklist = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-11/checklist");
        var cardChecklist = checklist!.Accounts.Single(a => a.AccountId == cardAccountId);
        cardChecklist.LedgerBalance.ShouldBe("-750.00");
        cardChecklist.StatementClosingBalance.ShouldBe("-750.00");
        cardChecklist.BalancesMatch.ShouldBe(true);

        // Create and discard a second review -> transitions to discarded and blocks edits (409).
        int doc2Id;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var doc2 = new SourceDocumentEntity
            {
                Sha256 = SHA256.HashData("second-card-pdf"u8),
                DocType = DocTypes.SbiCard,
                OriginalFilename = "sbi-card-discard.pdf",
                SizeBytes = 64,
                Status = DocumentStatuses.Parsing,
                ReceivedAt = clock.GetUtcNow(),
                CreatedAt = clock.GetUtcNow(),
                UpdatedAt = clock.GetUtcNow(),
            };
            db.SourceDocuments.Add(doc2);
            await db.SaveChangesAsync();
            doc2Id = doc2.Id;
        }

        var review2 = await reviewService.CreateOpenReviewAsync(
            doc2Id,
            llmCallId: null,
            extractedJson: "{}",
            failedCheck: "opening_balance",
            failedDetail: "opening_balance at document: invalid",
            CancellationToken.None);

        using (var discardResp = await harness.Client.PostAsync($"/api/extraction-reviews/{review2.Id}/discard", content: null))
        {
            discardResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var discarded = await discardResp.Content.ReadFromJsonAsync<ExtractionReviewDto>();
            discarded!.State.ShouldBe(ExtractionReviewStates.Discarded);
        }

        using (var editAfterDiscard = await harness.Client.PutAsJsonAsync($"/api/extraction-reviews/{review2.Id}", new { extractedJson = "{}" }))
        {
            editAfterDiscard.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            using var errDoc = JsonDocument.Parse(await editAfterDiscard.Content.ReadAsStringAsync());
            errDoc.RootElement.GetProperty("code").GetString().ShouldBe("conflict");
        }

        LogScan.AssertClean(harness.LogSink, ["STORE", "axis-card-nov.pdf", "sbi-card-discard.pdf"]);
    }

    private static byte[] BuildSyntheticCardPdf(
        string accountLine,
        string periodLine,
        string prevBalance,
        string spendLine,
        string totalDue)
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText(accountLine, 10, new PdfPoint(20, 760), font);
        p1.AddText(periodLine, 10, new PdfPoint(20, 740), font);
        p1.AddText($"Previous Balance: {prevBalance}", 10, new PdfPoint(20, 720), font);
        p1.AddText($"10-11-2026 PURCHASE {spendLine}", 10, new PdfPoint(20, 700), font);
        p1.AddText($"Total Amount Due: {totalDue}", 10, new PdfPoint(20, 680), font);
        return builder.Build();
    }
}
