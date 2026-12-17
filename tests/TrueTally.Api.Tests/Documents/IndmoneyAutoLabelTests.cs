using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Ledger;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Jobs;

namespace TrueTally.Api.Tests.Documents;

public sealed class IndmoneyAutoLabelTests
{
    [Fact]
    public async Task Indmoney_wallet_and_lrs_lines_are_auto_classified_excluded_from_review_and_preserved_on_rederive()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var createBrokerResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.UsBroker,
            name = "INDmoney US",
            institution = Institutions.Indmoney,
            maskedIdentifier = (string?)null,
            openingDate = "2026-04-01",
            openingBalance = "0.00",
        });
        createBrokerResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var brokerAccount = await createBrokerResp.Content.ReadFromJsonAsync<AccountDto>();
        brokerAccount.ShouldNotBeNull();
        var brokerId = brokerAccount.Id;

        // Commit LRS deposit (LRS-DEP) + Wallet cashflows (COMMISSION, DIVIDEND, DIVIDEND TAX, WALLET ADJUSTMENT).
        var runner = harness.Services.GetRequiredService<JobRunner>();
        var lrsDocId = await UploadAndParseXlsxAsync(harness.Client, runner, BuildSyntheticLrsXlsx(), "lrs-auto.xlsx");
        (await harness.Client.PostAsJsonAsync($"/api/documents/{lrsDocId}/commit", new
        {
            accountId = brokerId,
        })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var walletBytes = BuildSyntheticWalletXlsx(
            rows:
            [
                (new DateOnly(2026, 5, 1), "DEPOSIT", "Deposit $110.29", "Money In", 110.29m, 110.29m),
                (new DateOnly(2026, 5, 2), "COMMISSION", "Trade commission", "Money Out", 0.25m, 110.04m),
                (new DateOnly(2026, 5, 3), "DIVIDEND", "AAPL quarterly dividend", "Money In", 1.50m, 111.54m),
                (new DateOnly(2026, 5, 3), "DIVIDEND TAX", "US dividend withholding", "Money Out", 0.38m, 111.16m),
                (new DateOnly(2026, 5, 4), "WALLET ADJUSTMENT", "Promo credit", "Money In", 0.10m, 111.26m),
            ],
            totalIn: 111.89m,
            totalOut: 0.63m);
        var walletDocId = await UploadAndParseXlsxAsync(harness.Client, runner, walletBytes, "wallet-auto.xlsx");
        (await harness.Client.PostAsJsonAsync($"/api/documents/{walletDocId}/commit", new
        {
            accountId = brokerId,
            usdInrRate = "90.00",
        })).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Neither Review -> All lines (Unlabelled) nor Review -> Unknown payees should list auto-classified INDmoney lines.
        var unlabelled = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={brokerId}&labelState=unlabelled");
        unlabelled.ShouldNotBeNull();
        unlabelled.Items.ShouldBeEmpty();

        var unknownPayees = await harness.Client.GetFromJsonAsync<List<UnknownPayeeGroupDto>>(
            $"/api/review/unknown-payees?accountId={brokerId}");
        unknownPayees.ShouldNotBeNull();
        unknownPayees.ShouldBeEmpty();

        // Filter labelState=ruled returns all 5 deterministic INDmoney lines.
        var ruled = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={brokerId}&labelState=ruled");
        ruled.ShouldNotBeNull();
        ruled.Items.Count.ShouldBe(5);

        await using var verifyScope = harness.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<TrueTallyDbContext>();
        var categories = await db.Categories.AsNoTracking().ToListAsync();
        var bankFeesId = categories.Single(static c => c.Kind == CategoryKinds.Expense && c.Name == "Bank and card fees").Id;
        var dividendsId = categories.Single(static c => c.Kind == CategoryKinds.Income && c.Name == "Dividends").Id;
        var tdsId = categories.Single(static c => c.Kind == CategoryKinds.Tax && c.Name == SystemNames.IncomeTaxCategory).Id;
        var otherIncomeId = categories.Single(static c => c.Kind == CategoryKinds.Income && c.Name == "Other income").Id;
        var altExpenseId = categories.First(c => c.Kind == CategoryKinds.Expense && c.Id != bankFeesId && c.ArchivedAt == null).Id;

        var allLines = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={brokerId}&labelState=any"))!.Items;
        AssertAutoClassifiedLines(allLines, bankFeesId, dividendsId, tdsId, otherIncomeId);

        // Running Rederive preserves every INDmoney classification and keeps Foreign FX postings intact.
        var jobStore = harness.Services.GetRequiredService<IJobStore>();
        await jobStore.EnqueueAsync(JobKinds.Rederive, null, clock.GetUtcNow(), CancellationToken.None);
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();

        var unlabelledAfterRederive = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={brokerId}&labelState=unlabelled");
        unlabelledAfterRederive!.Items.ShouldBeEmpty();

        var allAfterRederive = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={brokerId}&labelState=any"))!.Items;
        AssertAutoClassifiedLines(allAfterRederive, bankFeesId, dividendsId, tdsId, otherIncomeId);

        var commissionLine = allAfterRederive.Single(static l => l.Description.Contains("Trade commission"));
        var commissionLineEntity = await db.StatementLines
            .AsNoTracking()
            .SingleAsync(l => l.AccountId == brokerId && l.LineKey == commissionLine.LineKey);
        var commissionEntry = await db.Entries
            .AsNoTracking()
            .SingleAsync(e => e.StatementLineId == commissionLineEntity.Id);
        var commissionPostings = await db.Postings
            .AsNoTracking()
            .Where(p => p.EntryId == commissionEntry.Id && p.AccountId == brokerId)
            .ToListAsync();
        commissionPostings.Count.ShouldBe(1);
        commissionPostings[0].OriginalCurrency.ShouldBe("USD");
        commissionPostings[0].OriginalAmount.ShouldBe(-0.25m);

        // Manual override replaces parser classification; clearing it restores parser auto-classification cleanly.
        (await harness.Client.PutAsJsonAsync($"/api/lines/{brokerId}/{commissionLine.LineKey}/label", new
        {
            entryKind = EntryKinds.Spend,
            categoryId = altExpenseId,
        })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var afterManual = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={brokerId}&labelState=manual"))!.Items;
        afterManual.ShouldContain(l => l.LineKey == commissionLine.LineKey && l.CategoryId == altExpenseId);

        (await harness.Client.DeleteAsync($"/api/lines/{brokerId}/{commissionLine.LineKey}/label"))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var unlabelledAfterClear = await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={brokerId}&labelState=unlabelled");
        unlabelledAfterClear!.Items.ShouldBeEmpty();

        var restored = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={brokerId}&labelState=any"))!.Items
            .Single(l => l.LineKey == commissionLine.LineKey);
        restored.LabelSource.ShouldBe("rule");
        restored.EntryKind.ShouldBe(EntryKinds.Spend);
        restored.CategoryId.ShouldBe(bankFeesId);

        LogScan.AssertClean(harness.LogSink, ["Trade commission", "AAPL quarterly dividend", "SYNTHBANK"]);
    }

    private static void AssertAutoClassifiedLines(
        IReadOnlyList<LineDto> lines,
        int bankFeesId,
        int dividendsId,
        int tdsId,
        int otherIncomeId)
    {
        var commission = lines.Single(static l => l.Description.Contains("Trade commission"));
        commission.LabelSource.ShouldBe("rule");
        commission.EntryKind.ShouldBe(EntryKinds.Spend);
        commission.CategoryId.ShouldBe(bankFeesId);

        var dividend = lines.Single(static l => l.Description.Contains("AAPL quarterly dividend"));
        dividend.LabelSource.ShouldBe("rule");
        dividend.EntryKind.ShouldBe(EntryKinds.Income);
        dividend.CategoryId.ShouldBe(dividendsId);

        var tds = lines.Single(static l => l.Description.Contains("US dividend withholding"));
        tds.LabelSource.ShouldBe("rule");
        tds.EntryKind.ShouldBe(EntryKinds.Spend);
        tds.CategoryId.ShouldBe(tdsId);

        var adjustment = lines.Single(static l => l.Description.Contains("Promo credit"));
        adjustment.LabelSource.ShouldBe("rule");
        adjustment.EntryKind.ShouldBe(EntryKinds.Income);
        adjustment.CategoryId.ShouldBe(otherIncomeId);

        var lrsDeposit = lines.Single(static l => l.Reference == "LRS-DEP");
        lrsDeposit.LabelSource.ShouldBe("rule");
        lrsDeposit.EntryKind.ShouldBe(EntryKinds.Transfer);
        lrsDeposit.CategoryId.ShouldBeNull();
    }

    private static async Task<int> UploadAndParseXlsxAsync(HttpClient client, JobRunner runner, byte[] bytes, string fileName)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(content, "files", fileName);

        using var upload = await client.PostAsync("/api/documents", form);
        upload.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var uploaded = await upload.Content.ReadFromJsonAsync<List<UploadResultDto>>();
        uploaded.ShouldNotBeNull();
        uploaded.Count.ShouldBe(1);
        uploaded[0].DocumentId.ShouldNotBeNull();
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();
        return uploaded[0].DocumentId!.Value;
    }

    private static byte[] BuildSyntheticLrsXlsx()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("LRS Report");
        ws.Cell(1, 1).Value = "Name";
        ws.Cell(1, 2).Value = "Synthetic Owner";
        ws.Cell(2, 1).Value = "Financial Year";
        ws.Cell(2, 2).Value = "2026-27";
        ws.Cell(3, 1).Value = "Total funds converted(INR)";
        ws.Cell(3, 2).Value = 9955.00m;
        ws.Cell(4, 1).Value = "a. Total funds converted(INR) for Deposit";
        ws.Cell(4, 2).Value = 9955.00m;
        ws.Cell(5, 1).Value = "b. Total funds converted(INR) for withdrawals";
        ws.Cell(5, 2).Value = 0m;
        ws.Cell(6, 1).Value = "Total GST paid(INR)";
        ws.Cell(6, 2).Value = 45.00m;
        ws.Cell(7, 1).Value = "a. Total GST paid(INR) for Deposits";
        ws.Cell(7, 2).Value = 45.00m;
        ws.Cell(8, 1).Value = "b. Total GST paid(INR) for Withdrawals";
        ws.Cell(8, 2).Value = 0m;
        ws.Cell(9, 1).Value = "Total funds(USD)";
        ws.Cell(9, 2).Value = 110.29m;
        ws.Cell(10, 1).Value = "a. Total funds(USD) for Deposits";
        ws.Cell(10, 2).Value = 110.29m;
        ws.Cell(11, 1).Value = "b. Total funds(USD) for Withdrawals";
        ws.Cell(11, 2).Value = 0m;

        string[] headers =
        [
            "Transaction Date", "Bank Used", "Money Movement", "INR Amount",
            "GST Charged", "TCS Charged(Indicative)", "Bank Fixed Fee",
            "Exchange Rate", "USD Amount", "Broker",
        ];
        for (var c = 0; c < headers.Length; c++)
        {
            ws.Cell(14, c + 1).Value = headers[c];
        }

        ws.Cell(15, 1).Value = "2026-05-01";
        ws.Cell(15, 2).Value = "SYNTHBANK";
        ws.Cell(15, 3).Value = "Deposit";
        ws.Cell(15, 4).Value = 9955.00m;
        ws.Cell(15, 5).Value = 45.00m;
        ws.Cell(15, 6).Value = "-";
        ws.Cell(15, 7).Value = "-";
        ws.Cell(15, 8).Value = 90.26m;
        ws.Cell(15, 9).Value = 110.29m;
        ws.Cell(15, 10).Value = "INDMONEY GLOBAL";

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static byte[] BuildSyntheticWalletXlsx(
        IReadOnlyList<(DateOnly Date, string Type, string Desc, string Movement, decimal Amount, decimal Balance)> rows,
        decimal totalIn,
        decimal totalOut)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Wallet Statement");
        ws.Cell(1, 1).Value = "Statement Details";
        ws.Cell(2, 1).Value = "Period From";
        ws.Cell(2, 2).Value = rows.Min(static r => r.Date).ToString("yyyy-MM-dd");
        ws.Cell(3, 1).Value = "Period To";
        ws.Cell(3, 2).Value = rows.Max(static r => r.Date).ToString("yyyy-MM-dd");
        ws.Cell(4, 1).Value = "Total Money In ($)";
        ws.Cell(4, 2).Value = totalIn;
        ws.Cell(5, 1).Value = "Total Money Out ($)";
        ws.Cell(5, 2).Value = totalOut;

        string[] headers =
        [
            "Date", "Type", "Description", "Money Movement", "($) Amount",
            "Ticker", "Quantity", "($) Price", "($) Commission",
            "($) Updated Trade Balance", "($) Updated Withdrawable Balance",
        ];
        for (var c = 0; c < headers.Length; c++)
        {
            ws.Cell(8, c + 1).Value = headers[c];
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var r = 9 + i;
            var row = rows[i];
            ws.Cell(r, 1).Value = row.Date.ToString("yyyy-MM-dd");
            ws.Cell(r, 2).Value = row.Type;
            ws.Cell(r, 3).Value = row.Desc;
            ws.Cell(r, 4).Value = row.Movement;
            ws.Cell(r, 5).Value = row.Amount;
            ws.Cell(r, 6).Value = string.Empty;
            ws.Cell(r, 7).Value = 0m;
            ws.Cell(r, 8).Value = 0m;
            ws.Cell(r, 9).Value = 0m;
            ws.Cell(r, 10).Value = row.Balance;
            ws.Cell(r, 11).Value = row.Balance;
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
