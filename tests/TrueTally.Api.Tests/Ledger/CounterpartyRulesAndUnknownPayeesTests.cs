using System.Net;
using System.Net.Http.Json;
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
using TrueTally.Data;
using TrueTally.Jobs;

namespace TrueTally.Api.Tests.Ledger;

public sealed class CounterpartyRulesAndUnknownPayeesTests
{
    [Fact]
    public async Task Counterparty_rules_enforce_precedence_preview_applies_from_scope_and_salary_clearing()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var sbiId = await CreateAccountAsync(harness.Client, "SBI Main", AccountKinds.Savings, Institutions.Sbi, "7730");

        var pdfBytes = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7730",
            opening: 50000.00m,
            rows:
            [
                ("01-11-26", "NEFT ACME PAYROLL", "-", 80000.00m, 0m, 130000.00m),
                ("05-11-26", "UPI/DR/100000000011/SWIGGY/ICIC/swiggy@ic/Food1", "-", 0m, 300.00m, 129700.00m),
                ("15-11-26", "UPI/DR/100000000012/SWIGGY/ICIC/swiggy@icici/Food2", "-", 0m, 500.00m, 129200.00m),
                ("20-11-26", "UPI/DR/100000000013/SWIGGY/ICIC/swiggy@icici/Food3", "-", 0m, 700.00m, 128500.00m),
            ],
            closingDate: "30-11-26",
            closing: 128500.00m);

        await UploadParseAndCommitAsync(harness, pdfBytes, "sbi-rules.pdf", sbiId);

        var linesBefore = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={sbiId}"))!.Items;
        linesBefore.Count.ShouldBe(4);

        // Manually label the 20-11 Swiggy line as Dining out (22, want): manual must win over any rule!
        var nov20Line = linesBefore.Single(l => l.PostingDate == "2026-11-20");
        var manualResp = await harness.Client.PutAsJsonAsync(
            $"/api/lines/{sbiId}/{nov20Line.LineKey}/label",
            new { entryKind = "spend", categoryId = 22, bucket = "want" });
        manualResp.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Create Swiggy merchant counterparty (Food delivery = 23) and preview rule effective from 2026-11-10.
        var swiggyCp = await CreateCounterpartyAsync(harness.Client, new
        {
            displayName = "Swiggy",
            kind = "merchant",
            defaultCategoryId = 23,
            defaultBucket = "want",
            defaultEntryKind = "spend",
        });

        var previewResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules/preview", new
        {
            counterpartyId = swiggyCp.Id,
            matchField = "vpa_prefix",
            pattern = "swiggy@",
            appliesFrom = "2026-11-10",
            priority = 100,
        });
        previewResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var preview = await previewResp.Content.ReadFromJsonAsync<RulePreviewDto>();
        preview.ShouldNotBeNull();
        // Matches 15-11 (500) and 20-11 (700); 05-11 is before appliesFrom; 20-11 is overriddenByManual!
        preview.MatchedLines.ShouldBe(2);
        preview.MatchedAmount.ShouldBe("1200.00");
        preview.OverriddenByManual.ShouldBe(1);

        // Create rule with appliesFrom = 2026-11-10.
        var ruleResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
        {
            counterpartyId = swiggyCp.Id,
            matchField = "vpa_prefix",
            pattern = "swiggy@",
            appliesFrom = "2026-11-10",
            priority = 100,
        });
        ruleResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var lowPrioRule = await ruleResp.Content.ReadFromJsonAsync<CounterpartyRuleDto>();

        var linesAfterRule = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={sbiId}"))!.Items;
        // 05-11 stays unclassified (before appliesFrom)
        linesAfterRule.Single(l => l.PostingDate == "2026-11-05").LabelSource.ShouldBe("none");
        linesAfterRule.Single(l => l.PostingDate == "2026-11-05").EntryKind.ShouldBe(EntryKinds.Unclassified);
        // 15-11 gets rule classification (Food delivery = 23)
        var nov15After = linesAfterRule.Single(l => l.PostingDate == "2026-11-15");
        nov15After.LabelSource.ShouldBe("rule");
        nov15After.RuleId.ShouldBe(lowPrioRule!.Id);
        nov15After.CategoryId.ShouldBe(23);
        // 20-11 keeps manual label (Dining out = 22)
        var nov20After = linesAfterRule.Single(l => l.PostingDate == "2026-11-20");
        nov20After.LabelSource.ShouldBe("manual");
        nov20After.CategoryId.ShouldBe(22);

        // Higher-priority rule (priority 50) for Groceries (11) beats priority 100 on 15-11.
        var groceryCp = await CreateCounterpartyAsync(harness.Client, new
        {
            displayName = "Swiggy Instamart",
            kind = "merchant",
            defaultCategoryId = 11,
            defaultBucket = "need",
            defaultEntryKind = "spend",
        });
        var highPrioResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
        {
            counterpartyId = groceryCp.Id,
            matchField = "vpa_exact",
            pattern = "swiggy@icici",
            appliesFrom = (string?)null,
            priority = 50,
        });
        highPrioResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var highPrioRule = await highPrioResp.Content.ReadFromJsonAsync<CounterpartyRuleDto>();

        var linesAfterHighPrio = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={sbiId}"))!.Items;
        var nov15High = linesAfterHighPrio.Single(l => l.PostingDate == "2026-11-15");
        nov15High.RuleId.ShouldBe(highPrioRule!.Id);
        nov15High.CategoryId.ShouldBe(11);

        // Clearing manual label on 20-11 lets the winning rule (priority 50) apply immediately!
        var clearResp = await harness.Client.DeleteAsync($"/api/lines/{sbiId}/{nov20Line.LineKey}/label");
        clearResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var nov20Cleared = await clearResp.Content.ReadFromJsonAsync<LineDto>();
        nov20Cleared!.LabelSource.ShouldBe("rule");
        nov20Cleared.RuleId.ShouldBe(highPrioRule.Id);
        nov20Cleared.CategoryId.ShouldBe(11);

        // Retiring priority-50 rule falls back to priority-100 rule (23).
        var retireResp = await harness.Client.DeleteAsync($"/api/counterparty-rules/{highPrioRule.Id}");
        retireResp.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var linesAfterRetire = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={sbiId}"))!.Items;
        linesAfterRetire.Single(l => l.PostingDate == "2026-11-15").RuleId.ShouldBe(lowPrioRule.Id);
        linesAfterRetire.Single(l => l.PostingDate == "2026-11-15").CategoryId.ShouldBe(23);

        // Employer counterparty + rule routes salary credit to Salary clearing (D-056) and counts in IncomeBase.
        var employerCp = await CreateCounterpartyAsync(harness.Client, new
        {
            displayName = "Acme Corp",
            kind = "employer",
            defaultEntryKind = "income",
        });
        var salaryRuleResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
        {
            counterpartyId = employerCp.Id,
            matchField = "descriptor_contains",
            pattern = "ACME PAYROLL",
            direction = "C",
            appliesFrom = (string?)null,
            priority = 100,
        });
        salaryRuleResp.StatusCode.ShouldBe(HttpStatusCode.Created);

        var novSpending = await harness.Client.GetFromJsonAsync<MonthlySpendingDto>("/api/analytics/spending?month=2026-11");
        novSpending!.IncomeBase.ShouldBe("80000.00");

        // Verify ruled vs unlabelled lineState filters.
        var ruledLines = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={sbiId}&labelState=ruled");
        ruledLines!.Items.Count.ShouldBe(3);
        var unlabelledLines = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={sbiId}&labelState=unlabelled");
        unlabelledLines!.Items.Count.ShouldBe(1);
        unlabelledLines.Items[0].PostingDate.ShouldBe("2026-11-05");

        LogScan.AssertClean(harness.LogSink, ["SWIGGY", "ACME PAYROLL"]);
    }

    [Fact]
    public async Task Unknown_payees_groups_fixture_lines_and_handles_truncated_names_and_mandate_refs()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var sbiId = await CreateAccountAsync(harness.Client, "SBI Unknown Test", AccountKinds.Savings, Institutions.Sbi, "7731");
        var axisId = await CreateAccountAsync(harness.Client, "Axis Unknown Test", AccountKinds.Savings, Institutions.Axis, "8831");

        var sbiPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7731",
            opening: 20000.00m,
            rows:
            [
                ("01-11-26", "UPI/DR/200000000001/ALPHA STORE/SBIN/alpha@ok/Tea", "-", 0m, 150.00m, 19850.00m),
                ("02-11-26", "ACHDr MANDATE777 SHORT NAME", "-", 0m, 2500.00m, 17350.00m),
                ("03-11-26", "IMPS/300000000001/BETA PHARMAC", "-", 0m, 400.00m, 16950.00m),
                ("04-11-26", "UPI/DR/200000000002/GAMMA/SBIN/gamma@ok/Skip", "-", 0m, 900.00m, 16050.00m),
            ],
            closingDate: "30-11-26",
            closing: 16050.00m);
        await UploadParseAndCommitAsync(harness, sbiPdf, "sbi-unknown.pdf", sbiId);

        var axisPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX8831",
            opening: 20000.00m,
            rows:
            [
                ("05-11-26", "UPI/DR/200000000003/ALPHA STORE PVT/SBIN/alpha@okaxis/Coffee", "-", 0m, 250.00m, 19750.00m),
                ("06-11-26", "ACHDr MANDATE777 SHORT NAME LONGER VERSION", "-", 0m, 2500.00m, 17250.00m),
                ("07-11-26", "IMPS/300000000002/BETA PHARMACY LIMITED", "-", 0m, 600.00m, 16650.00m),
            ],
            closingDate: "30-11-26",
            closing: 16650.00m);
        await UploadParseAndCommitAsync(harness, axisPdf, "axis-unknown.pdf", axisId);

        // Mark GAMMA as decide_later -> must disappear from unknown-payees!
        var gammaLine = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={sbiId}"))!
            .Items.Single(l => l.Description.Contains("GAMMA"));
        (await harness.Client.PutAsJsonAsync($"/api/lines/{sbiId}/{gammaLine.LineKey}/label", new { decideLater = true }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var groups = await harness.Client.GetFromJsonAsync<List<UnknownPayeeGroupDto>>("/api/review/unknown-payees");
        groups.ShouldNotBeNull();
        groups.Count.ShouldBe(3);

        // Largest total first: MANDATE777 (5000.00) -> BETA PHARMA (1000.00) -> alpha@ (400.00)
        groups[0].MatchField.ShouldBe(RuleMatchFields.ReferenceExact);
        groups[0].Pattern.ShouldBe("MANDATE777");
        groups[0].LineCount.ShouldBe(2);
        groups[0].TotalOut.ShouldBe("5000.00");

        groups[1].MatchField.ShouldBe(RuleMatchFields.NamePrefix);
        groups[1].LineCount.ShouldBe(2);
        groups[1].TotalOut.ShouldBe("1000.00");

        groups[2].MatchField.ShouldBe(RuleMatchFields.VpaPrefix);
        groups[2].Pattern.ShouldBe("alpha@");
        groups[2].LineCount.ShouldBe(2);
        groups[2].TotalOut.ShouldBe("400.00");

        LogScan.AssertClean(harness.LogSink, ["ALPHA STORE", "MANDATE777", "BETA PHARMACY"]);
    }

    [Fact]
    public async Task Preview_rule_returns_all_matching_lines_beyond_twenty()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var sbiId = await CreateAccountAsync(harness.Client, "SBI Main", AccountKinds.Savings, Institutions.Sbi, "7732");

        var rows = new List<(string Date, string Desc, string Ref, decimal Credit, decimal Debit, decimal Balance)>();
        var balance = 50000.00m;
        for (var i = 1; i <= 25; i++)
        {
            balance -= 100.00m;
            rows.Add((
                $"{i:00}-11-26",
                $"UPI/DR/{100000000100L + i}/SWIGGY/ICIC/swiggy@icici/Order{i}",
                "-",
                0m,
                100.00m,
                balance));
        }

        var pdfBytes = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7732",
            opening: 50000.00m,
            rows: rows,
            closingDate: "30-11-26",
            closing: balance);

        await UploadParseAndCommitAsync(harness, pdfBytes, "sbi-preview-all.pdf", sbiId);

        var cp = await CreateCounterpartyAsync(harness.Client, new
        {
            displayName = "Swiggy",
            kind = "merchant",
            defaultCategoryId = 23,
            defaultBucket = "want",
            defaultEntryKind = "spend",
        });

        var previewResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules/preview", new
        {
            counterpartyId = cp.Id,
            matchField = "vpa_prefix",
            pattern = "swiggy@",
            appliesFrom = (string?)null,
            priority = 100,
        });
        previewResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var preview = await previewResp.Content.ReadFromJsonAsync<RulePreviewDto>();
        preview.ShouldNotBeNull();
        preview.MatchedLines.ShouldBe(25);
        preview.Sample.Count.ShouldBe(25);
    }

    [Fact]
    public async Task Lines_and_unknown_payees_support_multi_account_polarity_and_chained_search_clauses()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var acc1 = await CreateAccountAsync(harness.Client, "SBI One", AccountKinds.Savings, Institutions.Sbi, "8801");
        var acc2 = await CreateAccountAsync(harness.Client, "SBI Two", AccountKinds.Savings, Institutions.Sbi, "8802");
        var acc3 = await CreateAccountAsync(harness.Client, "SBI Three", AccountKinds.Savings, Institutions.Sbi, "8803");

        await UploadParseAndCommitAsync(
            harness,
            DocumentEndpointsTests.BuildSyntheticSbiPdf(
                maskedAccount: "XXXXXXX8801",
                opening: 10000.00m,
                rows:
                [
                    ("05-11-26", "UPI/DR/100000000201/NETFLIX/ICIC/netflix@icici/Monthly", "-", 0m, 499.00m, 9501.00m),
                    ("06-11-26", "UPI/CR/100000000202/NETFLIX/ICIC/netflix@icici/Refund", "-", 499.00m, 0m, 10000.00m),
                ],
                closingDate: "30-11-26",
                closing: 10000.00m),
            "acc1.pdf",
            acc1);

        await UploadParseAndCommitAsync(
            harness,
            DocumentEndpointsTests.BuildSyntheticSbiPdf(
                maskedAccount: "XXXXXXX8802",
                opening: 10000.00m,
                rows:
                [
                    ("07-11-26", "UPI/DR/100000000203/SPOTIFY/ICIC/spotify@icici/Music", "-", 0m, 199.00m, 9801.00m),
                    ("08-11-26", "UPI/DR/100000000204/ZOMATO/ICIC/zomato@icici/Dinner", "-", 0m, 350.00m, 9451.00m),
                ],
                closingDate: "30-11-26",
                closing: 9451.00m),
            "acc2.pdf",
            acc2);

        await UploadParseAndCommitAsync(
            harness,
            DocumentEndpointsTests.BuildSyntheticSbiPdf(
                maskedAccount: "XXXXXXX8803",
                opening: 10000.00m,
                rows:
                [
                    ("09-11-26", "UPI/DR/100000000205/NETFLIX/ICIC/netflix@icici/Monthly", "-", 0m, 499.00m, 9501.00m),
                ],
                closingDate: "30-11-26",
                closing: 9501.00m),
            "acc3.pdf",
            acc3);

        // Chained search: (NETFLIX && Monthly) || SPOTIFY, filtered to acc1 + acc2 and debit polarity.
        var clausesJson = Uri.EscapeDataString(JsonSerializer.Serialize(new object[]
        {
            new { term = "NETFLIX" },
            new { term = "Monthly", join = "and" },
            new { term = "SPOTIFY", join = "or" },
        }));

        var linesResp = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountIds={acc1},{acc2}&direction=D&searchClauses={clausesJson}");
        linesResp.ShouldNotBeNull();
        linesResp.Items.Count.ShouldBe(2);
        linesResp.Items.Select(static l => l.AccountId).Order().ShouldBe([acc1, acc2]);
        linesResp.Items.ShouldAllBe(static l => l.Direction == "D");

        // Same filters on unknown-payees: excludes acc3, excludes CR refund, excludes ZOMATO.
        var groups = await harness.Client.GetFromJsonAsync<List<UnknownPayeeGroupDto>>(
            $"/api/review/unknown-payees?accountIds={acc1},{acc2}&direction=D&searchClauses={clausesJson}");
        groups.ShouldNotBeNull();
        groups.Count.ShouldBe(2);
        groups.Select(static g => g.Pattern).Order().ShouldBe(["netflix@", "spotify@"]);

        // Min/max amount range filter on both /api/lines and /api/review/unknown-payees.
        var rangeLines = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            "/api/lines?minAmount=200.00&maxAmount=400.00&sortBy=amount&sortDir=asc");
        rangeLines.ShouldNotBeNull();
        rangeLines.Items.Count.ShouldBe(1);
        rangeLines.Items[0].Amount.ShouldBe("350.00");

        var rangeGroups = await harness.Client.GetFromJsonAsync<List<UnknownPayeeGroupDto>>(
            "/api/review/unknown-payees?minAmount=200.00&maxAmount=400.00");
        rangeGroups.ShouldNotBeNull();
        rangeGroups.Count.ShouldBe(1);
        rangeGroups[0].Pattern.ShouldBe("zomato@");

        // Sort /api/lines by amount ascending (debits have negative signed value, so -499 < -350 < -199 < +499).
        var sortedAsc = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountIds={acc1},{acc2}&sortBy=amount&sortDir=asc");
        sortedAsc.ShouldNotBeNull();
        sortedAsc.Items.Select(static l => (l.Direction, l.Amount)).ShouldBe([
            ("D", "499.00"),
            ("D", "350.00"),
            ("D", "199.00"),
            ("C", "499.00"),
        ]);
    }

    [Fact]
    public async Task Rule_with_exact_amount_matches_only_transactions_with_that_exact_amount()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var axisId = await CreateAccountAsync(harness.Client, "Axis Main", AccountKinds.Savings, Institutions.Axis, "4401");
        await UploadParseAndCommitAsync(
            harness,
            DocumentEndpointsTests.BuildSyntheticSbiPdf(
                maskedAccount: "XXXXXXX4401",
                opening: 10000.00m,
                rows:
                [
                    ("05-11-26", "UPI/DR/100000000301/NETFLIX/ICIC/netflix@icici/Monthly", "-", 0m, 499.00m, 9501.00m),
                    ("12-11-26", "UPI/DR/100000000302/NETFLIX/ICIC/netflix@icici/Upgrade", "-", 0m, 649.00m, 8852.00m),
                ],
                closingDate: "30-11-26",
                closing: 8852.00m),
            "netflix-amounts.pdf",
            axisId);

        var cp = await CreateCounterpartyAsync(harness.Client, new
        {
            displayName = "Netflix",
            kind = "merchant",
            defaultCategoryId = 25,
            defaultBucket = "want",
            defaultEntryKind = "spend",
        });

        var previewResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules/preview", new
        {
            counterpartyId = cp.Id,
            matchField = "descriptor_contains",
            pattern = "NETFLIX",
            amount = "499.00",
            appliesFrom = (string?)null,
            priority = 100,
        });
        previewResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var preview = await previewResp.Content.ReadFromJsonAsync<RulePreviewDto>();
        preview.ShouldNotBeNull();
        preview.MatchedLines.ShouldBe(1);
        preview.Sample[0].Amount.ShouldBe("499.00");

        var ruleResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
        {
            counterpartyId = cp.Id,
            matchField = "descriptor_contains",
            pattern = "NETFLIX",
            amount = "499.00",
            appliesFrom = (string?)null,
            priority = 100,
        });
        ruleResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var createdRule = await ruleResp.Content.ReadFromJsonAsync<CounterpartyRuleDto>();
        createdRule.ShouldNotBeNull();
        createdRule.Amount.ShouldBe("499.00");

        var lines = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={axisId}"))!.Items;
        lines.Single(l => l.Amount == "499.00").LabelSource.ShouldBe("rule");
        lines.Single(l => l.Amount == "649.00").LabelSource.ShouldBe("none");
    }

    [Fact]
    public async Task Split_rules_enforce_percent_only_without_amount_lock_and_auto_derive_mixed_subscription_plus_friend_loans()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var sbiId = await CreateAccountAsync(harness.Client, "Split Rules SBI", AccountKinds.Savings, Institutions.Sbi, "7711");
        var friend1Id = await CreateAccountAsync(harness.Client, "Friend A", AccountKinds.MoneyLent, Institutions.Self, "");
        var friend2Id = await CreateAccountAsync(harness.Client, "Friend B", AccountKinds.MoneyLent, Institutions.Self, "");
        var friend3Id = await CreateAccountAsync(harness.Client, "Friend C", AccountKinds.MoneyLent, Institutions.Self, "");
        var friend4Id = await CreateAccountAsync(harness.Client, "Friend D", AccountKinds.MoneyLent, Institutions.Self, "");

        var dbFactory = harness.Services.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>();
        int subscriptionsCatId;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            subscriptionsCatId = (await db.Categories.FirstAsync(c => c.Kind == CategoryKinds.Expense)).Id;
        }

        var cp = await CreateCounterpartyAsync(harness.Client, new
        {
            displayName = "Apple iCloud",
            kind = CounterpartyKinds.Merchant,
            defaultCategoryId = subscriptionsCatId,
            defaultEntryKind = EntryKinds.Spend,
        });

        // Import one ₹500.00 iCloud debit + one ₹333.33 unlocked split test debit.
        var pdfBytes = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7711",
            opening: 20000.00m,
            rows:
            [
                ("05-12-26", "UPI/P2M/910000000001/APPLE ICLOUD/apple@upi", "910000000001", 0m, 500.00m, 19500.00m),
                ("06-12-26", "UPI/P2M/910000000002/SHARED PLAN/shared@upi", "910000000002", 0m, 333.33m, 19166.67m),
            ],
            closingDate: "31-12-26",
            closing: 19166.67m);
        await UploadParseAndCommitAsync(harness, pdfBytes, "sbi-split-rules.pdf", sbiId);

        // 1. Fixed ₹ splits WITHOUT an exact amount lock MUST be rejected (owner rule!).
        using (var rejectedNoLock = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
               {
                   counterpartyId = cp.Id,
                   matchField = RuleMatchFields.DescriptorContains,
                   pattern = "APPLE ICLOUD",
                   amount = (string?)null,
                   appliesFrom = (string?)null,
                   splitMode = "fixed",
                   splits = new object[]
                   {
                       new { categoryId = subscriptionsCatId, amount = "100.00" },
                       new { accountId = friend1Id, amount = "400.00" },
                   },
               }))
        {
            rejectedNoLock.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // 2. Fixed ₹ splits not summing to rule amount MUST be rejected.
        using (var rejectedBadSum = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
               {
                   counterpartyId = cp.Id,
                   matchField = RuleMatchFields.DescriptorContains,
                   pattern = "APPLE ICLOUD",
                   amount = "500.00",
                   appliesFrom = (string?)null,
                   splitMode = "fixed",
                   splits = new object[]
                   {
                       new { categoryId = subscriptionsCatId, amount = "100.00" },
                       new { accountId = friend1Id, amount = "300.00" },
                   },
               }))
        {
            rejectedBadSum.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // 3. Percent splits not summing to 100.00 MUST be rejected.
        using (var rejectedBadPct = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
               {
                   counterpartyId = cp.Id,
                   matchField = RuleMatchFields.DescriptorContains,
                   pattern = "SHARED PLAN",
                   amount = (string?)null,
                   appliesFrom = (string?)null,
                   splitMode = "percent",
                   splits = new object[]
                   {
                       new { categoryId = subscriptionsCatId, percent = "20.00" },
                       new { accountId = friend1Id, percent = "40.00" },
                   },
               }))
        {
            rejectedBadPct.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        // 4. SQL check constraint ALSO enforces fixed split requires amount lock.
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() =>
                db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO tt.counterparty_rules (counterparty_id, match_field, pattern, amount, split_mode, priority, is_system) VALUES ({0}, 'descriptor_contains', N'BADSQL', NULL, 'fixed', 100, 0);",
                    cp.Id));
        }

        // 5. Create valid ₹500.00 iCloud fixed split rule: ₹100 Subscriptions + 4 x ₹100 friend loan accounts.
        using (var fixedRuleResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
               {
                   counterpartyId = cp.Id,
                   matchField = RuleMatchFields.DescriptorContains,
                   pattern = "APPLE ICLOUD",
                   amount = "500.00",
                   priority = 10,
                   appliesFrom = (string?)null,
                   splitMode = "fixed",
                   splits = new object[]
                   {
                       new { categoryId = subscriptionsCatId, amount = "100.00" },
                       new { accountId = friend1Id, amount = "100.00" },
                       new { accountId = friend2Id, amount = "100.00" },
                       new { accountId = friend3Id, amount = "100.00" },
                       new { accountId = friend4Id, amount = "100.00" },
                   },
               }))
        {
            fixedRuleResp.StatusCode.ShouldBe(HttpStatusCode.Created);
            var created = await fixedRuleResp.Content.ReadFromJsonAsync<CounterpartyRuleDto>();
            created.ShouldNotBeNull();
            created.SplitMode.ShouldBe("fixed");
            created.Splits.Count.ShouldBe(5);
        }

        // 6. Create valid unlocked percentage split rule: 20% Subscriptions + 40% Friend A + 40% Friend B on ₹333.33.
        using (var pctRuleResp = await harness.Client.PostAsJsonAsync("/api/counterparty-rules", new
               {
                   counterpartyId = cp.Id,
                   matchField = RuleMatchFields.DescriptorContains,
                   pattern = "SHARED PLAN",
                   amount = (string?)null,
                   priority = 20,
                   appliesFrom = (string?)null,
                   splitMode = "percent",
                   splits = new object[]
                   {
                       new { categoryId = subscriptionsCatId, percent = "20.00" },
                       new { accountId = friend1Id, percent = "40.00" },
                       new { accountId = friend2Id, percent = "40.00" },
                   },
               }))
        {
            pctRuleResp.StatusCode.ShouldBe(HttpStatusCode.Created);
            var created = await pctRuleResp.Content.ReadFromJsonAsync<CounterpartyRuleDto>();
            created.ShouldNotBeNull();
            created.SplitMode.ShouldBe("percent");
            created.Splits.Count.ShouldBe(3);
        }

        // Verify derived ledger postings sum to zero with exact split postings!
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var icloudLine = await db.StatementLines.SingleAsync(l => l.Amount == 500.00m);
            var icloudEntry = await db.Entries.SingleAsync(e => e.StatementLineId == icloudLine.Id);
            var icloudPostings = await db.Postings.Where(p => p.EntryId == icloudEntry.Id).ToListAsync();
            icloudEntry.Kind.ShouldBe(EntryKinds.Spend);
            icloudPostings.Count.ShouldBe(6); // -500 bank + 100 expense + 4x 100 loans
            icloudPostings.Sum(p => p.Amount).ShouldBe(0m);
            icloudPostings.Single(p => p.AccountId == friend1Id).Amount.ShouldBe(100.00m);
            icloudPostings.Single(p => p.AccountId == friend4Id).Amount.ShouldBe(100.00m);
            icloudPostings.Single(p => p.CategoryId == subscriptionsCatId).Amount.ShouldBe(100.00m);

            var sharedLine = await db.StatementLines.SingleAsync(l => l.Amount == 333.33m);
            var sharedEntry = await db.Entries.SingleAsync(e => e.StatementLineId == sharedLine.Id);
            var sharedPostings = await db.Postings.Where(p => p.EntryId == sharedEntry.Id).ToListAsync();
            sharedPostings.Count.ShouldBe(4); // -333.33 bank + 3 percent-allocated splits
            sharedPostings.Sum(p => p.Amount).ShouldBe(0m);
        }

        LogScan.AssertClean(harness.LogSink);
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
            openingBalance = "20000.00",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetInt32();
    }

    private static async Task<CounterpartyDto> CreateCounterpartyAsync(HttpClient client, object body)
    {
        var resp = await client.PostAsJsonAsync("/api/counterparties", body);
        resp.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await resp.Content.ReadFromJsonAsync<CounterpartyDto>())!;
    }

    private static async Task UploadParseAndCommitAsync(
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
        while (await runner.ProcessNextPendingJobAsync())
        {
        }

        var commit = await harness.Client.PostAsJsonAsync($"/api/documents/{documentId}/commit", new { accountId });
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
