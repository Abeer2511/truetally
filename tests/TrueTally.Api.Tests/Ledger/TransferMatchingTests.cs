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

public sealed class TransferMatchingTests
{
    [Fact]
    public async Task Matches_upi_ref_auto_confirmed_window_suggested_reject_persists_across_reimport_and_card_payment_in_transit()
    {
        await using var dbOwner = new TemporaryLocalDbDatabase();
        await dbOwner.InitializeAsync();
        await using var harness = await ApiTestHostHarness.StartAsync(connectionString: dbOwner.ConnectionString);
        await harness.UnlockAsync();

        var sbiId = await CreateAccountAsync(harness.Client, "SBI Transfer", AccountKinds.Savings, Institutions.Sbi, "7740");
        var axisId = await CreateAccountAsync(harness.Client, "Axis Transfer", AccountKinds.Savings, Institutions.Axis, "8840");
        var cardId = await CreateAccountAsync(harness.Client, "Axis Card", AccountKinds.CreditCard, Institutions.Axis, "9940");
        var friendId = await CreateAccountAsync(harness.Client, "Friend Loan", AccountKinds.MoneyLent, Institutions.Self, null);

        // 1. SBI has:
        //    - UPI self transfer 5000.00 (ref 555666777888)
        //    - NEFT self transfer 12000.00 (window match)
        //    - CRED card payment 9000.00 (auto-ruled as card_payment, no card statement yet -> unmatched!)
        //    - Split dinner 1200.00 (800 Dining out + 400 Friend Loan)
        var sbiPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX7740",
            opening: 50000.00m,
            rows:
            [
                ("05-11-26", "UPI/DR/555666777888/SELF/UTIB/self@okaxis/Move", "-", 0m, 5000.00m, 45000.00m),
                ("07-11-26", "NEFT SELF AXIS TRANSFER", "-", 0m, 12000.00m, 33000.00m),
                ("10-11-26", "UPI/DR/444555666777/CRED/ICIC/cred.club@icici/Bill", "-", 0m, 9000.00m, 24000.00m),
                ("12-11-26", "UPI/DR/333444555666/DINNER/SBIN/diner@oksbi/Split", "-", 0m, 1200.00m, 22800.00m),
            ],
            closingDate: "30-11-26",
            closing: 22800.00m);
        await UploadParseAndCommitAsync(harness, sbiPdf, "sbi-transfers.pdf", sbiId);

