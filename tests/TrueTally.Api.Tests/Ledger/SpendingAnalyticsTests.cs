using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Api.Tests.Documents;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Jobs;

namespace TrueTally.Api.Tests.Ledger;

public sealed class SpendingAnalyticsTests
{
    [Fact]
    public async Task Monthly_spending_and_trend_compute_buckets_unlabelled_cash_share_and_partial_coverage()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        // Create two active spending accounts so partial month coverage is verifiable.
        var sbiId = await CreateAccountAsync(harness.Client, "SBI Spend", AccountKinds.Savings, Institutions.Sbi, "7720");
        var axisId = await CreateAccountAsync(harness.Client, "Axis Spend", AccountKinds.Savings, Institutions.Axis, "8820");

        // Import full October (01-10 to 31-10) on SBI and Axis.
        var octSbiPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7720",
            opening: 10000.00m,
            rows:
            [
                ("05-10-26", "UPI/DR/200000000001/MART/SBIN/mart@oksbi/Groceries", "-", 0m, 2000.00m, 8000.00m),
            ],
            closingDate: "31-10-26",
            closing: 8000.00m);
        await UploadParseAndCommitAsync(harness, octSbiPdf, "sbi-oct.pdf", sbiId);

        var octAxisPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX8820",
            opening: 5000.00m,
            rows:
            [
                ("10-10-26", "UPI/DR/200000000002/CAFE/SBIN/cafe@oksbi/Snacks", "-", 0m, 500.00m, 4500.00m),
            ],
            closingDate: "31-10-26",
            closing: 4500.00m);
        await UploadParseAndCommitAsync(harness, octAxisPdf, "axis-oct.pdf", axisId);

        // Label October lines: SBI 2000 Groceries (need), Axis 500 Dining out (want).
        var octLinesSbi = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={sbiId}");
        var octLinesAxis = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={axisId}");
        (await harness.Client.PutAsJsonAsync(
            $"/api/lines/{sbiId}/{octLinesSbi!.Items[0].LineKey}/label",
            new { entryKind = "spend", categoryId = 11 })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await harness.Client.PutAsJsonAsync(
            $"/api/lines/{axisId}/{octLinesAxis!.Items[0].LineKey}/label",
            new { entryKind = "spend", categoryId = 22 })).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Import November:
        // - SBI covered full month (01-11 to 30-11):
        //   * Salary +50,000.00
        //   * Rent (need) 10,000.00
        //   * Dining out (want) 4,000.00
        //   * Cash ATM (Cash, not itemised #30 -> want) 2,000.00
        //   * Mutual Fund SIP (investment) 5,000.00
        //   * Mystery UPI (left unlabelled) 4,000.00
        // - Axis covered ONLY partially through 15-11-26:
        //   * Groceries (need) 1,000.00
        var novSbiPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7720",
            opening: 8000.00m,
            rows:
            [
                ("01-11-26", "NEFT SALARY CREDIT", "-", 50000.00m, 0m, 58000.00m),
                ("02-11-26", "UPI/DR/300000000001/LANDLORD/SBIN/land@oksbi/Rent", "-", 0m, 10000.00m, 48000.00m),
                ("05-11-26", "UPI/DR/300000000002/DINER/SBIN/diner@oksbi/Meal", "-", 0m, 4000.00m, 44000.00m),
                ("08-11-26", "ATM WDL CASH 1234", "-", 0m, 2000.00m, 42000.00m),
                ("10-11-26", "ACH SIP INVEST", "-", 0m, 5000.00m, 37000.00m),
                ("12-11-26", "UPI/DR/300000000003/UNKNOWN/SBIN/unk@oksbi/Misc", "-", 0m, 4000.00m, 33000.00m),
            ],
            closingDate: "30-11-26",
            closing: 33000.00m);
        await UploadParseAndCommitAsync(harness, novSbiPdf, "sbi-nov.pdf", sbiId);

        var novAxisPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX8820",
            opening: 4500.00m,
            rows:
            [
                ("10-11-26", "UPI/DR/300000000004/STORE/SBIN/store@oksbi/Veg", "-", 0m, 1000.00m, 3500.00m),
            ],
            closingDate: "15-11-26",
            closing: 3500.00m);
        await UploadParseAndCommitAsync(harness, novAxisPdf, "axis-nov-partial.pdf", axisId);

        var novSbiLines = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={sbiId}&from=2026-11-01&to=2026-11-30"))!.Items;
        var novAxisLines = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={axisId}&from=2026-11-01&to=2026-11-30"))!.Items;

        await LabelLineAsync(harness.Client, sbiId, novSbiLines.Single(l => l.Description.Contains("SALARY")).LineKey,
            new { entryKind = "income", categoryId = 3 });
        await LabelLineAsync(harness.Client, sbiId, novSbiLines.Single(l => l.Description.Contains("LANDLORD")).LineKey,
            new { entryKind = "spend", categoryId = 10 });
        await LabelLineAsync(harness.Client, sbiId, novSbiLines.Single(l => l.Description.Contains("DINER")).LineKey,
            new { entryKind = "spend", categoryId = 22 });
        await LabelLineAsync(harness.Client, sbiId, novSbiLines.Single(l => l.Description.Contains("ATM WDL")).LineKey,
            new { entryKind = "spend", categoryId = 30 });
        await LabelLineAsync(harness.Client, sbiId, novSbiLines.Single(l => l.Description.Contains("ACH SIP")).LineKey,
            new { entryKind = "investment" });
        await LabelLineAsync(harness.Client, axisId, novAxisLines.Single(l => l.Description.Contains("STORE")).LineKey,
            new { entryKind = "spend", categoryId = 11 });

        // October: full coverage on both accounts -> isPartial=false, asOf=2026-10-31.
        var octSpending = await harness.Client.GetFromJsonAsync<MonthlySpendingDto>("/api/analytics/spending?month=2026-10");
        octSpending.ShouldNotBeNull();
        octSpending.Month.ShouldBe("2026-10");
        octSpending.IsPartial.ShouldBeFalse();
        octSpending.AsOf.ShouldBe("2026-10-31");
        octSpending.ByBucket.Need.ShouldBe("2000.00");
        octSpending.ByBucket.Want.ShouldBe("500.00");
        octSpending.Total.ShouldBe("2500.00");
        octSpending.Unlabelled.Amount.ShouldBe("0.00");
        octSpending.Unlabelled.Count.ShouldBe(0);
        octSpending.Unlabelled.Share.ShouldBe(0d);

        // November: partial coverage because Axis only covered to 2026-11-15 -> isPartial=true, asOf=2026-11-15.
        // Need = Rent 10,000 + Groceries 1,000 = 11,000.00
        // Want = Dining out 4,000 + Cash 2,000 = 6,000.00
        // Unclassified = 4,000.00 (1 row)
        // Savings = 5,000.00
        // Total spend = 11,000 + 6,000 + 4,000 = 21,000.00
        // Unlabelled share = 4000 / 21000 = 0.1905
        // Cash share = 2000 / 21000 = 0.0952
        var novSpending = await harness.Client.GetFromJsonAsync<MonthlySpendingDto>("/api/analytics/spending?month=2026-11");
        novSpending.ShouldNotBeNull();
        novSpending.Month.ShouldBe("2026-11");
        novSpending.MonthState.ShouldBe("open");
        novSpending.IsPartial.ShouldBeTrue();
        novSpending.AsOf.ShouldBe("2026-11-15");
        novSpending.IncomeBase.ShouldBe("50000.00");
        novSpending.ByBucket.Need.ShouldBe("11000.00");
        novSpending.ByBucket.Want.ShouldBe("6000.00");
        novSpending.ByBucket.Savings.ShouldBe("5000.00");
        novSpending.ByBucket.Unclassified.ShouldBe("4000.00");
        novSpending.Total.ShouldBe("21000.00");
        novSpending.Unlabelled.Amount.ShouldBe("4000.00");
        novSpending.Unlabelled.Count.ShouldBe(1);
        novSpending.Unlabelled.Share.ShouldBe(0.1905d);
        novSpending.CashShare.ShouldBe(0.0952d);
        novSpending.ByCategory.Select(static c => c.Name).ShouldContain("Cash, not itemised");

        // Trend endpoint covers October + November in order.
        var trend = await harness.Client.GetFromJsonAsync<List<SpendingTrendPointDto>>(
            "/api/analytics/spending/trend?from=2026-10&to=2026-11");
        trend.ShouldNotBeNull();
        trend.Count.ShouldBe(2);
        trend[0].Month.ShouldBe("2026-10");
        trend[0].IsPartial.ShouldBeFalse();
        trend[0].Need.ShouldBe("2000.00");
        trend[1].Month.ShouldBe("2026-11");
        trend[1].IsPartial.ShouldBeTrue();
        trend[1].Savings.ShouldBe("5000.00");
        trend[1].Unclassified.ShouldBe("4000.00");

        // Aggregate endpoint combines October + November into one combined summary.
        var combined = await harness.Client.GetFromJsonAsync<PeriodSpendingDto>(
            "/api/analytics/spending/aggregate?months=2026-10,2026-11");
        combined.ShouldNotBeNull();
        combined.Months.ShouldBe(["2026-10", "2026-11"]);
        combined.IsPartial.ShouldBeTrue();
        combined.AsOf.ShouldBe("2026-11-15");
        combined.ByBucket.Need.ShouldBe("13000.00");
        combined.ByBucket.Want.ShouldBe("6500.00");
        combined.ByBucket.Savings.ShouldBe("5000.00");
        combined.ByBucket.Unclassified.ShouldBe("4000.00");
        combined.Total.ShouldBe("23500.00");
        combined.IncomeBase.ShouldBe("50000.00");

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
            openingDate = "2026-09-01",
            openingBalance = "5000.00",
            isSpendingAccount = true,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetInt32();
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

    private static async Task LabelLineAsync(HttpClient client, int accountId, string lineKey, object body)
    {
        var response = await client.PutAsJsonAsync($"/api/lines/{accountId}/{lineKey}/label", body);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
