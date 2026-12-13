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
}
