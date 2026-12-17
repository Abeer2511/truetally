using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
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

public sealed class LineSourceDocumentMetadataTests
{
    [Fact]
    public async Task Lines_and_unknown_payees_expose_source_document_metadata_and_preview_works_after_commit()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 15, 10, 0, 0, TimeSpan.Zero));
        await using var harness = await ApiTestHostHarness.StartAsync(
            connectionString: dbOwner.ConnectionString,
            timeProvider: clock);
        await harness.UnlockAsync();

        var sbiAccountResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.Savings,
            name = "SBI Source Meta",
            institution = Institutions.Sbi,
            maskedIdentifier = "6111",
            openingDate = "2026-10-01",
            openingBalance = "10000.00",
        });
        sbiAccountResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var sbiAccount = await sbiAccountResp.Content.ReadFromJsonAsync<AccountDto>();
        sbiAccount.ShouldNotBeNull();

        var brokerAccountResp = await harness.Client.PostAsJsonAsync("/api/accounts", new
        {
            kind = AccountKinds.UsBroker,
            name = "INDmoney Source Meta",
            institution = Institutions.Indmoney,
            maskedIdentifier = (string?)null,
            openingDate = "2026-10-01",
            openingBalance = "0.00",
        });
        brokerAccountResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var brokerAccount = await brokerAccountResp.Content.ReadFromJsonAsync<AccountDto>();
        brokerAccount.ShouldNotBeNull();

        var runner = harness.Services.GetRequiredService<JobRunner>();

        var sbiPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX6111",
            opening: 10000.00m,
            rows: [("05-11-26", "UPI/DR/771122334455/CORNER SHOP/SBIN/corner@oksbi/Tea", "-", 0m, 120.00m, 9880.00m)],
            closingDate: "30-11-26",
            closing: 9880.00m);

        var pdfDocId = await UploadAndParseAsync(
            harness.Client,
            runner,
            sbiPdf,
            "sbi-november-statement.pdf",
            "application/pdf");
        (await harness.Client.PostAsJsonAsync($"/api/documents/{pdfDocId}/commit", new { accountId = sbiAccount.Id }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var walletXlsx = BuildSyntheticWalletXlsx();
        var xlsxDocId = await UploadAndParseAsync(
            harness.Client,
            runner,
            walletXlsx,
            "indmoney-wallet-nov.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        (await harness.Client.PostAsJsonAsync($"/api/documents/{xlsxDocId}/commit", new
        {
            accountId = brokerAccount.Id,
            usdInrRate = "86.00",
        })).StatusCode.ShouldBe(HttpStatusCode.OK);

        // /api/lines carries sourceDocumentId and sourceFilename for both PDF and Excel imports.
        var sbiLines = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={sbiAccount.Id}&labelState=any"))!.Items;
        sbiLines.Count.ShouldBe(1);
        sbiLines[0].SourceDocumentId.ShouldBe(pdfDocId);
        sbiLines[0].SourceFilename.ShouldBe("sbi-november-statement.pdf");

        var brokerLines = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>(
            $"/api/lines?accountId={brokerAccount.Id}&labelState=any"))!.Items;
        brokerLines.Count.ShouldBe(1);
        brokerLines[0].SourceDocumentId.ShouldBe(xlsxDocId);
        brokerLines[0].SourceFilename.ShouldBe("indmoney-wallet-nov.xlsx");

        // Unknown payees sample rows also carry the source document metadata.
        var unknownGroups = await harness.Client.GetFromJsonAsync<List<UnknownPayeeGroupDto>>(
            $"/api/review/unknown-payees?accountId={sbiAccount.Id}");
        unknownGroups.ShouldNotBeNull();
        unknownGroups.Count.ShouldBe(1);
        unknownGroups[0].Sample[0].SourceDocumentId.ShouldBe(pdfDocId);
        unknownGroups[0].Sample[0].SourceFilename.ShouldBe("sbi-november-statement.pdf");

        // Preview endpoint remains available after commit for both PDF and Excel documents.
        var pdfPreview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{pdfDocId}/preview");
        pdfPreview.ShouldNotBeNull();
        pdfPreview.Committed.ShouldBeTrue();
        pdfPreview.Lines.Count.ShouldBe(1);

        var xlsxPreview = await harness.Client.GetFromJsonAsync<ImportPreviewDto>($"/api/documents/{xlsxDocId}/preview");
        xlsxPreview.ShouldNotBeNull();
        xlsxPreview.Committed.ShouldBeTrue();
        xlsxPreview.Lines.Count.ShouldBe(1);

        LogScan.AssertClean(harness.LogSink, ["CORNER SHOP", "sbi-november-statement.pdf", "indmoney-wallet-nov.xlsx"]);
    }

    private static async Task<int> UploadAndParseAsync(
        HttpClient client,
        JobRunner runner,
        byte[] bytes,
        string fileName,
        string mediaType)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
        form.Add(content, "files", fileName);

        using var upload = await client.PostAsync("/api/documents", form);
        upload.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var results = await upload.Content.ReadFromJsonAsync<List<UploadResultDto>>();
        results.ShouldNotBeNull();
        results.Count.ShouldBe(1);
        results[0].DocumentId.ShouldNotBeNull();
        (await runner.ProcessNextPendingJobAsync()).ShouldBeTrue();
        return results[0].DocumentId!.Value;
    }

    private static byte[] BuildSyntheticWalletXlsx()
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Wallet Statement");
        ws.Cell(1, 1).Value = "Statement Details";
        ws.Cell(2, 1).Value = "Period From";
        ws.Cell(2, 2).Value = "2026-11-01";
        ws.Cell(3, 1).Value = "Period To";
        ws.Cell(3, 2).Value = "2026-11-30";
        ws.Cell(4, 1).Value = "Total Money In ($)";
        ws.Cell(4, 2).Value = 0m;
        ws.Cell(5, 1).Value = "Total Money Out ($)";
        ws.Cell(5, 2).Value = 0.25m;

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

        ws.Cell(9, 1).Value = "2026-11-06";
        ws.Cell(9, 2).Value = "COMMISSION";
        ws.Cell(9, 3).Value = "Synthetic commission";
        ws.Cell(9, 4).Value = "Money Out";
        ws.Cell(9, 5).Value = 0.25m;
        ws.Cell(9, 6).Value = string.Empty;
        ws.Cell(9, 7).Value = 0m;
        ws.Cell(9, 8).Value = 0m;
        ws.Cell(9, 9).Value = 0m;
        ws.Cell(9, 10).Value = 10.00m;
        ws.Cell(9, 11).Value = 10.00m;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
