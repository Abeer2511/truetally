using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Documents;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Api.Tests.Documents;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Jobs;

namespace TrueTally.Api.Tests.Ledger;

public sealed class LineLabelAndDeriverTests
{
    [Fact]
    public async Task Relabelling_re_derives_only_affected_entries_and_labels_survive_undo_and_reimport()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var accountId = await CreateAccountAsync(harness.Client, "SBI Savings", AccountKinds.Savings, Institutions.Sbi, "7710");
        var lentAccountId = await CreateAccountAsync(harness.Client, "Friend Split", AccountKinds.MoneyLent, Institutions.Self, null);

        var pdfBytes = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7710",
            opening: 5000.00m,
            rows:
            [
                ("01-11-26", "UPI/DR/100000000001/FRESH/SBIN/fresh@oksbi/Veg", "-", 0m, 400.00m, 4600.00m),
                ("02-11-26", "UPI/DR/100000000002/CAFE/SBIN/cafe@oksbi/Lunch", "-", 0m, 1000.00m, 3600.00m),
                ("03-11-26", "CREDIT INTEREST", "-", 250.00m, 0m, 3850.00m),
            ],
            closingDate: "30-11-26",
            closing: 3850.00m);

        var docId = await UploadParseAndCommitAsync(harness, pdfBytes, "sbi-nov.pdf", accountId);

        var linesResponse = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={accountId}");
        linesResponse.ShouldNotBeNull();
        linesResponse.Items.Count.ShouldBe(3);

        // Ordered newest first (03-11, 02-11, 01-11).
        var creditLine = linesResponse.Items[0];
        var cafeLine = linesResponse.Items[1];
        var freshLine = linesResponse.Items[2];

        var initialFreshEntryId = freshLine.EntryId!.Value;
        var initialCafeEntryId = cafeLine.EntryId!.Value;
        var initialCreditEntryId = creditLine.EntryId!.Value;

        // Label ONLY freshLine: must replace ONLY initialFreshEntryId.
        var setFreshResponse = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{accountId}/{freshLine.LineKey}/label",
            new { entryKind = "spend", categoryId = 11, bucket = "want", note = "Organic greens" });
        setFreshResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updatedFresh = await setFreshResponse.Content.ReadFromJsonAsync<LineDto>();
        updatedFresh.ShouldNotBeNull();
        updatedFresh.LabelSource.ShouldBe("manual");
        updatedFresh.EntryKind.ShouldBe(EntryKinds.Spend);
        updatedFresh.CategoryId.ShouldBe(11);
        updatedFresh.Bucket.ShouldBe(Buckets.Want);
        updatedFresh.EntryId.ShouldNotBeNull();
        updatedFresh.EntryId!.Value.ShouldNotBe(initialFreshEntryId);

        // Unrelated lines keep their exact derived entry IDs.
        var afterSingleLines = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={accountId}");
        afterSingleLines!.Items.Single(l => l.LineKey == cafeLine.LineKey).EntryId.ShouldBe(initialCafeEntryId);
        afterSingleLines.Items.Single(l => l.LineKey == creditLine.LineKey).EntryId.ShouldBe(initialCreditEntryId);

        // Old derived entry was removed and postings across the whole ledger still sum to zero.
        (await harness.Client.GetAsync($"/api/entries/{initialFreshEntryId}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var fetchedFreshEntry = await harness.Client.GetFromJsonAsync<EntryDto>($"/api/entries/{updatedFresh.EntryId.Value}");
        fetchedFreshEntry.ShouldNotBeNull();
        fetchedFreshEntry.Source.ShouldBe(new LineRefDto(accountId, freshLine.LineKey));
        fetchedFreshEntry.Postings.Sum(static p => decimal.Parse(p.Amount, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(0.00m);

        // Bad splits return 400 with code splits_do_not_sum.
        var badSplitsResponse = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{accountId}/{cafeLine.LineKey}/label",
            new
            {
                entryKind = "spend",
                splits = new object[]
                {
                    new { categoryId = 22, amount = "400.00", bucket = "want" },
                    new { accountId = lentAccountId, amount = "500.00" },
                },
            });
        badSplitsResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var badDoc = JsonDocument.Parse(await badSplitsResponse.Content.ReadAsStringAsync()))
        {
            badDoc.RootElement.GetProperty("code").GetString().ShouldBe("splits_do_not_sum");
        }

        // Valid splits (600 Dining out + 400 MoneyLent = 1000.00) succeed and sum to zero.
        var goodSplitsResponse = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{accountId}/{cafeLine.LineKey}/label",
            new
            {
                entryKind = "spend",
                splits = new object[]
                {
                    new { categoryId = 22, amount = "600.00", bucket = "want" },
                    new { accountId = lentAccountId, amount = "400.00" },
                },
            });
        goodSplitsResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updatedCafe = await goodSplitsResponse.Content.ReadFromJsonAsync<LineDto>();
        updatedCafe!.Splits.Count.ShouldBe(2);
        var splitEntry = await harness.Client.GetFromJsonAsync<EntryDto>($"/api/entries/{updatedCafe.EntryId!.Value}");
        splitEntry!.Postings.Count.ShouldBe(3);
        splitEntry.Postings.Sum(static p => decimal.Parse(p.Amount, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(0.00m);

        // Undo the import and immediately re-import: saved manual labels must survive and re-derive!
        var undoResponse = await harness.Client.PostAsync($"/api/documents/{docId}/undo", content: null);
        undoResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        var recommitResponse = await harness.Client.PostAsJsonAsync($"/api/documents/{docId}/commit", new { accountId });
        recommitResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        var reimportedLines = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={accountId}");
        reimportedLines!.Items.Single(l => l.LineKey == freshLine.LineKey).CategoryId.ShouldBe(11);
        reimportedLines.Items.Single(l => l.LineKey == freshLine.LineKey).EntryKind.ShouldBe(EntryKinds.Spend);
        reimportedLines.Items.Single(l => l.LineKey == cafeLine.LineKey).Splits.Count.ShouldBe(2);
        reimportedLines.Items.Single(l => l.LineKey == cafeLine.LineKey).EntryKind.ShouldBe(EntryKinds.Spend);
        reimportedLines.Items.Single(l => l.LineKey == creditLine.LineKey).EntryKind.ShouldBe(EntryKinds.Unclassified);

        // Bulk label remaining credit line and fresh line, then clear fresh line label.
        var bulkResponse = await harness.Client.PostAsJsonAsync(
            "/api/labels/bulk",
            new
            {
                lines = new[]
                {
                    new { accountId, lineKey = creditLine.LineKey },
                },
                label = new { entryKind = "income", categoryId = 4 },
            });
        bulkResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await bulkResponse.Content.ReadFromJsonAsync<BulkLabelResultDto>())!.Updated.ShouldBe(1);

        var clearResponse = await harness.Client.DeleteAsync($"/api/lines/{accountId}/{freshLine.LineKey}/label");
        clearResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var clearedFresh = await clearResponse.Content.ReadFromJsonAsync<LineDto>();
        clearedFresh!.LabelSource.ShouldBe("none");
        clearedFresh.EntryKind.ShouldBe(EntryKinds.Unclassified);

        // Verify filter queries & audit log entries in DB.
        var unlabelledOnly = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={accountId}&labelState=unlabelled");
        unlabelledOnly!.Items.Select(static l => l.LineKey).ShouldBe([freshLine.LineKey]);

        var manualOnly = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={accountId}&labelState=manual");
        manualOnly!.Items.Count.ShouldBe(2);

        await using (var db = dbOwner.CreateContext())
        {
            var actions = await db.AuditLog.AsNoTracking().Select(static a => a.Action).ToListAsync();
            actions.ShouldContain("label.set");
            actions.ShouldContain("label.clear");
            actions.ShouldContain("entry.replace");

            var allPostingsSum = await db.Postings.AsNoTracking().SumAsync(static p => p.Amount);
            allPostingsSum.ShouldBe(0.00m);
        }

        LogScan.AssertClean(harness.LogSink, ["Organic greens", "FRESH", "CAFE"]);
    }

    [Fact]
    public async Task Validation_errors_return_plain_english_guidance_without_technical_jargon()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var accountId = await CreateAccountAsync(harness.Client, "Axis Savings", AccountKinds.Savings, Institutions.Axis, "3811");

        var pdfBytes = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX3811",
            opening: 5000.00m,
            rows:
            [
                ("01-11-26", "UPI/DR/100000000001/FRESH/SBIN/fresh@oksbi/Veg", "-", 0m, 400.00m, 4600.00m),
                ("03-11-26", "CREDIT INTEREST", "-", 250.00m, 0m, 4850.00m),
            ],
            closingDate: "30-11-26",
            closing: 4850.00m);

        await UploadParseAndCommitAsync(harness, pdfBytes, "axis-nov.pdf", accountId);

        var linesResponse = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={accountId}");
        linesResponse.ShouldNotBeNull();
        var creditLine = linesResponse.Items.Single(l => l.Direction == LineDirections.Credit);
        var debitLine = linesResponse.Items.Single(l => l.Direction == LineDirections.Debit);

        // Credit line marked as Spend (expense category) -> plain English message, no 'direction C' jargon.
        var creditAsSpend = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{accountId}/{creditLine.LineKey}/label",
            new { entryKind = "spend", categoryId = 21 });
        creditAsSpend.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var doc = JsonDocument.Parse(await creditAsSpend.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("code").GetString().ShouldBe("validation_failed");
            var detail = doc.RootElement.GetProperty("detail").GetString()!;
            detail.ShouldContain("Money coming in (credit) cannot be labelled as Spend");
            detail.ShouldNotContain("direction 'C'");
        }

        // Debit line marked as Income -> plain English message.
        var debitAsIncome = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{accountId}/{debitLine.LineKey}/label",
            new { entryKind = "income", categoryId = 4 });
        debitAsIncome.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var doc = JsonDocument.Parse(await debitAsIncome.Content.ReadAsStringAsync()))
        {
            var detail = doc.RootElement.GetProperty("detail").GetString()!;
            detail.ShouldContain("Money going out (debit) cannot be labelled as Income");
            detail.ShouldNotContain("direction 'D'");
        }

        // Manual entry with reversed signs -> plain English guidance instead of EntryBuilder jargon.
        var badSignManual = await harness.Client.PostAsJsonAsync(
            "/api/entries",
            new
            {
                entryDate = "2026-11-15",
                kind = "income",
                description = "Wrong sign",
                postings = new object[]
                {
                    new { accountId, amount = "-100.00" },
                    new { categoryId = 4, amount = "100.00" },
                },
            });
        badSignManual.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var doc = JsonDocument.Parse(await badSignManual.Content.ReadAsStringAsync()))
        {
            var detail = doc.RootElement.GetProperty("detail").GetString()!;
            detail.ShouldContain("money coming in");
        }

        // Counterparty default category mismatch -> plain English.
        var badCp = await harness.Client.PostAsJsonAsync(
            "/api/counterparties",
            new
            {
                displayName = "Test Merchant",
                kind = "merchant",
                defaultEntryKind = "spend",
                defaultCategoryId = 4, // Income category
            });
        badCp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var doc = JsonDocument.Parse(await badCp.Content.ReadAsStringAsync()))
        {
            var detail = doc.RootElement.GetProperty("detail").GetString()!;
            detail.ShouldContain("Spend rules need an expense or tax default category");
            detail.ShouldNotContain("defaultCategoryId");
        }

        LogScan.AssertClean(harness.LogSink, ["FRESH"]);
    }

    [Fact]
    public async Task Bulk_label_supports_target_account_across_different_amounts_and_returns_updated_lines()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var savingsId = await CreateAccountAsync(harness.Client, "SBI Savings", AccountKinds.Savings, Institutions.Sbi, "5951");
        var rdCreate = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Rd,
            name = "Axis RD",
            institution = Institutions.Axis,
            maskedIdentifier = "9001",
            currency = "INR",
            openingDate = "2026-10-01",
            maturityDate = "2027-10-01",
            openingBalance = "0.00",
            isSpendingAccount = false,
        });
        rdCreate.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var rdDoc = JsonDocument.Parse(await rdCreate.Content.ReadAsStringAsync());
        var rdId = rdDoc.RootElement.GetProperty("id").GetInt32();

        var pdfBytes = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX5951",
            opening: 10000.00m,
            rows:
            [
                ("05-10-26", "NEFT/RD1/OCT", "R1", 0m, 1000.00m, 9000.00m),
                ("05-11-26", "NEFT/RD2/NOV", "R2", 0m, 2500.00m, 6500.00m),
            ],
            closingDate: "30-11-26",
            closing: 6500.00m);
        await UploadParseAndCommitAsync(harness, pdfBytes, "sbi-rd.pdf", savingsId);

        var linesPage = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={savingsId}");
        linesPage!.Items.Count.ShouldBe(2);
        var lineRefs = linesPage.Items.Select(l => new { accountId = l.AccountId, lineKey = l.LineKey }).ToArray();

        // Validation: wrong entry kind, combined categoryId, and self-account target must fail cleanly.
        var badKind = await harness.Client.PostAsJsonAsync("/api/labels/bulk", new
        {
            lines = lineRefs,
            label = new { entryKind = "spend", targetAccountId = rdId },
        });
        badKind.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var badBoth = await harness.Client.PostAsJsonAsync("/api/labels/bulk", new
        {
            lines = lineRefs,
            label = new { entryKind = "transfer", categoryId = 11, targetAccountId = rdId },
        });
        badBoth.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var selfTarget = await harness.Client.PostAsJsonAsync("/api/labels/bulk", new
        {
            lines = lineRefs,
            label = new { entryKind = "transfer", targetAccountId = savingsId },
        });
        selfTarget.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Valid bulk transfer targeting Axis RD across lines of different amounts (1000.00 and 2500.00).
        var bulkOk = await harness.Client.PostAsJsonAsync("/api/labels/bulk", new
        {
            lines = lineRefs,
            label = new { entryKind = "transfer", targetAccountId = rdId },
        });
        bulkOk.StatusCode.ShouldBe(HttpStatusCode.OK);
        var bulkResult = await bulkOk.Content.ReadFromJsonAsync<BulkLabelResultDto>();
        bulkResult!.Updated.ShouldBe(2);
        bulkResult.Items.Count.ShouldBe(2);
        bulkResult.Items.ShouldAllBe(i =>
            i.EntryKind == EntryKinds.Transfer
            && i.LabelSource == "manual"
            && i.Splits.Count == 1
            && i.Splits[0].AccountId == rdId);
        bulkResult.Items.Select(static i => i.Splits[0].Amount).ShouldBe(["2500.00", "1000.00"], ignoreOrder: true);

        var rdAccount = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{rdId}");
        rdAccount!.Balance.ShouldBe("3500.00");

        LogScan.AssertClean(harness.LogSink, ["NEFT/RD1/OCT", "NEFT/RD2/NOV"]);
    }

    [Fact]
    public async Task List_lines_filters_by_classification_including_splits_and_paginates_by_page_number()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var accountId = await CreateAccountAsync(harness.Client, "SBI Lines Paging", AccountKinds.Savings, Institutions.Sbi, "7712");

        var pdfBytes = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7712",
            opening: 10000.00m,
            rows:
            [
                ("01-11-26", "UPI/DR/2001/STORE1/SBIN/s1@oksbi/Need", "-", 0m, 300.00m, 9700.00m),
                ("02-11-26", "UPI/DR/2002/CAFE2/SBIN/c2@oksbi/Want", "-", 0m, 250.00m, 9450.00m),
                ("03-11-26", "UPI/DR/2003/SPLIT3/SBIN/sp@oksbi/Mixed", "-", 0m, 500.00m, 8950.00m),
                ("04-11-26", "NEFT/CR/2004/DIVIDEND/CORP", "-", 150.00m, 0m, 9100.00m),
                ("05-11-26", "UPI/DR/2005/MYSTERY/SBIN/u@oksbi/Unknown", "-", 0m, 100.00m, 9000.00m),
            ],
            closingDate: "30-11-26",
            closing: 9000.00m);

        await UploadParseAndCommitAsync(harness, pdfBytes, "sbi-paging.pdf", accountId);

        var allLines = (await harness.Client.GetFromJsonAsync<LinesPagedResultDto>($"/api/lines?accountId={accountId}&limit=2&page=1"))!;
        allLines.TotalCount.ShouldBe(5);
        allLines.Page.ShouldBe(1);
        allLines.PageSize.ShouldBe(2);
        allLines.Items.Count.ShouldBe(2);
        allLines.NextCursor.ShouldNotBeNull();

        var page3 = (await harness.Client.GetFromJsonAsync<LinesPagedResultDto>($"/api/lines?accountId={accountId}&limit=2&page=3"))!;
        page3.TotalCount.ShouldBe(5);
        page3.Page.ShouldBe(3);
        page3.Items.Count.ShouldBe(1);
        page3.NextCursor.ShouldBeNull();

        var ordered = (await harness.Client.GetFromJsonAsync<LinesPagedResultDto>($"/api/lines?accountId={accountId}&sortBy=date&sortDir=asc"))!.Items;
        var needLine = ordered[0];
        var wantLine = ordered[1];
        var splitLine = ordered[2];
        var incomeLine = ordered[3];
        var unknownLine = ordered[4];

        // Label Store1 -> Groceries (11, need), Cafe2 -> Dining (23, want), Split3 -> Groceries (need) + Dining (want), Dividend -> income (4).
        (await harness.Client.PutAsJsonAsync($"/api/lines/{accountId}/{needLine.LineKey}/label", new { entryKind = "spend", categoryId = 11, bucket = "need" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await harness.Client.PutAsJsonAsync($"/api/lines/{accountId}/{wantLine.LineKey}/label", new { entryKind = "spend", categoryId = 23, bucket = "want" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await harness.Client.PutAsJsonAsync($"/api/lines/{accountId}/{splitLine.LineKey}/label", new
        {
            entryKind = "spend",
            splits = new object[]
            {
                new { categoryId = 11, amount = "300.00", bucket = "need" },
                new { categoryId = 23, amount = "200.00", bucket = "want" },
            },
        })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await harness.Client.PutAsJsonAsync($"/api/lines/{accountId}/{incomeLine.LineKey}/label", new { entryKind = "income", categoryId = 4 }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var spendOnly = (await harness.Client.GetFromJsonAsync<LinesPagedResultDto>($"/api/lines?accountId={accountId}&entryKind=spend"))!;
        spendOnly.TotalCount.ShouldBe(3);

        var groceriesOrSplit = (await harness.Client.GetFromJsonAsync<LinesPagedResultDto>($"/api/lines?accountId={accountId}&categoryId=11"))!;
        groceriesOrSplit.Items.Select(static l => l.LineKey).ShouldBe([needLine.LineKey, splitLine.LineKey], ignoreOrder: true);

        var wantOrSplit = (await harness.Client.GetFromJsonAsync<LinesPagedResultDto>($"/api/lines?accountId={accountId}&bucket=want"))!;
        wantOrSplit.Items.Select(static l => l.LineKey).ShouldBe([wantLine.LineKey, splitLine.LineKey], ignoreOrder: true);

        var unclassifiedOnly = (await harness.Client.GetFromJsonAsync<LinesPagedResultDto>($"/api/lines?accountId={accountId}&entryKind=unclassified"))!;
        unclassifiedOnly.Items.Select(static l => l.LineKey).ShouldBe([unknownLine.LineKey]);

        var badEntryKind = await harness.Client.GetAsync($"/api/lines?accountId={accountId}&entryKind=bogus");
        badEntryKind.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var badPage = await harness.Client.GetAsync($"/api/lines?accountId={accountId}&page=0");
        badPage.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        LogScan.AssertClean(harness.LogSink, ["STORE1", "CAFE2", "SPLIT3", "DIVIDEND", "MYSTERY"]);
    }

    private static async Task<int> CreateAccountAsync(
        HttpClient client,
        string name,
        string kind,
        string institution,
        string? maskedIdentifier)
    {
        var response = await client.PostAsJsonAsync("/api/accounts", new
        {
            kind,
            name,
            institution,
            maskedIdentifier,
            currency = "INR",
            openingDate = "2026-10-01",
            openingBalance = "5000.00",
            isSpendingAccount = kind == AccountKinds.Savings,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetInt32();
    }

    private static async Task<int> UploadParseAndCommitAsync(
        ApiTestHostHarness harness,
        byte[] pdfBytes,
        string fileName,
        int accountId)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(pdfBytes), "files", fileName);
        var upload = await harness.Client.PostAsync("/api/documents", form);
        upload.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var uploadDoc = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var documentId = uploadDoc.RootElement[0].GetProperty("documentId").GetInt32();

        var runner = harness.Services.GetRequiredService<JobRunner>();
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var commit = await harness.Client.PostAsJsonAsync($"/api/documents/{documentId}/commit", new { accountId });
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        return documentId;
    }
}
