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

public sealed class MonthsSessionsAndManualEntriesTests
{
    [Fact]
    public async Task Month_close_requires_coverage_or_exemption_ends_session_and_late_import_reopens_month()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var sbiId = await CreateAccountAsync(harness.Client, "SBI Close", AccountKinds.Savings, Institutions.Sbi, "7750");
        var cardId = await CreateAccountAsync(harness.Client, "Dormant Card", AccountKinds.CreditCard, Institutions.Axis, "8850");

        // Uploading first file auto-starts an import session!
        var novSbiPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7750",
            opening: 10000.00m,
            rows:
            [
                ("10-11-26", "UPI/DR/700000000001/MART/SBIN/mart@oksbi/Food", "-", 0m, 500.00m, 9500.00m),
            ],
            closingDate: "30-11-26",
            closing: 9500.00m);

        var doc1Id = await UploadParseAndCommitAsync(harness, novSbiPdf, "sbi-nov.pdf", sbiId);
        doc1Id.ShouldBeGreaterThan(0);

        var sessions = await harness.Client.GetFromJsonAsync<List<ImportSessionDto>>("/api/import-sessions");
        sessions.ShouldNotBeNull();
        sessions.Count.ShouldBe(1);
        sessions[0].EndedAt.ShouldBeNull();
        sessions[0].DocumentsCount.ShouldBe(1);

        // Starting another session while one is open returns 409 conflict.
        (await harness.Client.PostAsJsonAsync("/api/import-sessions", new { targetMonth = "2026-11" }))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Closing 2026-11 fails with 409 month_not_covered because Dormant Card has no statement yet.
        var failClose = await harness.Client.PostAsync("/api/months/2026-11/close", content: null);
        failClose.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using (var errDoc = JsonDocument.Parse(await failClose.Content.ReadAsStringAsync()))
        {
            errDoc.RootElement.GetProperty("code").GetString().ShouldBe("month_not_covered");
        }

        // Exempt Dormant Card for 2026-11 -> checklist canClose becomes true, balancesMatch=true on SBI.
        var exemptResp = await harness.Client.PostAsJsonAsync(
            "/api/months/2026-11/exemptions",
            new { accountId = cardId, reason = "No statement this cycle" });
        exemptResp.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var checklist = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-11/checklist");
        checklist.ShouldNotBeNull();
        checklist.CanClose.ShouldBeTrue();
        var sbiCheck = checklist.Accounts.Single(a => a.AccountId == sbiId);
        sbiCheck.Status.ShouldBe("covered");
        sbiCheck.BalancesMatch.ShouldBe(true);
        checklist.Accounts.Single(a => a.AccountId == cardId).Status.ShouldBe("exempt");

        // Advance clock by 12 minutes, close month -> closes month & ends open import session!
        clock.Advance(TimeSpan.FromMinutes(12));
        var closeResp = await harness.Client.PostAsync("/api/months/2026-11/close", content: null);
        closeResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var closedState = await closeResp.Content.ReadFromJsonAsync<MonthStateDto>();
        closedState!.State.ShouldBe(MonthCloseStates.Closed);

        var sessionsAfterClose = await harness.Client.GetFromJsonAsync<List<ImportSessionDto>>("/api/import-sessions");
        sessionsAfterClose![0].EndedAt.ShouldNotBeNull();
        sessionsAfterClose[0].DurationMinutes.ShouldBe(12d);

        // Late import into 2026-11: preview shows overlapsClosedMonth="2026-11", commit marks changed_after_close!
        var lateCardPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX8850",
            opening: 0.00m,
            rows:
            [
                ("28-11-26", "UPI/DR/700000000002/BOOK/SBIN/book@oksbi/Book", "-", 0m, 300.00m, -300.00m),
            ],
            closingDate: "30-11-26",
            closing: -300.00m);

        var lateDocId = await UploadAndParseAsync(harness, lateCardPdf, "late-card.pdf");
        var preview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{lateDocId}/preview");
        preview!.OverlapsClosedMonth.ShouldBe("2026-11");

        var commitLate = await harness.Client.PostAsJsonAsync($"/api/documents/{lateDocId}/commit", new { accountId = cardId });
        commitLate.StatusCode.ShouldBe(HttpStatusCode.OK);
        var commitResult = await commitLate.Content.ReadFromJsonAsync<ImportResultDto>();
        commitResult!.ReopenedMonths.ShouldBe(["2026-11"]);

        var months = await harness.Client.GetFromJsonAsync<List<MonthStateDto>>("/api/months");
        months!.Single(m => m.YearMonth == "2026-11").State.ShouldBe(MonthCloseStates.ChangedAfterClose);

        // Manual entry (S3-09): unbalanced fails with unbalanced_entry, balanced adjustment + reversal succeed!
        var badManual = await harness.Client.PostAsJsonAsync("/api/entries", new
        {
            entryDate = "2026-12-05",
            kind = "adjustment",
            description = "Unbalanced test",
            postings = new object[]
            {
                new { accountId = sbiId, amount = "-100.00" },
                new { categoryId = 11, amount = "90.00" },
            },
        });
        badManual.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using (var badManualDoc = JsonDocument.Parse(await badManual.Content.ReadAsStringAsync()))
        {
            badManualDoc.RootElement.GetProperty("code").GetString().ShouldBe("unbalanced_entry");
        }

        var goodManual = await harness.Client.PostAsJsonAsync("/api/entries", new
        {
            entryDate = "2026-12-05",
            kind = "adjustment",
            description = "Cash adjustment",
            postings = new object[]
            {
                new { accountId = sbiId, amount = "-100.00" },
                new { categoryId = 11, amount = "100.00", bucket = "need" },
            },
        });
        goodManual.StatusCode.ShouldBe(HttpStatusCode.Created);
        var manualEntry = await goodManual.Content.ReadFromJsonAsync<EntryDto>();
        manualEntry!.Origin.ShouldBe(EntryOrigins.Manual);

        var reversalResp = await harness.Client.PostAsJsonAsync("/api/entries", new
        {
            entryDate = "2026-12-06",
            kind = "adjustment",
            description = "Reverse adjustment",
            reversesEntryId = manualEntry.Id,
            postings = new object[]
            {
                new { accountId = sbiId, amount = "100.00" },
                new { categoryId = 11, amount = "-100.00", bucket = "need" },
            },
        });
        reversalResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var reversal = await reversalResp.Content.ReadFromJsonAsync<EntryDto>();
        reversal!.ReversesEntryId.ShouldBe(manualEntry.Id);

        await using (var db = dbOwner.CreateContext())
        {
            var actions = await db.AuditLog.AsNoTracking().Select(static a => a.Action).ToListAsync();
            actions.ShouldContain("month.close");
            actions.ShouldContain("month.reopen");
            actions.ShouldContain("coverage.exempt");
            actions.ShouldContain("entry.manual_created");
        }

        LogScan.AssertClean(harness.LogSink, ["MART", "BOOK", "Cash adjustment"]);
    }

    [Fact]
    public async Task List_entries_supports_search_origin_sorting_and_pagination()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var sbiId = await CreateAccountAsync(harness.Client, "SBI Search", AccountKinds.Savings, Institutions.Sbi, "7761");

        var novPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7761",
            opening: 10000.00m,
            rows:
            [
                ("10-11-26", "UPI/DR/700000000010/COFFEE/SBIN/coffee@oksbi/Cafe", "-", 0m, 250.00m, 9750.00m),
            ],
            closingDate: "30-11-26",
            closing: 9750.00m);
        await UploadParseAndCommitAsync(harness, novPdf, "sbi-nov-search.pdf", sbiId);

        var categories = (await harness.Client.GetFromJsonAsync<List<CategoryDto>>("/api/categories"))!;
        var expenseCat = categories.First(c => c.Kind == CategoryKinds.Expense && !c.IsSystem);
        var incomeCat = categories.First(c => c.Kind == CategoryKinds.Income && !c.IsSystem);

        var manualA = await harness.Client.PostAsJsonAsync("/api/entries", new
        {
            entryDate = "2026-11-15",
            kind = EntryKinds.Spend,
            description = "Market produce",
            postings = new object[]
            {
                new { accountId = sbiId, amount = "-1200.00", memo = "Weekly veggie basket" },
                new { categoryId = expenseCat.Id, amount = "1200.00" },
            },
        });
        manualA.StatusCode.ShouldBe(HttpStatusCode.Created);

        var manualB = await harness.Client.PostAsJsonAsync("/api/entries", new
        {
            entryDate = "2026-11-20",
            kind = EntryKinds.Income,
            description = "Cash refund note",
            postings = new object[]
            {
                new { accountId = sbiId, amount = "100.00", memo = "Counter return" },
                new { categoryId = incomeCat.Id, amount = "-100.00" },
            },
        });
        manualB.StatusCode.ShouldBe(HttpStatusCode.Created);

        // Search matches description and posting memo without leaking terms into logs.
        var byMemo = await harness.Client.GetFromJsonAsync<EntriesPagedResultDto>(
            "/api/entries?from=2026-11-01&search=veggie%20basket");
        byMemo.ShouldNotBeNull();
        byMemo.TotalCount.ShouldBe(1);
        byMemo.Items.Count.ShouldBe(1);
        byMemo.Items[0].Description.ShouldBe("Market produce");

        var byDesc = await harness.Client.GetFromJsonAsync<EntriesPagedResultDto>(
            "/api/entries?from=2026-11-01&search=coffee");
        byDesc.ShouldNotBeNull();
        byDesc.TotalCount.ShouldBe(1);
        byDesc.Items[0].Origin.ShouldBe(EntryOrigins.Derived);

        // Origin filtering separates derived statement entries from manual entries.
        var manualOnly = await harness.Client.GetFromJsonAsync<EntriesPagedResultDto>(
            "/api/entries?from=2026-11-01&origin=manual");
        manualOnly.ShouldNotBeNull();
        manualOnly.TotalCount.ShouldBe(2);
        manualOnly.Items.Select(static e => e.Origin).ShouldAllBe(static o => o == EntryOrigins.Manual);

        var derivedOnly = await harness.Client.GetFromJsonAsync<EntriesPagedResultDto>(
            "/api/entries?from=2026-11-01&origin=derived");
        derivedOnly.ShouldNotBeNull();
        derivedOnly.TotalCount.ShouldBe(1);
        derivedOnly.Items[0].Origin.ShouldBe(EntryOrigins.Derived);

        // Amount sorting + 1-based page pagination returns totalCount, page, pageSize, and nextCursor.
        var page1 = await harness.Client.GetFromJsonAsync<EntriesPagedResultDto>(
            "/api/entries?from=2026-11-01&sortBy=amount&sortDir=desc&page=1&limit=2");
        page1.ShouldNotBeNull();
        page1.TotalCount.ShouldBe(3);
        page1.Page.ShouldBe(1);
        page1.PageSize.ShouldBe(2);
        page1.NextCursor.ShouldNotBeNullOrWhiteSpace();
        page1.Items.Select(static e => e.Description).ToArray().ShouldBe(
        [
            "Market produce",
            "UPI/DR/700000000010/COFFEE/SBIN/coffee@oksbi/Cafe-",
        ]);

        var page2 = await harness.Client.GetFromJsonAsync<EntriesPagedResultDto>(
            "/api/entries?from=2026-11-01&sortBy=amount&sortDir=desc&page=2&limit=2");
        page2.ShouldNotBeNull();
        page2.TotalCount.ShouldBe(3);
        page2.Page.ShouldBe(2);
        page2.NextCursor.ShouldBeNull();
        page2.Items.Select(static e => e.Description).ToArray().ShouldBe(["Cash refund note"]);

        // Description ascending sort works deterministically.
        var byDescSort = await harness.Client.GetFromJsonAsync<EntriesPagedResultDto>(
            "/api/entries?from=2026-11-01&sortBy=description&sortDir=asc");
        byDescSort.ShouldNotBeNull();
        byDescSort.Items.Select(static e => e.Description).ToArray().ShouldBe(
        [
            "Cash refund note",
            "Market produce",
            "UPI/DR/700000000010/COFFEE/SBIN/coffee@oksbi/Cafe-",
        ]);

        // Validation guards reject bad origin, sortBy, or page < 1 with 400.
        (await harness.Client.GetAsync("/api/entries?origin=imported")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await harness.Client.GetAsync("/api/entries?sortBy=invalid")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await harness.Client.GetAsync("/api/entries?page=0")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        LogScan.AssertClean(
            harness.LogSink,
            ["COFFEE", "Market produce", "Weekly veggie basket", "Cash refund note", "Counter return"]);
    }

    [Fact]
    public async Task List_months_ignores_2023_opening_balances_and_non_spending_account_periods()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        // Spending account created with an earlier 2023 opening date & balance.
        int sbiId;
        using (var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "Legacy Opening Savings",
            institution = Institutions.Sbi,
            maskedIdentifier = "9012",
            currency = "INR",
            openingDate = "2023-03-01",
            openingBalance = "25000.00",
        }))
        {
            resp.StatusCode.ShouldBe(HttpStatusCode.Created);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            sbiId = doc.RootElement.GetProperty("id").GetInt32();
        }

        // Non-spending US broker account with 2023 opening date + multi-year statement period from 2023.
        int brokerId;
        using (var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.UsBroker,
            name = "US Broker Legacy",
            institution = Institutions.Indmoney,
            currency = "USD",
            openingDate = "2023-04-01",
            openingBalance = "0.00",
        }))
        {
            resp.StatusCode.ShouldBe(HttpStatusCode.Created);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            brokerId = doc.RootElement.GetProperty("id").GetInt32();
        }

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var now = clock.GetUtcNow();
            var doc = new SourceDocumentEntity
            {
                Sha256 = new byte[32],
                DocType = DocTypes.IndmoneyWallet,
                AccountId = brokerId,
                OriginalFilename = "us-wallet.xlsx",
                SizeBytes = 1024,
                Status = DocumentStatuses.Committed,
                ReceivedAt = now,
                CommittedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.SourceDocuments.Add(doc);
            await db.SaveChangesAsync();

            db.StatementPeriods.Add(new StatementPeriodEntity
            {
                AccountId = brokerId,
                DocumentId = doc.Id,
                PeriodStart = new DateOnly(2023, 6, 1),
                PeriodEnd = new DateOnly(2026, 11, 30),
                OpeningBalance = 0m,
                ClosingBalance = 5000m,
                CreatedAt = now,
            });

            var feeCatId = await db.Categories
                .Where(static c => c.Kind == CategoryKinds.Expense)
                .Select(static c => c.Id)
                .FirstAsync();

            var nonSpendingEntry = new EntryEntity
            {
                EntryDate = new DateOnly(2023, 7, 15),
                Kind = EntryKinds.Spend,
                Origin = EntryOrigins.Manual,
                Description = "Historical broker wire fee",
                Posted = false,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Entries.Add(nonSpendingEntry);
            await db.SaveChangesAsync();

            db.Postings.AddRange(
                new PostingEntity { EntryId = nonSpendingEntry.Id, AccountId = brokerId, Amount = -500m, CreatedAt = now },
                new PostingEntity { EntryId = nonSpendingEntry.Id, CategoryId = feeCatId, Amount = 500m, CreatedAt = now });
            await db.SaveChangesAsync();

            nonSpendingEntry.Posted = true;
            nonSpendingEntry.PostedAt = now;
            await db.SaveChangesAsync();
        }

        // Only Oct-Nov 2026 spending statement imported.
        var octNovSbiPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX9012",
            opening: 25000.00m,
            rows:
            [
                ("28-10-26", "UPI/DR/700000000091/MART/SBIN/mart@oksbi/Food", "-", 0m, 400.00m, 24600.00m),
                ("05-11-26", "UPI/DR/700000000092/CAFE/SBIN/cafe@oksbi/Cafe", "-", 0m, 100.00m, 24500.00m),
            ],
            closingDate: "30-11-26",
            closing: 24500.00m);

        await UploadParseAndCommitAsync(harness, octNovSbiPdf, "sbi-oct-nov.pdf", sbiId);

        var months = await harness.Client.GetFromJsonAsync<List<MonthStateDto>>("/api/months");
        months.ShouldNotBeNull();
        months.Select(static m => m.YearMonth).ToArray().ShouldBe(["2026-12", "2026-11", "2026-10"]);
    }

    private static async Task<int> CreateAccountAsync(
        HttpClient client,
        string name,
        string kind,
        string institution,
        string maskedIdentifier)
    {
        var response = await client.PostAsJsonAsync("/api/accounts", new
        {
            kind,
            name,
            institution,
            maskedIdentifier,
            currency = "INR",
            openingDate = "2026-10-01",
            openingBalance = kind == AccountKinds.CreditCard ? "0.00" : "10000.00",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetInt32();
    }

    private static async Task<int> UploadAndParseAsync(
        ApiTestHostHarness harness,
        byte[] pdfBytes,
        string fileName)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(pdfBytes), "files", fileName);
        var upload = await harness.Client.PostAsync("/api/documents", form);
        upload.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var uploadDoc = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var documentId = uploadDoc.RootElement[0].GetProperty("documentId").GetInt32();

        var runner = harness.Services.GetRequiredService<JobRunner>();
        while (await runner.ProcessNextPendingJobAsync())
        {
        }

        return documentId;
    }

    private static async Task<int> UploadParseAndCommitAsync(
        ApiTestHostHarness harness,
        byte[] pdfBytes,
        string fileName,
        int accountId)
    {
        var documentId = await UploadAndParseAsync(harness, pdfBytes, fileName);
        var commit = await harness.Client.PostAsJsonAsync($"/api/documents/{documentId}/commit", new { accountId });
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        return documentId;
    }
}
