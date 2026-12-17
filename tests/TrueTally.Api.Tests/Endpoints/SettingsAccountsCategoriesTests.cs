using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;

namespace TrueTally.Api.Tests.Endpoints;

public sealed class SettingsAccountsCategoriesTests
{
    [Fact]
    public async Task Settings_round_trip_validates_split_idle_timeout_and_external_backup_path()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var initial = await harness.Client.GetFromJsonAsync<SettingsDto>("/api/settings");
        initial.ShouldNotBeNull();
        initial.Split503020.ShouldBe(new Split503020Dto(50, 30, 20));
        initial.SessionIdleMinutes.ShouldBe(30);
        initial.ExternalBackupPath.ShouldBeNull();

        using var badSplit = await harness.Client.PatchAsJsonAsync("/api/settings", new
        {
            split503020 = new { need = 60, want = 30, savings = 20 },
        });
        badSplit.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var badIdle = await harness.Client.PatchAsJsonAsync("/api/settings", new
        {
            sessionIdleMinutes = 3,
        });
        badIdle.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        const string fakeDrivePath = @"Z:\FakeDrive\TrueTallyBackups";
        using var patchOk = await harness.Client.PatchAsJsonAsync("/api/settings", new
        {
            split503020 = new { need = 55, want = 25, savings = 20 },
            sessionIdleMinutes = 45,
            externalBackupPath = fakeDrivePath,
        });
        patchOk.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = await patchOk.Content.ReadFromJsonAsync<SettingsDto>();
        updated.ShouldNotBeNull();
        updated.Split503020.ShouldBe(new Split503020Dto(55, 25, 20));
        updated.SessionIdleMinutes.ShouldBe(45);
        updated.ExternalBackupPath.ShouldBe(fakeDrivePath);

        using var clearPath = await harness.Client.PatchAsync(
            "/api/settings",
            new StringContent("""{"externalBackupPath":null}""", Encoding.UTF8, "application/json"));
        clearPath.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cleared = await clearPath.Content.ReadFromJsonAsync<SettingsDto>();
        cleared!.ExternalBackupPath.ShouldBeNull();
        cleared.SessionIdleMinutes.ShouldBe(45);

        // Model with spaces is rejected.
        using var badModel = await harness.Client.PatchAsJsonAsync("/api/settings", new
        {
            llmModel = "gpt 5 mini",
        });
        badModel.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Patching settings logs setting key names via LogEvents.SettingsUpdated without values.
        var settingsLogs = harness.LogSink.Entries
            .Where(e => e.EventCode == LogEvents.SettingsUpdated
                && e.JsonLine.Contains("externalBackupPath", StringComparison.Ordinal))
            .ToList();
        settingsLogs.Count.ShouldBe(2);
        foreach (var entry in settingsLogs)
        {
            entry.JsonLine.ShouldNotContain("55");
            entry.JsonLine.ShouldNotContain("45");
            entry.JsonLine.ShouldNotContain(fakeDrivePath);
        }

