using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Backups;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Jobs;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace TrueTally.Api.Tests.Documents;

public sealed class DocumentEndpointsTests
{
    [Fact]
    public async Task Upload_same_file_twice_skips_duplicate_and_reserves_pre_import_backup_on_commit()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var accountId = await CreateSavingsAccountAsync(harness, "Primary SBI", "5951", "2026-09-01", "1000.00");

        var pdfBytes = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX5951",
            opening: 1000.00m,
            rows:
            [
                ("01-11-26", "UPI/DR/111222333444/ALICE/SBIN/alice@oksbi/Lunch", "-", 0m, 150.00m, 850.00m),
                ("02-11-26", "ACHCr EMP998811 ACME LTD", "-", 500.00m, 0m, 1350.00m),
            ],
            closingDate: "30-11-26",
            closing: 1350.00m);

        // Upload 1 -> queued
        var upload1 = await UploadSingleFileAsync(harness, "sbi-nov-secretname.pdf", pdfBytes);
        upload1.Count.ShouldBe(1);
        upload1[0].Outcome.ShouldBe("queued");
        upload1[0].DocumentId.ShouldNotBeNull();
        upload1[0].JobId.ShouldNotBeNull();

        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var docDto = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{upload1[0].DocumentId}");
        docDto.ShouldNotBeNull();
        docDto.Status.ShouldBe(DocumentStatuses.Parsed);
        docDto.AccountId.ShouldBe(accountId);
        docDto.ParserName.ShouldBe("sbi_statement");
        docDto.ParserVersion.ShouldBe("1.0.0");

        // Upload same file again -> duplicate_file, no extra document/content/job rows created.
        var upload2 = await UploadSingleFileAsync(harness, "sbi-nov-copy.pdf", pdfBytes);
        upload2.Count.ShouldBe(1);
        upload2[0].Outcome.ShouldBe("duplicate_file");
        upload2[0].DocumentId.ShouldBe(upload1[0].DocumentId);

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.SourceDocuments.CountAsync()).ShouldBe(1);
            (await db.SourceDocumentContents.CountAsync()).ShouldBe(1);
            (await db.Jobs.CountAsync(j => j.Kind == JobKinds.ParseDocument)).ShouldBe(1);
        }

        var preview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{upload1[0].DocumentId}/preview");
        preview.ShouldNotBeNull();
        preview.SectionIndex.ShouldBe(0);
        preview.Committed.ShouldBeFalse();
        preview.AccountId.ShouldBe(accountId);
        preview.TotalLines.ShouldBe(2);
        preview.NewLines.ShouldBe(2);
        preview.ExistingLines.ShouldBe(0);
        preview.PossibleDuplicates.ShouldBeEmpty();
        preview.Lines.Count.ShouldBe(2);
        preview.Lines[0].Description.ShouldContain("Lunch");
        preview.Lines[0].RunningBalance.ShouldBe("850.00");
        preview.Lines[1].RunningBalance.ShouldBe("1350.00");
        preview.Checks.ShouldAllBe(c => c.Passed);

        // Commit -> pre_import backup taken first, 2 lines + 2 derived entries created.
        using var commitResp = await harness.Client.PostAsJsonAsync(
            $"/api/documents/{upload1[0].DocumentId}/commit",
            new { });
        commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var commitResult = await commitResp.Content.ReadFromJsonAsync<ImportResultDto>();
        commitResult.ShouldNotBeNull();
        commitResult.Status.ShouldBe(DocumentStatuses.Committed);
        commitResult.LinesAdded.ShouldBe(2);
        commitResult.LinesAlreadyPresent.ShouldBe(0);

        // Preview remains available after commit so re-uploaded/committed files still show extracted lines.
        var committedPreview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{upload1[0].DocumentId}/preview");
        committedPreview.ShouldNotBeNull();
        committedPreview.Committed.ShouldBeTrue();
        committedPreview.TotalLines.ShouldBe(2);
        committedPreview.NewLines.ShouldBe(0);
        committedPreview.ExistingLines.ShouldBe(2);
        committedPreview.Lines.Count.ShouldBe(2);

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.BackupRuns.CountAsync(b => b.Reason == BackupReasons.PreImport && b.Status == BackupStatuses.Done)).ShouldBe(1);
            (await db.StatementLines.CountAsync()).ShouldBe(2);
            (await db.StatementPeriods.CountAsync()).ShouldBe(1);
            (await db.Entries.CountAsync(e => e.Origin == EntryOrigins.Derived && e.Posted)).ShouldBe(2);
        }

        // Verify account balance reflects opening (1000) - 150 + 500 = 1350.00
        var acct = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{accountId}");
        acct.ShouldNotBeNull();
        acct.Balance.ShouldBe("1350.00");
        acct.CoveredTo.ShouldBe("2026-11-30");

        // Double commit returns 409 already_committed
        using var doubleCommit = await harness.Client.PostAsJsonAsync($"/api/documents/{upload1[0].DocumentId}/commit", new { });
        doubleCommit.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Overlapping_statements_imported_in_either_order_yield_identical_ledger_and_preserve_shared_lines_on_undo_and_reimport()
    {
        var pdfEarly = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7788",
            opening: 5000.00m,
            rows:
            [
                ("01-11-26", "UPI/DR/100000000001/SHOP/HDFC/shop@okhdfc/ItemA", "-", 0m, 200.00m, 4800.00m),
                ("10-11-26", "UPI/CR/100000000002/FRIEND/ICIC/friend@okicici/Shared", "-", 300.00m, 0m, 5100.00m),
            ],
            closingDate: "15-11-26",
            closing: 5100.00m);

        var pdfLate = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7788",
            opening: 4800.00m,
            rows:
            [
                ("10-11-26", "UPI/CR/100000000002/FRIEND/ICIC/friend@okicici/Shared", "-", 300.00m, 0m, 5100.00m),
                ("20-11-26", "ACHDr MAN123 UTILITY CO", "-", 0m, 450.00m, 4650.00m),
            ],
            closingDate: "30-11-26",
            closing: 4650.00m);

        var stateOrderAB = await RunOverlappingImportScenarioAsync(firstPdf: pdfEarly, secondPdf: pdfLate, doUndoAndReimport: true);
        var stateOrderBA = await RunOverlappingImportScenarioAsync(firstPdf: pdfLate, secondPdf: pdfEarly, doUndoAndReimport: false);

        stateOrderAB.LineKeys.ShouldBe(stateOrderBA.LineKeys);
        stateOrderAB.FinalBalance.ShouldBe(stateOrderBA.FinalBalance);
        stateOrderAB.FinalBalance.ShouldBe("4650.00");
        stateOrderAB.CoveredTo.ShouldBe("2026-11-30");
        stateOrderBA.CoveredTo.ShouldBe("2026-11-30");
    }

    [Fact]
    public async Task Password_protected_pdf_and_cfb_xlsx_are_refused_without_storing_anything()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var encryptedPdf = BuildMinimalEncryptedPdf();
        var cfbBytes = BuildCfbSignatureBytes();

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(encryptedPdf), "files", "locked.pdf");
        form.Add(new ByteArrayContent(cfbBytes), "files", "locked.xlsx");
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("plain text")), "files", "notes.txt");

        using var response = await harness.Client.PostAsync("/api/documents", form);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        var results = await response.Content.ReadFromJsonAsync<List<UploadResultDto>>();
        results.ShouldNotBeNull();
        results.Count.ShouldBe(3);

        results[0].Outcome.ShouldBe("password_protected");
        results[0].DocumentId.ShouldBeNull();
        results[0].JobId.ShouldBeNull();

        results[1].Outcome.ShouldBe("password_protected");
        results[1].DocumentId.ShouldBeNull();
        results[1].JobId.ShouldBeNull();

        results[2].Outcome.ShouldBe("unsupported");
        results[2].DocumentId.ShouldBeNull();
        results[2].JobId.ShouldBeNull();

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();
        (await db.SourceDocuments.CountAsync()).ShouldBe(0);
        (await db.SourceDocumentContents.CountAsync()).ShouldBe(0);
        (await db.Jobs.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Rejected_balance_check_sets_document_rejected_with_location_and_values()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        // Row 2 has wrong balance (950.00 instead of 850.00)
        var brokenPdf = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX4455",
            opening: 1000.00m,
            rows:
            [
                ("01-11-26", "UPI/DR/111222333444/ALICE/SBIN/alice@oksbi/Lunch", "-", 0m, 50.00m, 950.00m),
                ("02-11-26", "UPI/DR/222333444555/BOB/HDFC/bob@okhdfc/Dinner", "-", 0m, 100.00m, 999.00m),
            ],
            closingDate: "30-11-26",
            closing: 850.00m);

        var upload = await UploadSingleFileAsync(harness, "broken-sbi.pdf", brokenPdf);
        upload[0].Outcome.ShouldBe("queued");

        var docId = upload[0].DocumentId!.Value;
        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var doc = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{docId}");
        doc.ShouldNotBeNull();
        doc.Status.ShouldBe(DocumentStatuses.Rejected);
        doc.RejectCode.ShouldBe("balance_check_failed");
        doc.RejectDetail.ShouldNotBeNull();
        doc.RejectDetail.ShouldContain("running_balance at page 1, row 2");
        doc.RejectDetail.ShouldContain("expected 850.00");
        doc.RejectDetail.ShouldContain("found 999.00");

        using var previewResp = await harness.Client.GetAsync($"/api/documents/{docId}/preview");
        previewResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using var problemJson = JsonDocument.Parse(await previewResp.Content.ReadAsStringAsync());
        problemJson.RootElement.GetProperty("code").GetString().ShouldBe("balance_check_failed");
        problemJson.RootElement.GetProperty("check").GetString().ShouldBe("running_balance");
        problemJson.RootElement.GetProperty("location").GetString().ShouldBe("page 1, row 2");
        problemJson.RootElement.GetProperty("expected").GetString().ShouldBe("850.00");
        problemJson.RootElement.GetProperty("found").GetString().ShouldBe("999.00");

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Possible_duplicate_detection_and_skip_decision_work_across_statements()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var accountId = await CreateSavingsAccountAsync(harness, "Dup Test SBI", "6611", "2026-10-01", "1000.00");

        // Statement 1 commits a 100.00 debit on 10-11-26 with ref 111000111000.
        var s1 = BuildSyntheticSbiPdf(
            "XXXXXXX6611",
            1000.00m,
            [("10-11-26", "UPI/DR/111000111000/CAFE/SBIN/cafe@oksbi/Coffee", "-", 0m, 100.00m, 900.00m)],
            "15-11-26",
            900.00m);

        var u1 = await UploadSingleFileAsync(harness, "s1.pdf", s1);
        var runner = harness.Services.GetRequiredService<JobRunner>();
        await runner.ProcessNextPendingJobAsync();
        (await harness.Client.PostAsJsonAsync($"/api/documents/{u1[0].DocumentId}/commit", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Statement 2 has same amount/direction within ±1 day (11-11-26) with DIFFERENT key/ref -> flagged as possibleDuplicate.
        var s2 = BuildSyntheticSbiPdf(
            "XXXXXXX6611",
            900.00m,
            [
                ("11-11-26", "UPI/DR/999000999000/CAFE/SBIN/cafe@oksbi/Coffee", "-", 0m, 100.00m, 800.00m),
                ("12-11-26", "UPI/DR/888000888000/STORE/HDFC/store@okhdfc/Food", "-", 0m, 50.00m, 750.00m),
            ],
            "30-11-26",
            750.00m);

        var u2 = await UploadSingleFileAsync(harness, "s2.pdf", s2);
        await runner.ProcessNextPendingJobAsync();

        var preview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{u2[0].DocumentId}/preview");
        preview.ShouldNotBeNull();
        preview.PossibleDuplicates.Count.ShouldBe(1);
        preview.PossibleDuplicates[0].LineIndex.ShouldBe(0);
        preview.PossibleDuplicates[0].Matches.Count.ShouldBe(1);
        preview.PossibleDuplicates[0].Matches[0].Reference.ShouldBe("111000111000");

        // Skip lineIndex 0, keep lineIndex 1
        using var commitResp = await harness.Client.PostAsJsonAsync(
            $"/api/documents/{u2[0].DocumentId}/commit",
            new
            {
                accountId,
                duplicateDecisions = new[] { new { lineIndex = 0, decision = "skip" } },
            });
        commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var commitRes = await commitResp.Content.ReadFromJsonAsync<ImportResultDto>();
        commitRes.ShouldNotBeNull();
        commitRes.LinesAdded.ShouldBe(1);
    }

    [Fact]
    public async Task Axis_statement_pdf_uploads_parses_matches_account_commits_and_passes_log_scan()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        using var acctResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "Axis Savings Test",
            institution = Institutions.Axis,
            maskedIdentifier = "7788",
            currency = "INR",
            openingDate = "2026-10-01",
            openingBalance = "5000.00",
            isSpendingAccount = true,
        });
        acctResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var acct = await acctResp.Content.ReadFromJsonAsync<AccountDto>();
        acct.ShouldNotBeNull();

        var pdfBytes = BuildSyntheticAxisPdf(
            "911010012347788",
            "01-11-2026",
            "30-11-2026",
            5000.00m,
            [
                ("05-11-2026", "UPI/P2M/123456789012/GROCER", "150.00", "", "4850.00"),
                ("06-11-2026", "NEFT/AXIC1234567890/EMPLOYER/HDFC BANK", "", "2000.00", "6850.00"),
            ],
            150.00m,
            2000.00m,
            6850.00m);

        var uploaded = await UploadSingleFileAsync(harness, "axis-nov.pdf", pdfBytes);
        uploaded.Count.ShouldBe(1);
        uploaded[0].Outcome.ShouldBe("queued");

        var runner = harness.Services.GetRequiredService<JobRunner>();
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var docDto = await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{uploaded[0].DocumentId}");
        docDto.ShouldNotBeNull();
        docDto.RejectCode.ShouldBeNull(docDto.RejectDetail);
        docDto.Status.ShouldBe(DocumentStatuses.Parsed);
        docDto.DocType.ShouldBe(DocTypes.AxisStatement);
        docDto.ParserName.ShouldBe("axis_statement");
        docDto.ParserVersion.ShouldBe("1.0.0");

        var preview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{uploaded[0].DocumentId}/preview");
        preview.ShouldNotBeNull();
        preview.AccountId.ShouldBe(acct.Id);
        preview.NewLines.ShouldBe(2);

        using var commitResp = await harness.Client.PostAsJsonAsync($"/api/documents/{uploaded[0].DocumentId}/commit", new { });
        commitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var commitRes = await commitResp.Content.ReadFromJsonAsync<ImportResultDto>();
        commitRes.ShouldNotBeNull();
        commitRes.LinesAdded.ShouldBe(2);

        LogScan.AssertClean(harness.LogSink, ["GROCER", "EMPLOYER", "911010012347788"]);
    }

    private static byte[] BuildSyntheticAxisPdf(
        string accountNumber,
        string periodStart,
        string periodEnd,
        decimal openingBalance,
        IReadOnlyList<(string Date, string Particulars, string Debit, string Credit, string Balance)> rows,
        decimal totalDebit,
        decimal totalCredit,
        decimal closingBalance)
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);

        p1.AddText($"Statement of Axis Account No: {accountNumber} for period (From: {periodStart} To: {periodEnd})", 9, new PdfPoint(50, 790), font);
        p1.AddText("Tran", 9, new PdfPoint(39.66, 750), font);
        p1.AddText("Date", 9, new PdfPoint(61.41, 750), font);
        p1.AddText("Chq", 9, new PdfPoint(91.73, 750), font);
        p1.AddText("No", 9, new PdfPoint(110.49, 750), font);
        p1.AddText("Particulars", 9, new PdfPoint(202.78, 750), font);
        p1.AddText("Debit", 9, new PdfPoint(339.30, 750), font);
        p1.AddText("Credit", 9, new PdfPoint(400.06, 750), font);
        p1.AddText("Balance", 9, new PdfPoint(473.14, 750), font);
        p1.AddText("Init.", 9, new PdfPoint(537.80, 750), font);
        p1.AddText("Br", 9, new PdfPoint(540.90, 741), font);

        p1.AddText("OPENING BALANCE", 9, new PdfPoint(132.14, 720), font);
        p1.AddText(openingBalance.ToString("0.00", CultureInfo.InvariantCulture), 9, new PdfPoint(492.60, 720), font);

        var y = 695.0;
        foreach (var r in rows)
        {
            p1.AddText(r.Date, 9, new PdfPoint(38.54, y), font);
            p1.AddText(r.Particulars, 9, new PdfPoint(132.14, y), font);
            if (!string.IsNullOrEmpty(r.Debit))
            {
                p1.AddText(r.Debit, 9, new PdfPoint(354.43, y), font);
            }
            if (!string.IsNullOrEmpty(r.Credit))
            {
                p1.AddText(r.Credit, 9, new PdfPoint(408.19, y), font);
            }
            p1.AddText(r.Balance, 9, new PdfPoint(492.60, y), font);
            p1.AddText("858", 9, new PdfPoint(539.17, y), font);
            y -= 20.0;
        }

        p1.AddText("TRANSACTION TOTAL", 9, new PdfPoint(132.14, y), font);
        p1.AddText(totalDebit.ToString("0.00", CultureInfo.InvariantCulture), 9, new PdfPoint(354.43, y), font);
        p1.AddText(totalCredit.ToString("0.00", CultureInfo.InvariantCulture), 9, new PdfPoint(408.19, y), font);
        y -= 20.0;
        p1.AddText("CLOSING BALANCE", 9, new PdfPoint(132.14, y), font);
        p1.AddText(closingBalance.ToString("0.00", CultureInfo.InvariantCulture), 9, new PdfPoint(492.60, y), font);

        return builder.Build();
    }

    private sealed record OverlapScenarioOutcome(List<string> LineKeys, string FinalBalance, string? CoveredTo);

    private static async Task<OverlapScenarioOutcome> RunOverlappingImportScenarioAsync(
        byte[] firstPdf,
        byte[] secondPdf,
        bool doUndoAndReimport)
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var accountId = await CreateSavingsAccountAsync(harness, "Overlap SBI", "7788", "2026-10-01", "5000.00");
        var runner = harness.Services.GetRequiredService<JobRunner>();

        var u1 = await UploadSingleFileAsync(harness, "part1.pdf", firstPdf);
        await runner.ProcessNextPendingJobAsync();
        (await harness.Client.PostAsJsonAsync($"/api/documents/{u1[0].DocumentId}/commit", new { })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var u2 = await UploadSingleFileAsync(harness, "part2.pdf", secondPdf);
        await runner.ProcessNextPendingJobAsync();
        var commit2 = await harness.Client.PostAsJsonAsync($"/api/documents/{u2[0].DocumentId}/commit", new { });
        commit2.StatusCode.ShouldBe(HttpStatusCode.OK);
        var commit2Res = await commit2.Content.ReadFromJsonAsync<ImportResultDto>();
        commit2Res!.LinesAdded.ShouldBe(1);
        commit2Res.LinesAlreadyPresent.ShouldBe(1);

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        if (doUndoAndReimport)
        {
            // Attach a label to the shared line and verify it survives undo + re-import (D-053).
            string sharedLineKey;
            await using (var db = await dbFactory.CreateDbContextAsync())
            {
                sharedLineKey = await db.StatementLines
                    .AsNoTracking()
                    .Where(l => l.Reference == "100000000002")
                    .Select(static l => l.LineKey)
                    .SingleAsync();

                db.Labels.Add(new LabelEntity
                {
                    AccountId = accountId,
                    LineKey = sharedLineKey,
                    EntryKind = EntryKinds.Transfer,
                    Note = "Keep across undo",
                    DecideLater = false,
                    Source = LabelSources.Manual,
                    CreatedAt = clock.GetUtcNow(),
                    UpdatedAt = clock.GetUtcNow(),
                });
                await db.SaveChangesAsync();
            }

            using var undoResp = await harness.Client.PostAsync($"/api/documents/{u1[0].DocumentId}/undo", content: null);
            undoResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var undoRes = await undoResp.Content.ReadFromJsonAsync<ImportResultDto>();
            undoRes.ShouldNotBeNull();
            undoRes.Status.ShouldBe(DocumentStatuses.Undone);
            undoRes.LinesRemoved.ShouldBe(1); // Only the unshared line is removed; shared line remains.

            await using (var db = await dbFactory.CreateDbContextAsync())
            {
                (await db.StatementLines.CountAsync()).ShouldBe(2);
                (await db.Labels.CountAsync(l => l.LineKey == sharedLineKey)).ShouldBe(1);
            }

            // Re-upload firstPdf and commit again
            var reupload = await UploadSingleFileAsync(harness, "part1-reimport.pdf", firstPdf);
            reupload[0].Outcome.ShouldBe("queued");
            reupload[0].DocumentId.ShouldBe(u1[0].DocumentId);
            await runner.ProcessNextPendingJobAsync();

            var recommit = await harness.Client.PostAsJsonAsync($"/api/documents/{u1[0].DocumentId}/commit", new { });
            recommit.StatusCode.ShouldBe(HttpStatusCode.OK);
            var recommitRes = await recommit.Content.ReadFromJsonAsync<ImportResultDto>();
            recommitRes!.LinesAdded.ShouldBe(1);
            recommitRes.LinesAlreadyPresent.ShouldBe(1);
        }

        List<string> lineKeys;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            lineKeys = await db.StatementLines
                .AsNoTracking()
                .OrderBy(static l => l.PostingDate)
                .ThenBy(static l => l.LineKey)
                .Select(static l => l.LineKey)
                .ToListAsync();
        }

        var acct = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{accountId}");
        acct.ShouldNotBeNull();
        return new OverlapScenarioOutcome(lineKeys, acct.Balance, acct.CoveredTo);
    }

    [Fact]
    public async Task Reset_imports_validates_confirmation_checks_passphrase_rate_limits_and_blocks_active_jobs()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);

        using (var anonResp = await harness.CreateAnonymousClient().PostAsJsonAsync(
                   "/api/imports/reset",
                   new { passphrase = "dev", confirmWipe = true }))
        {
            anonResp.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            await AssertProblemCodeAsync(anonResp, "locked");
        }

        await harness.UnlockAsync();

        using (var unconfirmedResp = await harness.Client.PostAsJsonAsync(
                   "/api/imports/reset",
                   new { passphrase = "dev", confirmWipe = false }))
        {
            unconfirmedResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            await AssertProblemCodeAsync(unconfirmedResp, "validation_failed");
        }

        using (var emptyPassResp = await harness.Client.PostAsJsonAsync(
                   "/api/imports/reset",
                   new { passphrase = "", confirmWipe = true }))
        {
            emptyPassResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            await AssertProblemCodeAsync(emptyPassResp, "validation_failed");
        }

        for (var i = 0; i < 4; i++)
        {
            using var wrongResp = await harness.Client.PostAsJsonAsync(
                "/api/imports/reset",
                new { passphrase = "wrong-passphrase", confirmWipe = true });
            wrongResp.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            await AssertProblemCodeAsync(wrongResp, "wrong_passphrase");
        }

        using (var fifthWrongResp = await harness.Client.PostAsJsonAsync(
                   "/api/imports/reset",
                   new { passphrase = "wrong-passphrase", confirmWipe = true }))
        {
            fifthWrongResp.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            await AssertProblemCodeAsync(fifthWrongResp, "too_many_attempts");
        }

        using (var lockedOutResp = await harness.Client.PostAsJsonAsync(
                   "/api/imports/reset",
                   new { passphrase = "dev", confirmWipe = true }))
        {
            lockedOutResp.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
            await AssertProblemCodeAsync(lockedOutResp, "too_many_attempts");
        }

        clock.Advance(TimeSpan.FromMinutes(6));

        var jobStore = harness.Services.GetRequiredService<IJobStore>();
        await jobStore.EnqueueAsync(JobKinds.ParseDocument, null, clock.GetUtcNow(), CancellationToken.None);

        using (var activeJobResp = await harness.Client.PostAsJsonAsync(
                   "/api/imports/reset",
                   new { passphrase = "dev", confirmWipe = true }))
        {
            activeJobResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            await AssertProblemCodeAsync(activeJobResp, "conflict");
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Reset_imports_wipes_all_import_traces_reviews_and_derived_entries_while_preserving_accounts_rules_and_manual_entries()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var runner = harness.Services.GetRequiredService<JobRunner>();
        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();

        var account1Id = await CreateSavingsAccountAsync(harness, "SBI Main", "6488", "2026-10-01", "10000.00");
        var account2Id = await CreateSavingsAccountAsync(harness, "SBI Secondary", "7799", "2026-10-01", "5000.00");

        int expenseCategoryId;
        using (var catsResp = await harness.Client.GetAsync("/api/categories"))
        {
            catsResp.EnsureSuccessStatusCode();
            using var catsDoc = JsonDocument.Parse(await catsResp.Content.ReadAsStringAsync());
            expenseCategoryId = catsDoc.RootElement
                .EnumerateArray()
                .First(c => string.Equals(c.GetProperty("kind").GetString(), "expense", StringComparison.Ordinal))
                .GetProperty("id")
                .GetInt32();
        }

        var acc1NovPdf = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX6488",
            opening: 10000.00m,
            rows:
            [
                ("05-11-26", "UPI/DR/111111111111/VENDOR/SBIN/vendor@oksbi/Tea", "111111111111", 0m, 250.00m, 9750.00m),
                ("06-11-26", "NEFT/TRANSFER TO 7799", "NEFT001", 0m, 500.00m, 9250.00m),
            ],
            closingDate: "30-11-26",
            closing: 9250.00m);

        var acc2NovPdf = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7799",
            opening: 5000.00m,
            rows:
            [
                ("06-11-26", "NEFT/TRANSFER FROM 6488", "NEFT002", 500.00m, 0m, 5500.00m),
            ],
            closingDate: "30-11-26",
            closing: 5500.00m);

        var undoneOctPdf = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX6488",
            opening: 9900.00m,
            rows:
            [
                ("02-10-26", "INTEREST CREDIT", "-", 100.00m, 0m, 10000.00m),
            ],
            closingDate: "31-10-26",
            closing: 10000.00m);

        var badBalancePdf = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX6488",
            opening: 10000.00m,
            rows:
            [
                ("01-12-26", "ATM WITHDRAWAL", "ATM001", 0m, 200.00m, 9800.00m),
            ],
            closingDate: "10-12-26",
            closing: 9999.00m);

        var up1 = await UploadSingleFileAsync(harness, "nov-acc1.pdf", acc1NovPdf);
        var up2 = await UploadSingleFileAsync(harness, "nov-acc2.pdf", acc2NovPdf);
        var up3 = await UploadSingleFileAsync(harness, "oct-undone.pdf", undoneOctPdf);
        await UploadSingleFileAsync(harness, "dec-bad.pdf", badBalancePdf);

        while (await runner.ProcessNextPendingJobAsync())
        {
        }

        using (var commit1 = await harness.Client.PostAsJsonAsync(
                   $"/api/documents/{up1[0].DocumentId}/commit",
                   new { accountId = account1Id }))
        {
            commit1.EnsureSuccessStatusCode();
        }

        using (var commit2 = await harness.Client.PostAsJsonAsync(
                   $"/api/documents/{up2[0].DocumentId}/commit",
                   new { accountId = account2Id }))
        {
            commit2.EnsureSuccessStatusCode();
        }

        using (var commit3 = await harness.Client.PostAsJsonAsync(
                   $"/api/documents/{up3[0].DocumentId}/commit",
                   new { accountId = account1Id }))
        {
            commit3.EnsureSuccessStatusCode();
        }

        using (var undo3 = await harness.Client.PostAsync($"/api/documents/{up3[0].DocumentId}/undo", content: null))
        {
            undo3.EnsureSuccessStatusCode();
        }

        string acc1SpendLineKey;
        string acc1TransferLineKey;
        using (var lines1Resp = await harness.Client.GetAsync($"/api/lines?accountId={account1Id}"))
        {
            lines1Resp.EnsureSuccessStatusCode();
            using var lines1Doc = JsonDocument.Parse(await lines1Resp.Content.ReadAsStringAsync());
            var items = lines1Doc.RootElement.GetProperty("items").EnumerateArray().ToList();
            acc1SpendLineKey = items.Single(x => x.GetProperty("amount").GetString() == "250.00" && x.GetProperty("direction").GetString() == "D")
                .GetProperty("lineKey").GetString()!;
            acc1TransferLineKey = items.Single(x => x.GetProperty("amount").GetString() == "500.00" && x.GetProperty("direction").GetString() == "D")
                .GetProperty("lineKey").GetString()!;
        }

        string acc2TransferLineKey;
        using (var lines2Resp = await harness.Client.GetAsync($"/api/lines?accountId={account2Id}"))
        {
            lines2Resp.EnsureSuccessStatusCode();
            using var lines2Doc = JsonDocument.Parse(await lines2Resp.Content.ReadAsStringAsync());
            acc2TransferLineKey = lines2Doc.RootElement.GetProperty("items")[0].GetProperty("lineKey").GetString()!;
        }

        long derivedSpendEntryId;
        using (var label1Resp = await harness.Client.PutAsJsonAsync(
                   $"/api/lines/{account1Id}/{acc1SpendLineKey}/label",
                   new
                   {
                       entryKind = EntryKinds.Spend,
                       splits = new[]
                       {
                           new { categoryId = expenseCategoryId, amount = "100.00", bucket = "need" },
                           new { categoryId = expenseCategoryId, amount = "150.00", bucket = "want" },
                       },
                   }))
        {
            label1Resp.EnsureSuccessStatusCode();
            using var label1Doc = JsonDocument.Parse(await label1Resp.Content.ReadAsStringAsync());
            derivedSpendEntryId = label1Doc.RootElement.GetProperty("entryId").GetInt64();
        }

        using (var labelTransfer1 = await harness.Client.PutAsJsonAsync(
                   $"/api/lines/{account1Id}/{acc1TransferLineKey}/label",
                   new { entryKind = EntryKinds.Transfer }))
        {
            labelTransfer1.EnsureSuccessStatusCode();
        }

        using (var labelTransfer2 = await harness.Client.PutAsJsonAsync(
                   $"/api/lines/{account2Id}/{acc2TransferLineKey}/label",
                   new { entryKind = EntryKinds.Transfer }))
        {
            labelTransfer2.EnsureSuccessStatusCode();
        }

        int transferId;
        using (var createTransferResp = await harness.Client.PostAsJsonAsync("/api/transfers", new
               {
                   kind = "own_account",
                   from = new { accountId = account1Id, lineKey = acc1TransferLineKey },
                   to = new { accountId = account2Id, lineKey = acc2TransferLineKey },
               }))
        {
            createTransferResp.EnsureSuccessStatusCode();
            using var trDoc = JsonDocument.Parse(await createTransferResp.Content.ReadAsStringAsync());
            transferId = trDoc.RootElement.GetProperty("id").GetInt32();
        }

        using (var confirmTransferResp = await harness.Client.PostAsync($"/api/transfers/{transferId}/confirm", content: null))
        {
            confirmTransferResp.EnsureSuccessStatusCode();
        }

        using (var closeNovResp = await harness.Client.PostAsync("/api/months/2026-11/close", content: null))
        {
            closeNovResp.EnsureSuccessStatusCode();
        }

        using (var exResp = await harness.Client.PostAsJsonAsync(
                   "/api/months/2026-12/exemptions",
                   new { accountId = account2Id, reason = "Statement arrives next month" }))
        {
            exResp.EnsureSuccessStatusCode();
        }

        using (var sessionStartResp = await harness.Client.PostAsJsonAsync("/api/import-sessions", new { targetMonth = "2026-12" }))
        {
            sessionStartResp.EnsureSuccessStatusCode();
            using var sessDoc = JsonDocument.Parse(await sessionStartResp.Content.ReadAsStringAsync());
            var sessionId = sessDoc.RootElement.GetProperty("id").GetInt32();
            using var sessionEndResp = await harness.Client.PostAsync($"/api/import-sessions/{sessionId}/end", content: null);
            sessionEndResp.EnsureSuccessStatusCode();
        }

        int counterpartyId;
        using (var cpResp = await harness.Client.PostAsJsonAsync("/api/counterparties", new
               {
                   displayName = "Reset Kept Merchant",
                   kind = "merchant",
                   defaultCategoryId = expenseCategoryId,
                   defaultBucket = "need",
                   defaultEntryKind = EntryKinds.Spend,
               }))
        {
            cpResp.EnsureSuccessStatusCode();
            using var cpDoc = JsonDocument.Parse(await cpResp.Content.ReadAsStringAsync());
            counterpartyId = cpDoc.RootElement.GetProperty("id").GetInt32();
        }

        using (var ruleResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
               {
                   counterpartyId,
                   matchField = "vpa_prefix",
                   pattern = "resetkept@",
                   appliesFrom = (string?)null,
                   priority = 100,
               }))
        {
            ruleResp.EnsureSuccessStatusCode();
        }

        while (await runner.ProcessNextPendingJobAsync())
        {
        }

        long manualReversalEntryId;
        using (var manualResp = await harness.Client.PostAsJsonAsync("/api/entries", new
               {
                   entryDate = "2026-12-09",
                   kind = EntryKinds.Adjustment,
                   description = "Manual correction kept after reset",
                   reversesEntryId = derivedSpendEntryId,
                   postings = new object[]
                   {
                       new { accountId = account1Id, amount = "-50.00" },
                       new { categoryId = expenseCategoryId, amount = "50.00", bucket = "need" },
                   },
               }))
        {
            manualResp.EnsureSuccessStatusCode();
            using var manualDoc = JsonDocument.Parse(await manualResp.Content.ReadAsStringAsync());
            manualReversalEntryId = manualDoc.RootElement.GetProperty("id").GetInt64();
        }

        int accountsBeforeReset;
        int manualEntriesBeforeReset;
        int nonZeroOpeningAccountsBeforeReset;
        await using (var dbBefore = await dbFactory.CreateDbContextAsync())
        {
            accountsBeforeReset = await dbBefore.Accounts.CountAsync();
            manualEntriesBeforeReset = await dbBefore.Entries.CountAsync(e => e.Origin == EntryOrigins.Manual);
            nonZeroOpeningAccountsBeforeReset = await dbBefore.Accounts.CountAsync(a => a.OpeningBalance != 0m);
        }

        manualEntriesBeforeReset.ShouldBeGreaterThanOrEqualTo(3);
        nonZeroOpeningAccountsBeforeReset.ShouldBeGreaterThanOrEqualTo(2);

        using var resetResp = await harness.Client.PostAsJsonAsync(
            "/api/imports/reset",
            new { passphrase = "dev", confirmWipe = true });
        resetResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = await resetResp.Content.ReadFromJsonAsync<ResetImportsResultDto>();
        result.ShouldNotBeNull();
        result.BackupRunId.ShouldBeGreaterThan(0);
        result.DocumentsDeleted.ShouldBe(4);
        result.LinesDeleted.ShouldBe(3);
        result.EntriesDeleted.ShouldBe(3);
        result.ManualEntriesDeleted.ShouldBe(manualEntriesBeforeReset);
        result.AccountsOpeningReset.ShouldBe(nonZeroOpeningAccountsBeforeReset);
        result.LabelsDeleted.ShouldBe(3);
        result.TransferLinksDeleted.ShouldBe(1);
        result.MonthClosesDeleted.ShouldBe(1);
        result.ImportSessionsDeleted.ShouldBe(2);
        result.JobsDeleted.ShouldBeGreaterThanOrEqualTo(4);

        using (var docsAfter = await harness.Client.GetAsync("/api/documents"))
        {
            docsAfter.EnsureSuccessStatusCode();
            using var docsJson = JsonDocument.Parse(await docsAfter.Content.ReadAsStringAsync());
            docsJson.RootElement.GetArrayLength().ShouldBe(0);
        }

        var acc1After = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{account1Id}");
        var acc2After = await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{account2Id}");
        acc1After.ShouldNotBeNull();
        acc1After.OpeningBalance.ShouldBe("0.00");
        acc1After.Balance.ShouldBe("0.00");
        acc1After.CoveredTo.ShouldBeNull();
        acc2After.ShouldNotBeNull();
        acc2After.OpeningBalance.ShouldBe("0.00");
        acc2After.Balance.ShouldBe("0.00");
        acc2After.CoveredTo.ShouldBeNull();

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.SourceDocuments.CountAsync()).ShouldBe(0);
            (await db.SourceDocumentContents.CountAsync()).ShouldBe(0);
            (await db.StagedStatementSections.CountAsync()).ShouldBe(0);
            (await db.StagedStatementLines.CountAsync()).ShouldBe(0);
            (await db.StatementPeriods.CountAsync()).ShouldBe(0);
            (await db.StatementLines.CountAsync()).ShouldBe(0);
            (await db.StatementLineSources.CountAsync()).ShouldBe(0);
            (await db.Labels.CountAsync()).ShouldBe(0);
            (await db.LabelSplits.CountAsync()).ShouldBe(0);
            (await db.TransferLinks.CountAsync()).ShouldBe(0);
            (await db.MonthCloses.CountAsync()).ShouldBe(0);
            (await db.CoverageExemptions.CountAsync()).ShouldBe(0);
            (await db.ImportSessions.CountAsync()).ShouldBe(0);
            (await db.Jobs.CountAsync(j => j.Kind != JobKinds.Backup)).ShouldBe(0);
            (await db.Entries.CountAsync()).ShouldBe(0);
            (await db.Postings.CountAsync()).ShouldBe(0);

            (await db.Accounts.CountAsync()).ShouldBe(accountsBeforeReset);
            (await db.Accounts.CountAsync(a => a.OpeningBalance != 0m)).ShouldBe(0);
            (await db.Accounts.CountAsync(a => a.Id == account1Id || a.Id == account2Id)).ShouldBe(2);
            (await db.Categories.CountAsync(c => c.Id == expenseCategoryId)).ShouldBe(1);
            (await db.Counterparties.CountAsync(cp => cp.Id == counterpartyId)).ShouldBe(1);
            (await db.CounterpartyRules.CountAsync(r => r.CounterpartyId == counterpartyId)).ShouldBe(1);
            (await db.Entries.AnyAsync(e => e.Id == manualReversalEntryId)).ShouldBeFalse();

            var preResetBackup = await db.BackupRuns.SingleAsync(b => b.Id == result.BackupRunId);
            preResetBackup.Reason.ShouldBe(BackupReasons.PreImport);
            preResetBackup.Status.ShouldBe(BackupStatuses.Done);

            (await db.AuditLog.AnyAsync(a => a.Action == LogEvents.ImportsReset)).ShouldBeTrue();
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Rounding_adjustment_warns_in_preview_reconciles_month_balance_and_survives_overlapping_partial_undo()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var accountId = await CreateSavingsAccountAsync(harness, "SBI Rounding", "5951", "2026-03-31", "8779.61");

        var fullMonthPdf = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX5951",
            opening: 8779.61m,
            rows:
            [
                ("01-04-26", "DIRECT DR", "-", 0m, 6000.00m, 2779.62m),
                ("15-04-26", "UPI/CR/111222333444/ALICE/SBIN/alice@oksbi/", "-", 500.00m, 0m, 3279.62m),
            ],
            closingDate: "30-04-26",
            closing: 3279.62m);

        var upload1 = await UploadSingleFileAsync(harness, "sbi-apr.pdf", fullMonthPdf);
        var doc1Id = upload1[0].DocumentId!.Value;
        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var preview1 = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{doc1Id}/preview");
        preview1.ShouldNotBeNull();
        preview1.Checks.ShouldAllBe(static c => c.Passed);
        preview1.RoundingAdjustments.Count.ShouldBe(1);
        preview1.RoundingAdjustments[0].Check.ShouldBe("running_balance");
        preview1.RoundingAdjustments[0].Location.ShouldBe("page 1, row 1");
        preview1.RoundingAdjustments[0].PostingDate.ShouldBe("2026-04-01");
        preview1.RoundingAdjustments[0].ExpectedBalance.ShouldBe("2779.61");
        preview1.RoundingAdjustments[0].FoundBalance.ShouldBe("2779.62");
        preview1.RoundingAdjustments[0].AccountDelta.ShouldBe("0.01");

        using (var commit1 = await harness.Client.PostAsJsonAsync($"/api/documents/{doc1Id}/commit", new { accountId, sectionIndex = 0 }))
        {
            commit1.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var checklist = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-04/checklist");
        checklist.ShouldNotBeNull();
        var acctCheck = checklist.Accounts.Single(a => a.AccountId == accountId);
        acctCheck.LedgerBalance.ShouldBe("3279.62");
        acctCheck.StatementClosingBalance.ShouldBe("3279.62");
        acctCheck.BalancesMatch.ShouldBe(true);

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var roundingEntries = await db.Entries.Where(e => e.RoundingKey != null).ToListAsync();
            roundingEntries.Count.ShouldBe(1);
            roundingEntries[0].Origin.ShouldBe(EntryOrigins.Derived);
            roundingEntries[0].Kind.ShouldBe(EntryKinds.Income);
            roundingEntries[0].DocumentId.ShouldBe(doc1Id);

            var postings = await db.Postings.Where(p => p.EntryId == roundingEntries[0].Id).ToListAsync();
            postings.Sum(static p => p.Amount).ShouldBe(0.00m);
            postings.Single(static p => p.AccountId != null).Amount.ShouldBe(0.01m);
        }

        // Overlapping statement containing the same rounding row must not double-count.
        var overlapPdf = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX5951",
            opening: 8779.61m,
            rows:
            [
                ("01-04-26", "DIRECT DR", "-", 0m, 6000.00m, 2779.62m),
            ],
            closingDate: "10-04-26",
            closing: 2779.62m);

        var upload2 = await UploadSingleFileAsync(harness, "sbi-apr-partial.pdf", overlapPdf);
        var doc2Id = upload2[0].DocumentId!.Value;
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        using (var commit2 = await harness.Client.PostAsJsonAsync($"/api/documents/{doc2Id}/commit", new { accountId, sectionIndex = 0 }))
        {
            commit2.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.Entries.CountAsync(e => e.RoundingKey != null)).ShouldBe(1);
        }

        var checklistAfterOverlap = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-04/checklist");
        checklistAfterOverlap!.Accounts.Single(a => a.AccountId == accountId).BalancesMatch.ShouldBe(true);

        // Undo doc1 while overlapping doc2 stays committed -> rounding entry transfers to doc2 and survives.
        using (var undo1 = await harness.Client.PostAsync($"/api/documents/{doc1Id}/undo", content: null))
        {
            undo1.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var surviving = await db.Entries.SingleAsync(e => e.RoundingKey != null);
            surviving.DocumentId.ShouldBe(doc2Id);
        }

        // Undo doc2 -> no committed document still covers the row, so rounding entry is removed.
        using (var undo2 = await harness.Client.PostAsync($"/api/documents/{doc2Id}/undo", content: null))
        {
            undo2.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            (await db.Entries.CountAsync(e => e.RoundingKey != null)).ShouldBe(0);
            (await db.Entries.CountAsync(e => e.Origin == EntryOrigins.Derived)).ShouldBe(0);
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Negative_rounding_adjustment_posts_fee_expense_and_reconciles_month_balance()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var accountId = await CreateSavingsAccountAsync(harness, "SBI Down Round", "5951", "2026-03-31", "1000.00");

        var pdfBytes = BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX5951",
            opening: 1000.00m,
            rows:
            [
                ("02-04-26", "DIRECT DR", "-", 0m, 200.00m, 799.99m),
            ],
            closingDate: "30-04-26",
            closing: 799.99m);

        var upload = await UploadSingleFileAsync(harness, "sbi-down-round.pdf", pdfBytes);
        var docId = upload[0].DocumentId!.Value;
        var jobRunner = harness.Services.GetRequiredService<JobRunner>();
        (await jobRunner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        using (var commit = await harness.Client.PostAsJsonAsync($"/api/documents/{docId}/commit", new { accountId, sectionIndex = 0 }))
        {
            commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var checklist = await harness.Client.GetFromJsonAsync<CloseChecklistDto>("/api/months/2026-04/checklist");
        checklist.ShouldNotBeNull();
        var acctCheck = checklist.Accounts.Single(a => a.AccountId == accountId);
        acctCheck.LedgerBalance.ShouldBe("799.99");
        acctCheck.StatementClosingBalance.ShouldBe("799.99");
        acctCheck.BalancesMatch.ShouldBe(true);

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var roundingEntry = await db.Entries.SingleAsync(e => e.RoundingKey != null);
            roundingEntry.Kind.ShouldBe(EntryKinds.Spend);
            var postings = await db.Postings.Where(p => p.EntryId == roundingEntry.Id).ToListAsync();
            postings.Sum(static p => p.Amount).ShouldBe(0.00m);
            postings.Single(static p => p.AccountId != null).Amount.ShouldBe(-0.01m);
            postings.Single(static p => p.CategoryId != null).Amount.ShouldBe(0.01m);
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Upload_and_retry_support_optional_docType_and_accountId_and_surface_mismatch_warnings()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var savingsId = await CreateSavingsAccountAsync(harness, "SBI Main Mismatch", "8957", "2026-09-01", "5000.00");

        // Build an SBI savings PDF (auto-detected as sbi_statement / account 8957) and pick an account with different last 4 digits.
        var otherAccountId = await CreateSavingsAccountAsync(harness, "SBI Wrong Account", "9999", "2026-09-01", "0.00");
        var pdfBytes = BuildSyntheticSbiPdf(
            "XXXXXXX8957",
            5000.00m,
            [("02-10-26", "UPI/DR/111111111111/SHOP/HDFC/shop@ok/Tea", "-", 0m, 100.00m, 4900.00m)],
            "02-10-26",
            4900.00m);

        int docId;
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new ByteArrayContent(pdfBytes), "files", "sbi-mismatch.pdf");
            form.Add(new StringContent(otherAccountId.ToString(CultureInfo.InvariantCulture)), "accountId");
            using var resp = await harness.Client.PostAsync("/api/documents", form);
            resp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var uploads = (await resp.Content.ReadFromJsonAsync<List<UploadResultDto>>())!;
            uploads[0].Outcome.ShouldBe("queued");
            docId = uploads[0].DocumentId!.Value;
        }

        var runner = harness.Services.GetRequiredService<JobRunner>();
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var doc = (await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{docId}"))!;
        doc.SelectedDocType.ShouldBeNull();
        doc.DetectedDocType.ShouldBe(DocTypes.SbiStatement);
        doc.SelectedAccountId.ShouldBe(otherAccountId);
        doc.MismatchWarnings.Count.ShouldBeGreaterThanOrEqualTo(1);
        doc.MismatchWarnings.ShouldContain(w => w.Contains("8957", StringComparison.Ordinal));

        var preview = (await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{docId}/preview"))!;
        preview.AccountId.ShouldBe(savingsId);
        preview.MismatchWarnings.Count.ShouldBeGreaterThanOrEqualTo(1);

        // Retrying an already-parsed document returns 409 Conflict.
        using (var parsedRetryResp = await harness.Client.PostAsJsonAsync($"/api/documents/{docId}/retry", new { }))
        {
            parsedRetryResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        // Uploading an SBI PDF while selecting docType="axis_statement" fails Axis parsing cleanly,
        // surfaces a docType mismatch warning, and recovers when retried with auto-detect (null).
        var wrongTypePdf = BuildSyntheticSbiPdf(
            "XXXXXXX8957",
            4900.00m,
            [("03-10-26", "UPI/DR/222222222222/BOOK/HDFC/book@ok/Book", "-", 0m, 200.00m, 4700.00m)],
            "03-10-26",
            4700.00m);
        int wrongTypeDocId;
        using (var form2 = new MultipartFormDataContent())
        {
            form2.Add(new ByteArrayContent(wrongTypePdf), "files", "sbi-wrong-type.pdf");
            form2.Add(new StringContent(DocTypes.AxisStatement), "docType");
            using var resp2 = await harness.Client.PostAsync("/api/documents", form2);
            resp2.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            wrongTypeDocId = (await resp2.Content.ReadFromJsonAsync<List<UploadResultDto>>())![0].DocumentId!.Value;
        }

        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var wrongTypeDoc = (await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{wrongTypeDocId}"))!;
        wrongTypeDoc.Status.ShouldBe(DocumentStatuses.Rejected);
        wrongTypeDoc.SelectedDocType.ShouldBe(DocTypes.AxisStatement);
        wrongTypeDoc.DetectedDocType.ShouldBe(DocTypes.SbiStatement);
        wrongTypeDoc.MismatchWarnings.Count.ShouldBeGreaterThanOrEqualTo(1);
        wrongTypeDoc.MismatchWarnings.ShouldContain(w => w.Contains("Axis", StringComparison.Ordinal));

        // Retrying the rejected document with cleared selection clears warnings and parses cleanly.
        using (var retryResp = await harness.Client.PostAsJsonAsync($"/api/documents/{wrongTypeDocId}/retry", new
        {
            docType = (string?)null,
            accountId = (int?)null,
        }))
        {
            retryResp.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var retriedDoc = (await harness.Client.GetFromJsonAsync<DocumentDto>($"/api/documents/{wrongTypeDocId}"))!;
        retriedDoc.Status.ShouldBe(DocumentStatuses.Parsed);
        retriedDoc.SelectedDocType.ShouldBeNull();
        retriedDoc.SelectedAccountId.ShouldBeNull();
        retriedDoc.MismatchWarnings.ShouldBeEmpty();

        LogScan.AssertClean(harness.LogSink, ["SBI Main Mismatch", "SBI Wrong Account"]);
    }

    private static async Task AssertProblemCodeAsync(HttpResponseMessage response, string expectedCode)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().ShouldBe(expectedCode);
    }

    private static async Task<int> CreateSavingsAccountAsync(
        ApiTestHostHarness harness,
        string name,
        string maskedLast4,
        string openingDate,
        string openingBalance)
    {
        using var resp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name,
            institution = Institutions.Sbi,
            maskedIdentifier = maskedLast4,
            openingDate,
            openingBalance,
        });
        resp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var dto = await resp.Content.ReadFromJsonAsync<AccountDto>();
        return dto!.Id;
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

    public static byte[] BuildSyntheticSbiPdf(
        string maskedAccount,
        decimal opening,
        IReadOnlyList<(string Date, string Narration, string RefNo, decimal Credit, decimal Debit, decimal Balance)> rows,
        string closingDate,
        decimal closing)
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);

        p1.AddText("TRANSACTION DETAILS", 10, new PdfPoint(10, 760), font);
        p1.AddText("SAVING ACCOUNT", 10, new PdfPoint(15, 745), font);
        p1.AddText(maskedAccount, 10, new PdfPoint(15, 730), font);
        p1.AddText("TRANSACTION OVERVIEW", 10, new PdfPoint(10, 715), font);

        AddRow(p1, font, 700, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        var openDate = rows.Count > 0 ? rows[0].Date : closingDate;
        p1.AddText(
            $"Your Opening Balance on {openDate}: {opening.ToString("0.00", CultureInfo.InvariantCulture)}",
            8,
            new PdfPoint(12, 685),
            font);

        var y = 665.0;
        foreach (var r in rows)
        {
            var cStr = r.Credit > 0 ? r.Credit.ToString("0.00", CultureInfo.InvariantCulture) : "0";
            var dStr = r.Debit > 0 ? r.Debit.ToString("0.00", CultureInfo.InvariantCulture) : "0";
            AddRow(
                p1,
                font,
                y,
                r.Date,
                r.Narration,
                r.RefNo,
                cStr,
                dStr,
                r.Balance.ToString("0.00", CultureInfo.InvariantCulture));
            y -= 20.0;
        }

        p1.AddText(
            $"Your Closing Balance on {closingDate}: {closing.ToString("0.00", CultureInfo.InvariantCulture)}",
            8,
            new PdfPoint(12, y - 5),
            font);

        return builder.Build();
    }

    private static void AddRow(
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

    private static byte[] BuildMinimalEncryptedPdf()
    {
        var sb = new StringBuilder();
        sb.Append("%PDF-1.4\n");
        var offsets = new List<int>();

        void AddObj(string body)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(body);
        }

        AddObj("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        AddObj("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        AddObj("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>\nendobj\n");
        AddObj("4 0 obj\n<< /Filter /Standard /V 2 /R 3 /Length 128 /P -4 /O <00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF> /U <00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF> >>\nendobj\n");

        var xrefOffset = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append("xref\n0 5\n0000000000 65535 f \n");
        foreach (var off in offsets)
        {
            sb.Append(off.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        sb.Append("trailer\n<< /Size 5 /Root 1 0 R /Encrypt 4 0 R /ID [<0123456789ABCDEF0123456789ABCDEF> <0123456789ABCDEF0123456789ABCDEF>] >>\n");
        sb.Append("startxref\n").Append(xrefOffset).Append("\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static byte[] BuildCfbSignatureBytes()
    {
        var bytes = new byte[512];
        bytes[0] = 0xD0;
        bytes[1] = 0xCF;
        bytes[2] = 0x11;
        bytes[3] = 0xE0;
        bytes[4] = 0xA1;
        bytes[5] = 0xB1;
        bytes[6] = 0x1A;
        bytes[7] = 0xE1;
        return bytes;
    }
}