        // 2. Axis has:
        //    - UPI credit 5000.00 (same ref 555666777888)
        //    - NEFT credit 12000.00 on 09-11 (2 days later -> window match)
        //    - Partial loan repayment from friend 250.00 on 18-11
        var axisPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX8840",
            opening: 10000.00m,
            rows:
            [
                ("05-11-26", "UPI/CR/555666777888/SELF/SBIN/self@oksbi/Move", "-", 5000.00m, 0m, 15000.00m),
                ("09-11-26", "NEFT INBOUND SELF", "-", 12000.00m, 0m, 27000.00m),
                ("18-11-26", "UPI/CR/222333444555/FRIEND/SBIN/friend@oksbi/Part", "-", 250.00m, 0m, 27250.00m),
            ],
            closingDate: "30-11-26",
            closing: 27250.00m);
        var axisDocId = await UploadParseAndCommitAsync(harness, axisPdf, "axis-transfers.pdf", axisId);

        var sbiLines = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={sbiId}"))!.Items;
        var axisLines = (await harness.Client.GetFromJsonAsync<PagedResultDto<LineDto>>($"/api/lines?accountId={axisId}"))!.Items;

        var sbiUpiLine = sbiLines.Single(l => l.Reference == "555666777888");
        var sbiNeftLine = sbiLines.Single(l => l.Description.Contains("NEFT SELF"));
        var sbiCredLine = sbiLines.Single(l => l.Description.Contains("CRED"));
        var sbiSplitLine = sbiLines.Single(l => l.Description.Contains("DINNER"));
        var axisRepayLine = axisLines.Single(l => l.Description.Contains("FRIEND"));

        // Label SBI UPI & NEFT outflows as transfers; split dinner with 400.00 money_lent.
        (await harness.Client.PutAsJsonAsync($"/api/lines/{sbiId}/{sbiUpiLine.LineKey}/label", new { entryKind = "transfer" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await harness.Client.PutAsJsonAsync($"/api/lines/{sbiId}/{sbiNeftLine.LineKey}/label", new { entryKind = "transfer" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await harness.Client.PutAsJsonAsync($"/api/lines/{sbiId}/{sbiSplitLine.LineKey}/label", new
        {
            entryKind = "spend",
            splits = new object[]
            {
                new { categoryId = 22, amount = "800.00", bucket = "want" },
                new { accountId = friendId, amount = "400.00" },
            },
        })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var allTransfers = await harness.Client.GetFromJsonAsync<List<TransferLinkDto>>("/api/transfers");
        allTransfers.ShouldNotBeNull();

        // UPI ref link auto-confirmed!
        var upiLink = allTransfers.Single(t => t.From.LineKey == sbiUpiLine.LineKey);
        upiLink.State.ShouldBe(TransferStates.Confirmed);
        upiLink.MatchedOn.ShouldBe(TransferMatchedOn.UpiRef);
        upiLink.To!.AccountId.ShouldBe(axisId);

        // Clearing account "Transfers in transit" should now be 12000.00 (only the unconfirmed NEFT is in transit; UPI 5000 cleared to 0!).
        var accountsBeforeConfirm = await harness.Client.GetFromJsonAsync<List<AccountDto>>("/api/accounts");
        var transfersClearing = accountsBeforeConfirm!.Single(a => a.Name == SystemNames.TransfersInTransitAccount);
        transfersClearing.Balance.ShouldBe("12000.00");

        // CRED card payment is unmatched -> Card payments in transit = 9000.00.
        var credLink = allTransfers.Single(t => t.From.LineKey == sbiCredLine.LineKey);
        credLink.Kind.ShouldBe(TransferKinds.CardPayment);
        credLink.State.ShouldBe(TransferStates.Unmatched);
        accountsBeforeConfirm!.Single(a => a.Name == SystemNames.CardPaymentsInTransitAccount).Balance.ShouldBe("9000.00");

        // NEFT window match is suggested; reject it, undo & re-import Axis -> must NOT be suggested again!
        var neftSuggested = allTransfers.Single(t => t.From.LineKey == sbiNeftLine.LineKey);
        neftSuggested.State.ShouldBe(TransferStates.Suggested);
        neftSuggested.MatchedOn.ShouldBe(TransferMatchedOn.Window);

        var rejectResp = await harness.Client.PostAsync($"/api/transfers/{neftSuggested.Id}/reject", content: null);
        rejectResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await rejectResp.Content.ReadFromJsonAsync<TransferLinkDto>())!.State.ShouldBe(TransferStates.Rejected);

        (await harness.Client.PostAsync($"/api/documents/{axisDocId}/undo", content: null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await harness.Client.PostAsJsonAsync($"/api/documents/{axisDocId}/commit", new { accountId = axisId })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var suggestedAfterReimport = await harness.Client.GetFromJsonAsync<List<TransferLinkDto>>("/api/transfers?state=suggested");
        suggestedAfterReimport!.ShouldNotContain(t => t.From.LineKey == sbiNeftLine.LineKey);

        // Confirm CRED card payment when card statement credit arrives.
        var cardPdf = DocumentEndpointsTests.BuildSyntheticSbiPdf(
            maskedAccount: "XXXXXXX9940",
            opening: 0.00m,
            rows:
            [
                ("11-11-26", "PAYMENT RECEIVED CRED", "-", 9000.00m, 0m, 9000.00m),
            ],
            closingDate: "30-11-26",
            closing: 9000.00m);
        await UploadParseAndCommitAsync(harness, cardPdf, "axis-card.pdf", cardId);

        var transfersAfterCard = await harness.Client.GetFromJsonAsync<List<TransferLinkDto>>("/api/transfers");
        var credSuggested = transfersAfterCard!.Single(t => t.From.LineKey == sbiCredLine.LineKey && t.State == TransferStates.Suggested);
        var confirmCardResp = await harness.Client.PostAsync($"/api/transfers/{credSuggested.Id}/confirm", content: null);
        confirmCardResp.StatusCode.ShouldBe(HttpStatusCode.OK);

        var accountsAfterCard = await harness.Client.GetFromJsonAsync<List<AccountDto>>("/api/accounts");
        accountsAfterCard!.Single(a => a.Name == SystemNames.CardPaymentsInTransitAccount).Balance.ShouldBe("0.00");

        // Pairing an unclassified repayment must be rejected until classified.
        var unclassifiedPairResp = await harness.Client.PostAsJsonAsync("/api/transfers", new
        {
            kind = "loan_given",
            from = new { accountId = sbiId, lineKey = sbiSplitLine.LineKey },
            to = new { accountId = axisId, lineKey = axisRepayLine.LineKey },
            matchedAmount = "250.00",
        });
        unclassifiedPairResp.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // Classify the repayment line first, then partial loan settlement (250.00 of 400.00 lent): Friend Loan balance becomes 150.00!
        (await harness.Client.PutAsJsonAsync($"/api/lines/{axisId}/{axisRepayLine.LineKey}/label", new { entryKind = "transfer" }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var loanLinkResp = await harness.Client.PostAsJsonAsync("/api/transfers", new
        {
            kind = "loan_given",
            from = new { accountId = sbiId, lineKey = sbiSplitLine.LineKey },
            to = new { accountId = axisId, lineKey = axisRepayLine.LineKey },
            matchedAmount = "250.00",
        });
        loanLinkResp.StatusCode.ShouldBe(HttpStatusCode.Created);
        var loanLink = await loanLinkResp.Content.ReadFromJsonAsync<TransferLinkDto>();
        loanLink!.MatchedAmount.ShouldBe("250.00");

        var accountsFinal = await harness.Client.GetFromJsonAsync<List<AccountDto>>("/api/accounts");
        accountsFinal!.Single(a => a.Id == friendId).Balance.ShouldBe("150.00");

        LogScan.AssertClean(harness.LogSink, ["SELF", "DINNER", "FRIEND"]);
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
            openingBalance = "0.00",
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
        while (await runner.ProcessNextPendingJobAsync())
        {
        }

        var commit = await harness.Client.PostAsJsonAsync($"/api/documents/{documentId}/commit", new { accountId });
        commit.StatusCode.ShouldBe(HttpStatusCode.OK);
        return documentId;
    }
}