        LogScan.AssertClean(harness.LogSink, [fakeDrivePath]);
    }

    [Fact]
    public async Task Settings_patch_returns_400_for_non_integer_types_in_split503020_and_idle_minutes()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        string[] invalidPayloads =
        [
            """{"split503020":{"need":"50","want":30,"savings":20}}""",
            """{"split503020":{"need":null,"want":50,"savings":50}}""",
            """{"split503020":{"need":50,"want":true,"savings":50}}""",
            """{"split503020":{"need":50,"want":30,"savings":[20]}}""",
            """{"split503020":{"need":50.5,"want":29.5,"savings":20}}""",
            """{"sessionIdleMinutes":"30"}""",
            """{"sessionIdleMinutes":null}""",
        ];

        foreach (var json in invalidPayloads)
        {
            using var resp = await harness.Client.PatchAsync(
                "/api/settings",
                new StringContent(json, Encoding.UTF8, "application/json"));

            resp.StatusCode.ShouldBe(HttpStatusCode.BadRequest, json);
            resp.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("code").GetString().ShouldBe("validation_failed");
        }

        var current = await harness.Client.GetFromJsonAsync<SettingsDto>("/api/settings");
        current!.Split503020.ShouldBe(new Split503020Dto(50, 30, 20));
        current.SessionIdleMinutes.ShouldBe(30);

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Creating_and_patching_account_opening_balance_posts_entries_without_editing_existing_postings()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        const string bankName = "Test Savings Account";
        using var createResponse = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = "savings",
            name = bankName,
            institution = "sbi",
            maskedIdentifier = "4321",
            openingDate = "2026-04-01",
            openingBalance = "25000.00",
        });

        createResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await createResponse.Content.ReadFromJsonAsync<AccountDto>();
        created.ShouldNotBeNull();
        created.OpeningBalance.ShouldBe("25000.00");
        created.Balance.ShouldBe("25000.00");
        created.BalanceAsOf.ShouldBe("2026-04-01");
        created.IsSpendingAccount.ShouldBeTrue();
        created.Currency.ShouldBe("INR");

        // Duplicate account name gets 409 Conflict
        using var dupResponse = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = "savings",
            name = bankName,
            institution = "sbi",
            maskedIdentifier = "9991",
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        });
        dupResponse.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Credit card with negative opening balance (debt per D-052) and zero-balance wallet
        using var cardCreate = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = "credit_card",
            name = "Test Credit Card",
            institution = "axis",
            maskedIdentifier = "8877",
            openingDate = "2026-04-01",
            openingBalance = "-4500.50",
            statementDueDay = 15,
        });
        cardCreate.StatusCode.ShouldBe(HttpStatusCode.Created);
        var card = await cardCreate.Content.ReadFromJsonAsync<AccountDto>();
        card!.Balance.ShouldBe("-4500.50");
        card.IsSpendingAccount.ShouldBeTrue();

        using var zeroCreate = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = "cash",
            name = "Test Zero Wallet",
            institution = "self",
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        });
        zeroCreate.StatusCode.ShouldBe(HttpStatusCode.Created);
        var zeroAcc = await zeroCreate.Content.ReadFromJsonAsync<AccountDto>();
        zeroAcc!.Balance.ShouldBe("0.00");
        zeroAcc.BalanceAsOf.ShouldBeNull();

        await using (var db = dbOwner.CreateContext())
        {
            var initialEntries = await db.Entries
                .AsNoTracking()
                .Where(e => e.Kind == EntryKinds.OpeningBalance)
                .Join(
                    db.Postings.AsNoTracking().Where(p => p.AccountId == created.Id),
                    e => e.Id,
                    p => p.EntryId,
                    (e, p) => new { e.Id, e.Posted, p.Amount })
                .ToListAsync();

            initialEntries.Count.ShouldBe(1);
            initialEntries[0].Posted.ShouldBeTrue();
            initialEntries[0].Amount.ShouldBe(25000.00m);

            var allPostingsForFirstEntry = await db.Postings
                .AsNoTracking()
                .Where(p => p.EntryId == initialEntries[0].Id)
                .ToListAsync();
            allPostingsForFirstEntry.Count.ShouldBe(2);
            allPostingsForFirstEntry.Sum(p => p.Amount).ShouldBe(0.00m);
        }

        // Update opening balance from 25000.00 to 27500.00 -> posts correcting entry +2500.00 without modifying first entry
        using var patchResponse = await harness.Client.PatchAsJsonAsync($"/api/accounts/{created.Id}", new
        {
            openingBalance = "27500.00",
        });
        patchResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        var patched = await patchResponse.Content.ReadFromJsonAsync<AccountDto>();
        patched.ShouldNotBeNull();
        patched.OpeningBalance.ShouldBe("27500.00");
        patched.Balance.ShouldBe("27500.00");

        await using (var db = dbOwner.CreateContext())
        {
            var entriesForAccount = await db.Entries
                .AsNoTracking()
                .Join(
                    db.Postings.AsNoTracking().Where(p => p.AccountId == created.Id),
                    e => e.Id,
                    p => p.EntryId,
                    (e, p) => new { e.Id, e.Kind, p.Amount })
                .OrderBy(x => x.Id)
                .ToListAsync();

            entriesForAccount.Count.ShouldBe(2);
            entriesForAccount[0].Amount.ShouldBe(25000.00m);
            entriesForAccount[1].Amount.ShouldBe(2500.00m);
            entriesForAccount.Sum(x => x.Amount).ShouldBe(27500.00m);

            var equityCategoryId = await db.Categories
                .Where(c => c.Name == SystemNames.OpeningBalanceCategory)
                .Select(c => c.Id)
                .SingleAsync();
            var equitySum = await db.Postings
                .Where(p => p.EntryId == entriesForAccount[1].Id && p.CategoryId == equityCategoryId)
                .SumAsync(p => p.Amount);
            equitySum.ShouldBe(-2500.00m);
        }

        // Archive test
        using var archiveResponse = await harness.Client.PatchAsJsonAsync($"/api/accounts/{zeroAcc.Id}", new { archived = true });
        archiveResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        var activeList = await harness.Client.GetFromJsonAsync<List<AccountDto>>("/api/accounts");
        activeList!.ShouldNotContain(a => a.Id == zeroAcc.Id);

        var allList = await harness.Client.GetFromJsonAsync<List<AccountDto>>("/api/accounts?includeArchived=true");
        allList!.ShouldContain(a => a.Id == zeroAcc.Id && a.Archived);

        LogScan.AssertClean(harness.LogSink, [bankName, "25000.00", "27500.00"]);
    }

    [Fact]
    public async Task Categories_enforce_nesting_system_protection_and_applies_from_on_bucket_changes()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var initialCategories = await harness.Client.GetFromJsonAsync<List<CategoryDto>>("/api/categories");
        initialCategories.ShouldNotBeNull();
        initialCategories.Count.ShouldBe(30);

        // System category cannot be renamed or archived
        var unclassified = initialCategories.Single(c => c.Name == SystemNames.UnclassifiedCategory);
        using var renameSys = await harness.Client.PatchAsJsonAsync($"/api/categories/{unclassified.Id}", new { name = "Renamed" });
        renameSys.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var archiveSys = await harness.Client.PatchAsJsonAsync($"/api/categories/{unclassified.Id}", new { archived = true });
        archiveSys.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Create custom category and child (1 level OK, 2 levels rejected)
        const string parentName = "Custom Travel Parent";
        using var createParent = await harness.Client.PostAsJsonAsync("/api/categories", new
        {
            kind = "expense",
            name = parentName,
            defaultBucket = "want",
        });
        createParent.StatusCode.ShouldBe(HttpStatusCode.Created);
        var parent = await createParent.Content.ReadFromJsonAsync<CategoryDto>();

        using var createChild = await harness.Client.PostAsJsonAsync("/api/categories", new
        {
            kind = "expense",
            name = "Custom Flights",
            parentId = parent!.Id,
            defaultBucket = "want",
        });
        createChild.StatusCode.ShouldBe(HttpStatusCode.Created);
        var child = await createChild.Content.ReadFromJsonAsync<CategoryDto>();
        child!.ParentId.ShouldBe(parent.Id);

        using var createGrandchild = await harness.Client.PostAsJsonAsync("/api/categories", new
        {
            kind = "expense",
            name = "Custom Domestic Flights",
            parentId = child.Id,
            defaultBucket = "want",
        });
        createGrandchild.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Changing defaultBucket without appliesFrom property MUST fail (D-060)
        using var missingAppliesFrom = await harness.Client.PatchAsJsonAsync($"/api/categories/{child.Id}", new
        {
            defaultBucket = "need",
        });
        missingAppliesFrom.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Changing defaultBucket with explicit null appliesFrom succeeds
        using var explicitNullApplies = await harness.Client.PatchAsync(
            $"/api/categories/{child.Id}",
            new StringContent("""{"defaultBucket":"need","appliesFrom":null}""", Encoding.UTF8, "application/json"));
        explicitNullApplies.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updatedChild = await explicitNullApplies.Content.ReadFromJsonAsync<CategoryDto>();
        updatedChild!.DefaultBucket.ShouldBe("need");

        // Changing defaultBucket with specific date YYYY-MM-DD also succeeds
        using var datedApplies = await harness.Client.PatchAsJsonAsync($"/api/categories/{child.Id}", new
        {
            defaultBucket = "want",
            appliesFrom = "2026-05-01",
        });
        datedApplies.StatusCode.ShouldBe(HttpStatusCode.OK);
        var datedUpdated = await datedApplies.Content.ReadFromJsonAsync<CategoryDto>();
        datedUpdated!.DefaultBucket.ShouldBe("want");

        LogScan.AssertClean(harness.LogSink, [parentName, "Custom Flights"]);
    }

    [Fact]
    public async Task Accounts_allow_fixing_opening_mistakes_and_deleting_when_unused_while_guarding_used_accounts()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        // 1. Create an unused account with wrong kind, institution, masked digits, start date, and opening balance.
        const string initialName = "Mistake Savings Account";
        const string fixedName = "Fixed Pulse Card";
        using var createResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = initialName,
            institution = Institutions.Sbi,
            maskedIdentifier = "9999",
            openingDate = "2026-11-01",
            openingBalance = "5000.00",
        });
        createResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await createResp.Content.ReadFromJsonAsync<AccountDto>())!;
        created.CanDelete.ShouldBeTrue();

        // Clearing maskedIdentifier on a required kind (savings/credit_card/fd/rd/loan) is rejected.
        using (var clearBlockedResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{created.Id}", new
        {
            kind = AccountKinds.CreditCard,
            maskedIdentifier = "",
        }))
        {
            clearBlockedResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Fix every setup mistake on the unused account: kind, institution, name, masked digits, earlier start date, negative card opening.
        using var patchUnusedResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{created.Id}", new
        {
            kind = AccountKinds.CreditCard,
            name = fixedName,
            institution = Institutions.SbiCard,
            maskedIdentifier = "8888",
            openingDate = "2026-10-05",
            openingBalance = "-12500.00",
            statementDueDay = 25,
        });
        patchUnusedResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updatedUnused = (await patchUnusedResp.Content.ReadFromJsonAsync<AccountDto>())!;
        updatedUnused.Kind.ShouldBe(AccountKinds.CreditCard);
        updatedUnused.Name.ShouldBe(fixedName);
        updatedUnused.Institution.ShouldBe(Institutions.SbiCard);
        updatedUnused.MaskedIdentifier.ShouldBe("8888");
        updatedUnused.OpeningDate.ShouldBe("2026-10-05");
        updatedUnused.OpeningBalance.ShouldBe("-12500.00");
        updatedUnused.Balance.ShouldBe("-12500.00");
        updatedUnused.StatementDueDay.ShouldBe(25);
        updatedUnused.CanDelete.ShouldBeTrue();

        // Existing opening balance entries moved cleanly to the corrected openingDate.
        await using (var db = dbOwner.CreateContext())
        {
            var dates = await db.Entries
                .AsNoTracking()
                .Where(e => e.Kind == EntryKinds.OpeningBalance
                    && db.Postings.Any(p => p.EntryId == e.Id && p.AccountId == created.Id))
                .Select(static e => e.EntryDate)
                .ToListAsync();
            dates.ShouldNotBeEmpty();
            dates.All(d => d == new DateOnly(2026, 10, 5)).ShouldBeTrue();
        }

        // Delete the unused account (despite non-zero opening entries) -> 204 NoContent and rows gone.
        using var deleteUnusedResp = await harness.Client.DeleteAsync($"/api/accounts/{created.Id}");
        deleteUnusedResp.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var afterDeleteGet = await harness.Client.GetAsync($"/api/accounts/{created.Id}");
        afterDeleteGet.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await using (var db = dbOwner.CreateContext())
        {
            (await db.Accounts.AnyAsync(a => a.Id == created.Id)).ShouldBeFalse();
            (await db.Postings.AnyAsync(p => p.AccountId == created.Id)).ShouldBeFalse();
        }

        // 2. Create a used account (with a manual spend entry and a closed month) and verify guards.
        const string usedName = "Used Checking Account";
        using var usedCreateResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = usedName,
            institution = Institutions.Sbi,
            maskedIdentifier = "4455",
            openingDate = "2026-10-01",
            openingBalance = "10000.00",
        });
        usedCreateResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var usedAcc = (await usedCreateResp.Content.ReadFromJsonAsync<AccountDto>())!;

        using var spendResp = await harness.Client.PostAsJsonAsync("/api/entries", new
        {
            entryDate = "2026-10-15",
            kind = EntryKinds.Spend,
            description = "Grocery test purchase",
            postings = new object[]
            {
                new { accountId = usedAcc.Id, amount = "-500.00" },
                new { categoryId = 11, amount = "500.00" },
            },
        });
        spendResp.StatusCode.ShouldBe(HttpStatusCode.Created);

        var fetchedUsed = (await harness.Client.GetFromJsonAsync<AccountDto>($"/api/accounts/{usedAcc.Id}"))!;
        fetchedUsed.CanDelete.ShouldBeFalse();

        // Deleting used account returns 409 account_in_use.
        using var deleteUsedResp = await harness.Client.DeleteAsync($"/api/accounts/{usedAcc.Id}");
        deleteUsedResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using (var errDoc = JsonDocument.Parse(await deleteUsedResp.Content.ReadAsStringAsync()))
        {
            errDoc.RootElement.GetProperty("code").GetString().ShouldBe("account_in_use");
        }

        // Changing kind/institution/currency on used account returns 409 account_in_use.
        using var changeKindResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{usedAcc.Id}", new
        {
            kind = AccountKinds.Cash,
        });
        changeKindResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Moving openingDate AFTER earliest activity (2026-10-15) returns 409 opening_date_after_activity.
        using var badDateAfterResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{usedAcc.Id}", new
        {
            openingDate = "2026-10-20",
        });
        badDateAfterResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using (var errDoc = JsonDocument.Parse(await badDateAfterResp.Content.ReadAsStringAsync()))
        {
            errDoc.RootElement.GetProperty("code").GetString().ShouldBe("opening_date_after_activity");
        }

        // Moving openingDate BEFORE earliest activity (2026-09-25) succeeds and aligns opening entries.
        using var moveEarlierResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{usedAcc.Id}", new
        {
            openingDate = "2026-09-25",
        });
        moveEarlierResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var movedUsed = (await moveEarlierResp.Content.ReadFromJsonAsync<AccountDto>())!;
        movedUsed.OpeningDate.ShouldBe("2026-09-25");

        LogScan.AssertClean(harness.LogSink, [initialName, fixedName, usedName, "5000.00", "12500.00", "10000.00"]);
    }

    [Fact]
    public async Task Masked_identifier_is_required_for_bank_accounts_and_unique_per_institution_including_archived()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        // Missing or blank last 4 digits rejected for savings, credit_card, fd, rd, loan.
        foreach (var kind in new[] { AccountKinds.Savings, AccountKinds.CreditCard, AccountKinds.Fd, AccountKinds.Rd, AccountKinds.Loan })
        {
            using var missingResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
            {
                kind,
                name = $"Missing Digits {kind}",
                institution = Institutions.Sbi,
                openingDate = "2026-04-01",
                maturityDate = kind is AccountKinds.Fd or AccountKinds.Rd ? "2027-04-01" : null,
                openingBalance = "0.00",
            });
            missingResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // Optional last 4 digits allowed for cash / investment / epf / ppf / us_broker / money_lent.
        using var cashResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Cash,
            name = "Wallet Without Digits",
            institution = Institutions.Self,
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        });
        cashResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var cashAccount = (await cashResp.Content.ReadFromJsonAsync<AccountDto>())!;

        // Changing cash -> savings without providing maskedIdentifier is rejected.
        using var upgradeBlocked = await harness.Client.PatchAsJsonAsync($"/api/accounts/{cashAccount.Id}", new
        {
            kind = AccountKinds.Savings,
            institution = Institutions.Sbi,
        });
        upgradeBlocked.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Create SBI savings ending in 1234 and archive it.
        const string archivedName = "Old SBI Savings";
        using var oldSbiResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = archivedName,
            institution = Institutions.Sbi,
            maskedIdentifier = "1234",
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        });
        oldSbiResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var oldSbi = (await oldSbiResp.Content.ReadFromJsonAsync<AccountDto>())!;

        using (var archiveResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{oldSbi.Id}", new { archived = true }))
        {
            archiveResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // Creating another SBI account with 1234 is blocked (409) even though the existing one is archived.
        using (var dupArchivedResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Fd,
            name = "Duplicate SBI FD",
            institution = Institutions.Sbi,
            maskedIdentifier = "1234",
            openingDate = "2026-05-01",
            maturityDate = "2027-05-01",
            openingBalance = "0.00",
        }))
        {
            dupArchivedResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            using var errDoc = JsonDocument.Parse(await dupArchivedResp.Content.ReadAsStringAsync());
            errDoc.RootElement.GetProperty("code").GetString().ShouldBe("conflict");
            var detail = errDoc.RootElement.GetProperty("detail").GetString()!;
            detail.ShouldContain("archived");
            detail.ShouldContain(archivedName);
        }

        // Same last 4 digits at a DIFFERENT institution (Axis) succeeds.
        using var axisResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.CreditCard,
            name = "Axis Card 1234",
            institution = Institutions.Axis,
            maskedIdentifier = "1234",
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        });
        axisResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var axisCard = (await axisResp.Content.ReadFromJsonAsync<AccountDto>())!;

        // Create second SBI savings with 5678, then try patching it to 1234 -> 409 Conflict.
        using var secondSbiResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "Second SBI Savings",
            institution = Institutions.Sbi,
            maskedIdentifier = "5678",
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        });
        secondSbiResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var secondSbi = (await secondSbiResp.Content.ReadFromJsonAsync<AccountDto>())!;

        using (var patchDupResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{secondSbi.Id}", new
        {
            maskedIdentifier = "1234",
        }))
        {
            patchDupResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        // Changing institution of Axis 1234 card to SBI (colliding with archived SBI 1234) -> 409 Conflict.
        using (var patchInstDupResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{axisCard.Id}", new
        {
            institution = Institutions.Sbi,
        }))
        {
            patchInstDupResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        LogScan.AssertClean(harness.LogSink, [archivedName, "Axis Card 1234", "Second SBI Savings"]);
    }

    [Fact]
    public async Task Money_lent_loan_group_validation_update_and_zero_balance_archive_flow()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        // 1. Reject loanGroup on non-money_lent accounts and > 60 chars.
        using (var badKindResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "Savings With Loan Group",
            loanGroup = "Friend loan",
            institution = Institutions.Sbi,
            maskedIdentifier = "2233",
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        }))
        {
            badKindResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var tooLongResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.MoneyLent,
            name = "Too Long Group Person",
            loanGroup = new string('x', 61),
            institution = Institutions.Self,
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        }))
        {
            tooLongResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // 2. Create savings funding account + grouped loan parties.
        using var bankResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "SBI Loan Source",
            institution = Institutions.Sbi,
            maskedIdentifier = "3344",
            openingDate = "2026-04-01",
            openingBalance = "10000.00",
        });
        bankResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var bank = (await bankResp.Content.ReadFromJsonAsync<AccountDto>())!;

        const string personAName = "Loan Party Alpha";
        using var personAResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.MoneyLent,
            name = personAName,
            loanGroup = "  Friend loan  ",
            institution = Institutions.Self,
            openingDate = "2026-04-01",
            openingBalance = "1500.00",
        });
        personAResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var personA = (await personAResp.Content.ReadFromJsonAsync<AccountDto>())!;
        personA.LoanGroup.ShouldBe("Friend loan");
        personA.Balance.ShouldBe("1500.00");

        // Reject setting loanGroup on a savings account via PATCH.
        using (var badPatchResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{bank.Id}", new
        {
            loanGroup = "Family loan",
        }))
        {
            badPatchResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // 3. Cannot archive while balance is non-zero (409 account_balance_not_zero).
        using (var archiveBlockedResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{personA.Id}", new
        {
            archived = true,
        }))
        {
            archiveBlockedResp.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            using var errDoc = JsonDocument.Parse(await archiveBlockedResp.Content.ReadAsStringAsync());
            errDoc.RootElement.GetProperty("code").GetString().ShouldBe("account_balance_not_zero");
        }

        // 4. Update group (Friend loan -> Family loan) and clear back cleanly.
        using (var moveGroupResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{personA.Id}", new
        {
            loanGroup = "Family loan",
        }))
        {
            moveGroupResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var moved = (await moveGroupResp.Content.ReadFromJsonAsync<AccountDto>())!;
            moved.LoanGroup.ShouldBe("Family loan");
        }

        // 5. Repay 1500.00 via manual transfer to bank -> balance becomes 0.00 -> archive + unarchive succeed.
        using (var repayResp = await harness.Client.PostAsJsonAsync("/api/entries", new
        {
            entryDate = "2026-04-15",
            kind = EntryKinds.Transfer,
            description = "Loan repaid",
            postings = new object[]
            {
                new { accountId = personA.Id, amount = "-1500.00" },
                new { accountId = bank.Id, amount = "1500.00" },
            },
        }))
        {
            repayResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        using (var archiveOkResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{personA.Id}", new
        {
            archived = true,
        }))
        {
            archiveOkResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var archived = (await archiveOkResp.Content.ReadFromJsonAsync<AccountDto>())!;
            archived.Archived.ShouldBeTrue();
            archived.Balance.ShouldBe("0.00");
        }

        using (var unarchiveResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{personA.Id}", new
        {
            archived = false,
        }))
        {
            unarchiveResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await unarchiveResp.Content.ReadFromJsonAsync<AccountDto>())!.Archived.ShouldBeFalse();
        }

        // 6. Unused money_lent account cleared of loanGroup when kind switches to cash.
        using var unusedLoanResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.MoneyLent,
            name = "Unused Loan Switch",
            loanGroup = "Friend loan",
            institution = Institutions.Self,
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        });
        unusedLoanResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var unusedLoan = (await unusedLoanResp.Content.ReadFromJsonAsync<AccountDto>())!;
        unusedLoan.LoanGroup.ShouldBe("Friend loan");

        using (var switchKindResp = await harness.Client.PatchAsJsonAsync($"/api/accounts/{unusedLoan.Id}", new
        {
            kind = AccountKinds.Cash,
        }))
        {
            switchKindResp.StatusCode.ShouldBe(HttpStatusCode.OK);
            var switched = (await switchKindResp.Content.ReadFromJsonAsync<AccountDto>())!;
            switched.Kind.ShouldBe(AccountKinds.Cash);
            switched.LoanGroup.ShouldBeNull();
        }

        LogScan.AssertClean(harness.LogSink, [personAName, "Friend loan", "Family loan", "1500.00"]);
    }
}
