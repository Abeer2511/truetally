using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Api.Tests.Documents;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Jobs;

namespace TrueTally.Api.Tests.Endpoints;

public sealed class DepositAccountsAndMaturitySplitTests
{
    [Fact]
    public async Task Create_and_patch_deposit_maturity_date_and_combined_patch_validation()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        // RD without maturityDate -> 400
        using (var missingMat = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Rd,
            name = "Missing Maturity RD",
            institution = Institutions.Axis,
            maskedIdentifier = "9101",
            openingDate = "2026-01-01",
            openingBalance = "0.00",
        }))
        {
            missingMat.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Savings with maturityDate -> 400
        using (var savingsWithMat = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "Savings Bad Mat",
            institution = Institutions.Sbi,
            maskedIdentifier = "9102",
            openingDate = "2026-01-01",
            maturityDate = "2027-01-01",
            openingBalance = "0.00",
        }))
        {
            savingsWithMat.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Maturity date on or before opening date -> 400
        using (var sameDayMat = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Rd,
            name = "Same Day RD",
            institution = Institutions.Axis,
            maskedIdentifier = "9103",
            openingDate = "2026-01-01",
            maturityDate = "2026-01-01",
            openingBalance = "0.00",
        }))
        {
            sameDayMat.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var earlierMat = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Fd,
            name = "Earlier Mat FD",
            institution = Institutions.Sbi,
            maskedIdentifier = "9104",
            openingDate = "2026-05-01",
            maturityDate = "2026-04-30",
            openingBalance = "10000.00",
        }))
        {
            earlierMat.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Valid RD -> 201 with maturityDate echoed
        AccountDto rd;
        using (var createRd = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Rd,
            name = "Axis RD Valid",
            institution = Institutions.Axis,
            maskedIdentifier = "9105",
            openingDate = "2025-10-01",
            maturityDate = "2026-10-01",
            openingBalance = "0.00",
        }))
        {
            createRd.StatusCode.ShouldBe(HttpStatusCode.Created);
            rd = (await createRd.Content.ReadFromJsonAsync<AccountDto>())!;
            rd.MaturityDate.ShouldBe("2026-10-01");
            rd.Matured.ShouldBeFalse();
            rd.ReadyToArchive.ShouldBeFalse();
        }

        // Valid savings account for patch validation
        AccountDto savings;
        using (var createSavings = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "SBI Savings Check",
            institution = Institutions.Sbi,
            maskedIdentifier = "9106",
            openingDate = "2025-10-01",
            openingBalance = "0.00",
        }))
        {
            createSavings.StatusCode.ShouldBe(HttpStatusCode.Created);
            savings = (await createSavings.Content.ReadFromJsonAsync<AccountDto>())!;
            savings.MaturityDate.ShouldBeNull();
        }

        // Patch: maturityDate on savings -> 400
        using (var patchSavingsMat = await harness.Client.PatchAsJsonAsync($"/api/accounts/{savings.Id}", new
        {
            maturityDate = "2027-01-01",
        }))
        {
            patchSavingsMat.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Patch: maturityDate: null on RD -> 400
        using (var clearRdMat = await harness.Client.PatchAsJsonAsync($"/api/accounts/{rd.Id}", new
        {
            maturityDate = (string?)null,
        }))
        {
            clearRdMat.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Patch: combined archived + openingBalance -> 400
        using (var combinedPatch = await harness.Client.PatchAsJsonAsync($"/api/accounts/{savings.Id}", new
        {
            archived = true,
            openingBalance = "100.00",
        }))
        {
            combinedPatch.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Patch: valid maturityDate change updates account and writes audit row
        using (var patchRdMat = await harness.Client.PatchAsJsonAsync($"/api/accounts/{rd.Id}", new
        {
            maturityDate = "2026-10-05",
        }))
        {
            patchRdMat.StatusCode.ShouldBe(HttpStatusCode.OK);
            var updated = (await patchRdMat.Content.ReadFromJsonAsync<AccountDto>())!;
            updated.MaturityDate.ShouldBe("2026-10-05");
        }

        await using var db = dbOwner.CreateContext();
        var audit = await db.AuditLog
            .AsNoTracking()
            .Where(a => a.SubjectTable == "accounts"
                && a.SubjectId == rd.Id.ToString(CultureInfo.InvariantCulture)
                && a.Action == "account.maturity_changed")
            .SingleAsync();
        audit.BeforeJson.ShouldNotBeNull();
        audit.BeforeJson!.ShouldContain("2026-10-01");
        audit.AfterJson.ShouldNotBeNull();
        audit.AfterJson!.ShouldContain("2026-10-05");

        LogScan.AssertClean(harness.LogSink, ["Axis RD Valid", "SBI Savings Check"]);
    }

    [Fact]
    public async Task Maturity_timing_archive_gate_credit_split_analytics_and_archived_preservation_work_end_to_end()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        // Start at 2026-09-30T18:00:00Z = 2026-09-30 23:30 IST (before maturity 2026-10-01).
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 30, 18, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var savingsId = await CreateAccountAsync(
            harness.Client,
            AccountKinds.Savings,
            "SBI Savings Main",
            Institutions.Sbi,
            maskedIdentifier: "8811",
            openingDate: "2025-10-01",
            openingBalance: "100000.00");

        var rdId = await CreateAccountAsync(
            harness.Client,
            AccountKinds.Rd,
            "Axis RD Maturing",
            Institutions.Axis,
            maskedIdentifier: "8812",
            openingDate: "2025-10-01",
            openingBalance: "20000.00",
            maturityDate: "2026-10-01");

        // Before IST midnight: matured = false
        var rdBeforeMidnight = (await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{rdId}"))!;
        rdBeforeMidnight.Matured.ShouldBeFalse();
        rdBeforeMidnight.ReadyToArchive.ShouldBeFalse();

        // Advance clock by 1 hour to 2026-09-30T19:00:00Z = 2026-10-01 00:30 IST: matured = true, readyToArchive = false
        // (Re-unlock because advancing 1 hour exceeds the 30-minute idle session timeout.)
        clock.Advance(TimeSpan.FromHours(1));
        await harness.UnlockAsync();
        var rdAfterMidnight = (await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{rdId}"))!;
        rdAfterMidnight.Matured.ShouldBeTrue();
        rdAfterMidnight.ReadyToArchive.ShouldBeFalse();

        // Import statement with six 5,000.00 debit instalments, one 53,000.00 maturity credit, and one extra 1,000.00 debit
        var pdfBytes = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX8811",
            opening: 100000.00m,
            rows:
            [
                ("01-04-26", "RD INSTALMENT APR", "-", 0m, 5000.00m, 95000.00m),
                ("01-05-26", "RD INSTALMENT MAY", "-", 0m, 5000.00m, 90000.00m),
                ("01-06-26", "RD INSTALMENT JUN", "-", 0m, 5000.00m, 85000.00m),
                ("01-07-26", "RD INSTALMENT JUL", "-", 0m, 5000.00m, 80000.00m),
                ("01-08-26", "RD INSTALMENT AUG", "-", 0m, 5000.00m, 75000.00m),
                ("01-09-26", "RD INSTALMENT SEP", "-", 0m, 5000.00m, 70000.00m),
                ("01-10-26", "RD MATURITY PAYOUT", "-", 53000.00m, 0m, 123000.00m),
                ("02-10-26", "FUTURE TRANSFER TEST", "-", 0m, 1000.00m, 122000.00m),
            ],
            closingDate: "31-10-26",
            closing: 122000.00m);

        var documentId = await UploadParseAndCommitAsync(harness, pdfBytes, "sbi-rd-lifecycle.pdf", savingsId);

        var lines = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={savingsId}&limit=50"))!;
        var instalmentLines = lines.Items
            .Where(l => l.Description.Contains("RD INSTALMENT", StringComparison.Ordinal))
            .OrderBy(l => l.PostingDate)
            .ToList();
        instalmentLines.Count.ShouldBe(6);
        var maturityLine = lines.Items.Single(l => l.Description.Contains("RD MATURITY PAYOUT", StringComparison.Ordinal));
        var extraLine = lines.Items.Single(l => l.Description.Contains("FUTURE TRANSFER TEST", StringComparison.Ordinal));

        // Label all 6 debit lines as Transfers to RD (RD balance becomes 20,000 + 30,000 = 50,000.00)
        foreach (var instLine in instalmentLines)
        {
            using var resp = await harness.Client.PutAsJsonAsync(
                $"/api/lines/{savingsId}/{instLine.LineKey}/label",
                new
                {
                    entryKind = EntryKinds.Transfer,
                    splits = new object[]
                    {
                        new { accountId = rdId, amount = "5000.00" },
                    },
                });
            resp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // Try archiving before maturity credit is labelled -> 409 account_balance_not_zero
        using (var archiveBlocked = await harness.Client.PatchAsJsonAsync($"/api/accounts/{rdId}", new
        {
            archived = true,
        }))
        {
            archiveBlocked.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            using var doc = JsonDocument.Parse(await archiveBlocked.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("code").GetString().ShouldBe("account_balance_not_zero");
            doc.RootElement.GetProperty("title").GetString().ShouldBe("Balance is not zero");
            var detail = doc.RootElement.GetProperty("detail").GetString()!;
            detail.ShouldNotContain("50000");
            detail.ShouldNotContain("50,000");
        }

        var rdStillActive = (await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{rdId}"))!;
        rdStillActive.Archived.ShouldBeFalse();
        rdStillActive.Balance.ShouldBe("50000.00");

        // Split validation failure checks
        var categories = (await harness.Client.GetFromJsonAsync<List<CategoryDto>>("/api/categories"))!;
        var interestId = categories.Single(c => c.Name == "Interest").Id;
        var groceriesId = categories.Single(c => c.Name == "Groceries").Id;

        // 1) Debit Transfer with a category row -> 400
        using (var debitTransferWithCat = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{savingsId}/{extraLine.LineKey}/label",
            new
            {
                entryKind = EntryKinds.Transfer,
                splits = new object[]
                {
                    new { accountId = rdId, amount = "500.00" },
                    new { categoryId = interestId, amount = "500.00" },
                },
            }))
        {
            debitTransferWithCat.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // 2) Credit Transfer with an expense row -> 400
        using (var creditTransferWithExpense = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{savingsId}/{maturityLine.LineKey}/label",
            new
            {
                entryKind = EntryKinds.Transfer,
                splits = new object[]
                {
                    new { accountId = rdId, amount = "50000.00" },
                    new { categoryId = groceriesId, amount = "3000.00" },
                },
            }))
        {
            creditTransferWithExpense.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // 3) Credit Transfer with only an income row and no account row -> 400
        using (var creditTransferNoAccount = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{savingsId}/{maturityLine.LineKey}/label",
            new
            {
                entryKind = EntryKinds.Transfer,
                splits = new object[]
                {
                    new { categoryId = interestId, amount = "53000.00" },
                },
            }))
        {
            creditTransferNoAccount.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // 4) Splits that do not add up -> splits_do_not_sum
        using (var badSum = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{savingsId}/{maturityLine.LineKey}/label",
            new
            {
                entryKind = EntryKinds.Transfer,
                splits = new object[]
                {
                    new { accountId = rdId, amount = "50000.00" },
                    new { categoryId = interestId, amount = "2500.00" },
                },
            }))
        {
            badSum.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var errDoc = JsonDocument.Parse(await badSum.Content.ReadAsStringAsync());
            errDoc.RootElement.GetProperty("code").GetString().ShouldBe("splits_do_not_sum");
        }

        // Label the 53,000.00 credit with splits [RD 50,000.00, Interest 3,000.00]
        LineDto labelledMaturity;
        using (var goodMaturity = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{savingsId}/{maturityLine.LineKey}/label",
            new
            {
                entryKind = EntryKinds.Transfer,
                splits = new object[]
                {
                    new { accountId = rdId, amount = "50000.00" },
                    new { categoryId = interestId, amount = "3000.00" },
                },
            }))
        {
            goodMaturity.StatusCode.ShouldBe(HttpStatusCode.OK);
            labelledMaturity = (await goodMaturity.Content.ReadFromJsonAsync<LineDto>())!;
            labelledMaturity.EntryKind.ShouldBe(EntryKinds.Transfer);
            labelledMaturity.Splits.Count.ShouldBe(2);
        }

        // RD balance is now 0.00 and readyToArchive = true
        var rdReady = (await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{rdId}"))!;
        rdReady.Balance.ShouldBe("0.00");
        rdReady.Matured.ShouldBeTrue();
        rdReady.ReadyToArchive.ShouldBeTrue();

        // Analytics: 2026-10 shows incomeBase = 3,000.00 from Interest (and Savings = -50,000.00 as RD principal returned)
        var octSpending = (await harness.Client.GetFromJsonAsync<MonthlySpendingDto>("/api/analytics/spending?month=2026-10"))!;
        octSpending.IncomeBase.ShouldBe("3000.00");
        octSpending.ByBucket.Savings.ShouldBe("-50000.00");

        // Archive RD -> 200, audit row account.archived, hidden from default list, visible with includeArchived=true
        using (var archiveOk = await harness.Client.PatchAsJsonAsync($"/api/accounts/{rdId}", new
        {
            archived = true,
        }))
        {
            archiveOk.StatusCode.ShouldBe(HttpStatusCode.OK);
            var archivedDto = (await archiveOk.Content.ReadFromJsonAsync<AccountDto>())!;
            archivedDto.Archived.ShouldBeTrue();
            archivedDto.Matured.ShouldBeFalse();
            archivedDto.ReadyToArchive.ShouldBeFalse();
        }

        // Idempotent repeat archived:true -> 200 without duplicate audit row
        using (var archiveAgain = await harness.Client.PatchAsJsonAsync($"/api/accounts/{rdId}", new
        {
            archived = true,
        }))
        {
            archiveAgain.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var defaultAccounts = (await harness.Client.GetFromJsonAsync<List<AccountDto>>("/api/accounts"))!;
        defaultAccounts.ShouldNotContain(a => a.Id == rdId);

        var allAccounts = (await harness.Client.GetFromJsonAsync<List<AccountDto>>("/api/accounts?includeArchived=true"))!;
        allAccounts.ShouldContain(a => a.Id == rdId && a.Archived);

        // After archiving: changing only the note on an old instalment line that splits to the archived RD succeeds
        var firstInstalment = instalmentLines[0];
        using (var updateNote = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{savingsId}/{firstInstalment.LineKey}/label",
            new
            {
                entryKind = EntryKinds.Transfer,
                note = "First RD instalment",
                splits = new object[]
                {
                    new { accountId = rdId, amount = "5000.00" },
                },
            }))
        {
            updateNote.StatusCode.ShouldBe(HttpStatusCode.OK);
            var updatedInst = (await updateNote.Content.ReadFromJsonAsync<LineDto>())!;
            updatedInst.Note.ShouldBe("First RD instalment");
            updatedInst.EntryKind.ShouldBe(EntryKinds.Transfer);
        }

        // Labelling a NEW line with the archived RD returns 400
        using (var newLineArchivedTarget = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{savingsId}/{extraLine.LineKey}/label",
            new
            {
                entryKind = EntryKinds.Transfer,
                splits = new object[]
                {
                    new { accountId = rdId, amount = "1000.00" },
                },
            }))
        {
            newLineArchivedTarget.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Re-deriving through rule re-application AND undo/re-commit preserves saved archived RD split labels cleanly
        var jobStore = harness.Services.GetRequiredService<IJobStore>();
        await jobStore.EnqueueAsync(JobKinds.Rederive, null, clock.GetUtcNow(), CancellationToken.None);
        var runner = harness.Services.GetRequiredService<JobRunner>();
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        using (var undoResp = await harness.Client.PostAsync($"/api/documents/{documentId}/undo", content: null))
        {
            undoResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var recommitResp = await harness.Client.PostAsJsonAsync($"/api/documents/{documentId}/commit", new { accountId = savingsId }))
        {
            recommitResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var linesAfterRecommit = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={savingsId}&limit=50"))!;
        var recommittedInstalment = linesAfterRecommit.Items.Single(l => l.LineKey == firstInstalment.LineKey);
        recommittedInstalment.EntryKind.ShouldBe(EntryKinds.Transfer);
        recommittedInstalment.Splits.Count.ShouldBe(1);
        recommittedInstalment.Splits[0].AccountId.ShouldBe(rdId);

        var recommittedMaturity = linesAfterRecommit.Items.Single(l => l.LineKey == maturityLine.LineKey);
        recommittedMaturity.EntryKind.ShouldBe(EntryKinds.Transfer);
        recommittedMaturity.Splits.Count.ShouldBe(2);

        var rdAfterRecommit = (await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{rdId}"))!;
        rdAfterRecommit.Balance.ShouldBe("0.00");

        // Unarchive -> 200 without balance check (even if unarchived while balance is 0 or later non-zero)
        using (var unarchiveOk = await harness.Client.PatchAsJsonAsync($"/api/accounts/{rdId}", new
        {
            archived = false,
        }))
        {
            unarchiveOk.StatusCode.ShouldBe(HttpStatusCode.OK);
            var unarchivedDto = (await unarchiveOk.Content.ReadFromJsonAsync<AccountDto>())!;
            unarchivedDto.Archived.ShouldBeFalse();
            unarchivedDto.Matured.ShouldBeTrue();
            unarchivedDto.ReadyToArchive.ShouldBeTrue();
        }

        await using (var db = dbOwner.CreateContext())
        {
            var archiveAudits = await db.AuditLog
                .AsNoTracking()
                .Where(a => a.SubjectTable == "accounts"
                    && a.SubjectId == rdId.ToString(CultureInfo.InvariantCulture)
                    && (a.Action == "account.archived" || a.Action == "account.unarchived"))
                .OrderBy(a => a.Id)
                .ToListAsync();

            archiveAudits.Count.ShouldBe(2);
            archiveAudits[0].Action.ShouldBe("account.archived");
            archiveAudits[0].BeforeJson.ShouldBe("""{"archived":false}""");
            archiveAudits[0].AfterJson.ShouldBe("""{"archived":true}""");
            archiveAudits[1].Action.ShouldBe("account.unarchived");
            archiveAudits[1].BeforeJson.ShouldBe("""{"archived":true}""");
            archiveAudits[1].AfterJson.ShouldBe("""{"archived":false}""");
        }

        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.AccountArchived);
        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.AccountUnarchived);

        LogScan.AssertClean(harness.LogSink, ["SBI Savings Main", "Axis RD Maturing", "RD INSTALMENT APR", "RD MATURITY PAYOUT", "50000.00", "53000.00", "3000.00"]);
    }

    [Fact]
    public async Task Creating_and_patching_deposit_terms_validates_bounds_clears_on_null_and_audits()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        // Non-deposit account cannot take deposit terms.
        using (var badSavings = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "Bad Savings Terms",
            institution = Institutions.Sbi,
            maskedIdentifier = "9201",
            openingDate = "2026-04-01",
            openingBalance = "0.00",
            annualRatePercent = "7.10",
        }))
        {
            badSavings.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // FD accepts optional rate, principal, maturity amount.
        using (var createFd = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Fd,
            name = "SBI FD 1Y",
            institution = Institutions.Sbi,
            maskedIdentifier = "9202",
            openingDate = "2026-04-01",
            maturityDate = "2027-04-01",
            openingBalance = "0.00",
            annualRatePercent = "7.2500",
            principalOrInstalment = "100000.00",
            maturityAmount = "107449.00",
        }))
        {
            createFd.StatusCode.ShouldBe(HttpStatusCode.Created);
            var dto = (await createFd.Content.ReadFromJsonAsync<AccountDto>())!;
            dto.AnnualRatePercent.ShouldBe("7.25");
            dto.PrincipalOrInstalment.ShouldBe("100000.00");
            dto.MaturityAmount.ShouldBe("107449.00");

            // Out-of-bounds rate rejected
            using var badRate = await harness.Client.PatchAsJsonAsync($"/api/accounts/{dto.Id}", new
            {
                annualRatePercent = "101.00",
            });
            badRate.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

            // Clearing deposit terms via null succeeds & writes audit log
            using var clearResp = await harness.Client.PatchAsync(
                $"/api/accounts/{dto.Id}",
                new StringContent("""{"annualRatePercent":null,"principalOrInstalment":null,"maturityAmount":null}""", Encoding.UTF8, "application/json"));
            clearResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var cleared = (await clearResp.Content.ReadFromJsonAsync<AccountDto>())!;
            cleared.AnnualRatePercent.ShouldBeNull();
            cleared.PrincipalOrInstalment.ShouldBeNull();
            cleared.MaturityAmount.ShouldBeNull();
        }

        await using (var db = dbOwner.CreateContext())
        {
            (await db.AuditLog.CountAsync(a => a.Action == "account.deposit_terms_changed")).ShouldBe(1);
        }

        LogScan.AssertClean(harness.LogSink, ["SBI FD 1Y", "100000.00", "107449.00", "7.2500"]);
    }

    private static async Task<int> CreateAccountAsync(
        HttpClient client,
        string kind,
        string name,
        string institution,
        string? maskedIdentifier,
        string openingDate,
        string openingBalance,
        string? maturityDate = null)
    {
        var payload = new Dictionary<string, object?>
        {
            ["kind"] = kind,
            ["name"] = name,
            ["institution"] = institution,
            ["openingDate"] = openingDate,
            ["openingBalance"] = openingBalance,
        };
        if (maskedIdentifier is not null)
        {
            payload["maskedIdentifier"] = maskedIdentifier;
        }
        if (maturityDate is not null)
        {
            payload["maturityDate"] = maturityDate;
        }

        using var response = await client.PostAsJsonAsync("/api/accounts", payload);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var dto = await response.Content.ReadFromJsonAsync<AccountDto>();
        return dto!.Id;
    }

    private static async Task<int> UploadParseAndCommitAsync(
        ApiTestHostHarness harness,
        byte[] pdfBytes,
        string fileName,
        int accountId)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(pdfBytes), "files", fileName);
        using var upload = await harness.Client.PostAsync("/api/documents", form);
        upload.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var uploadDoc = JsonDocument.Parse(await upload.Content.ReadAsStringAsync());
        var documentId = uploadDoc.RootElement[0].GetProperty("documentId").GetInt32();

        var runner = harness.Services.GetRequiredService<JobRunner>();
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        using var commit = await harness.Client.PostAsJsonAsync($"/api/documents/{documentId}/commit", new { accountId });
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        return documentId;
    }
}
