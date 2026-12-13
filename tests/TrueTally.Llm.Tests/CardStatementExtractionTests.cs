using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Importers;
using TrueTally.Llm;
using TrueTally.Security;

namespace TrueTally.Llm.Tests;

public sealed class CardStatementExtractionTests
{
    [Fact]
    public void Sbi_card_prompt_instructs_Total_Outstanding_and_excludes_Total_Amount_Due()
    {
        CardStatementExtraction.PromptVersion.ShouldBe("card-v4");

        var wordDoc = WordDocumentJson.ReadFromFile(LocateFixturePath("cards", "sbi", "sbi-pulse-0826.words.json"));
        var req = CardStatementExtraction.BuildCardRequest(DocTypes.SbiCard, documentId: null, wordDoc);

        req.SystemPrompt.ShouldContain("Total Outstanding");
        req.SystemPrompt.ShouldContain("*Total Amount Due");
        req.SystemPrompt.ShouldContain("Monthly Installments");
        req.SystemPrompt.ShouldContain("TRANSFER TO MERCHANT EMI");
        req.SystemPrompt.ShouldContain("NEVER");
    }

    public static IEnumerable<object[]> AxisCardFixtureScenarios()
    {
        yield return
        [
            "axis-myzone-1026.words.json",
            """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "623564******7161",
              "periodStart": "2026-09-12",
              "periodEnd": "2026-10-10",
              "openingBalance": "4608.97",
              "closingBalance": "3729.52",
              "totalDebits": "3729.52",
              "totalCredits": "4608.97",
              "lines": [
                { "postingDate": "2026-09-19", "amount": "4608.97", "direction": "C", "reference": null, "description": "GREL PAYMENT VERINZEN - VQ974546P1PXL5S1NBUR", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-09-30", "amount": "3729.52", "direction": "D", "reference": null, "description": "GRELME INDIA BORE XE,NINDEL RIVO WAVER", "page": 1, "rowOnPage": 2 }
              ]
            }
            """,
            "7161",
            3729.52m,
            2,
        ];

        yield return
        [
            "axis-myzone-1126.words.json",
            """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "173398******2468",
              "periodStart": "2026-10-12",
              "periodEnd": "2026-11-10",
              "openingBalance": "4011.58",
              "closingBalance": "0.00",
              "totalDebits": "0.00",
              "totalCredits": "4011.58",
              "lines": [
                { "postingDate": "2026-10-12", "amount": "4011.58", "direction": "C", "reference": null, "description": "NOVA PAYMENT DRELMORI - QG661618A4UFM8FWTVZO", "page": 1, "rowOnPage": 1 }
              ]
            }
            """,
            "2468",
            0.00m,
            1,
        ];

        yield return
        [
            "axis-flipkart-0726.words.json",
            """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "824338******4511",
              "periodStart": "2026-06-12",
              "periodEnd": "2026-07-10",
              "openingBalance": "538.86",
              "closingBalance": "48.75",
              "totalDebits": "3186.30",
              "totalCredits": "3676.41",
              "lines": [
                { "postingDate": "2026-06-14", "amount": "538.86", "direction": "C", "reference": null, "description": "XERO PAYMENT BRENDQUE - PQ543023DBWKNHU973EO", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-06-22", "amount": "3094.00", "direction": "D", "reference": null, "description": "FENDELSO FENDELR,GARINKELI VALE NELIAQ", "page": 1, "rowOnPage": 2 },
                { "postingDate": "2026-06-22", "amount": "3093.35", "direction": "C", "reference": null, "description": "FENDELSO FENDELR,GARINKELI VALE NELIAQ", "page": 1, "rowOnPage": 3 },
                { "postingDate": "2026-06-26", "amount": "92.30", "direction": "D", "reference": null, "description": "WAVERW,VALENTARI VALE NELIAQ", "page": 1, "rowOnPage": 4 },
                { "postingDate": "2026-07-06", "amount": "44.20", "direction": "C", "reference": null, "description": "CASHBACK CREDIT CIS59-GOWFQO:37~PRTT_NMJ_AFDZQD", "page": 1, "rowOnPage": 5 }
              ]
            }
            """,
            "4511",
            48.75m,
            5,
        ];

        yield return
        [
            "axis-flipkart-1026.words.json",
            """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "857385******5574",
              "periodStart": "2026-09-12",
              "periodEnd": "2026-10-10",
              "openingBalance": "17497.14",
              "closingBalance": "9722.28",
              "summaryDebitParts": ["13097.85", "0.00", "513.30"],
              "summaryCreditParts": ["17497.14", "3888.87"],
              "lines": [
                { "postingDate": "2026-08-15", "amount": "824.25", "direction": "C", "reference": null, "description": "WAVERG,BRENDMEER HALON CRAVEN", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-09-10", "amount": "10596.60", "direction": "D", "reference": null, "description": "WAVERO PERONOR DRELKEL,STELANRAL HALON CRAVEN", "page": 1, "rowOnPage": 2 },
                { "postingDate": "2026-09-19", "amount": "17497.14", "direction": "C", "reference": null, "description": "CADE PAYMENT RALENVER - JE648887ASSWW4W56CWK", "page": 1, "rowOnPage": 3 },
                { "postingDate": "2026-09-23", "amount": "435.00", "direction": "D", "reference": null, "description": "PERONH FEE", "page": 1, "rowOnPage": 4 },
                { "postingDate": "2026-09-23", "amount": "78.30", "direction": "D", "reference": null, "description": "GST", "page": 1, "rowOnPage": 5 },
                { "postingDate": "2026-09-25", "amount": "2096.31", "direction": "C", "reference": null, "description": "WAVERO PERONOR DRELKEL,STELANRAL HALON CRAVEN", "page": 1, "rowOnPage": 6 },
                { "postingDate": "2026-09-29", "amount": "2216.76", "direction": "D", "reference": null, "description": "WAVERO PERONOR RALENME Z,PERONJORE HALON CRAVEN", "page": 1, "rowOnPage": 7 },
                { "postingDate": "2026-10-06", "amount": "968.31", "direction": "C", "reference": null, "description": "CASHBACK CREDIT DKB57-JHBOCVSI:282~YNISVG:330", "page": 1, "rowOnPage": 8 },
                { "postingDate": "2026-10-07", "amount": "284.49", "direction": "D", "reference": null, "description": "KESTRELG,LUMENBREN QUOR NINDE", "page": 1, "rowOnPage": 9 }
              ]
            }
            """,
            "5574",
            9722.28m,
            9,
        ];

        yield return
        [
            "axis-flipkart-1126.words.json",
            """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "611634******2587",
              "periodStart": "2026-10-12",
              "periodEnd": "2026-11-10",
              "openingBalance": "15086.30",
              "closingBalance": "-63.45",
              "totalDebits": "3773.25",
              "totalCredits": "18923.00",
              "lines": [
                { "postingDate": "2026-10-14", "amount": "15086.30", "direction": "C", "reference": null, "description": "BORE PAYMENT", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-10-18", "amount": "3773.25", "direction": "D", "reference": null, "description": "SHOP MERCH", "page": 1, "rowOnPage": 2 },
                { "postingDate": "2026-10-20", "amount": "3836.70", "direction": "C", "reference": null, "description": "REFUND MERCH", "page": 1, "rowOnPage": 3 }
              ]
            }
            """,
            "2587",
            -63.45m,
            3,
        ];
    }

    [Theory]
    [MemberData(nameof(AxisCardFixtureScenarios))]
    public async Task Replayed_axis_card_extractions_send_store_false_and_pass_code_checks(
        string fixtureName,
        string replayedJson,
        string expectedLast4,
        decimal expectedClosingBalance,
        int expectedLineCount)
    {
        await using var dbOwner = new TemporaryLocalDb();
        await dbOwner.InitializeAsync();
        var keysDir = Path.Combine(Path.GetTempPath(), "truetally-card-llm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(keysDir);

        try
        {
            var keyStore = new OpenAiKeyStore(keysDir, new InMemoryTestKeyProtector());
            keyStore.SaveApiKey("sk-test-axis-card-key");

            var capturedBodies = new List<string>();
            var handler = new ReplayHttpHandler(body =>
            {
                capturedBodies.Add(body);
                var envelope = JsonSerializer.Serialize(new
                {
                    id = "chatcmpl-axis",
                    @object = "chat.completion",
                    created = 1733900000,
                    model = "gpt-6-luna",
                    choices = new[]
                    {
                        new
                        {
                            index = 0,
                            message = new { role = "assistant", content = replayedJson },
                            finish_reason = "stop",
                        },
                    },
                    usage = new { prompt_tokens = 2400, completion_tokens = 450, total_tokens = 2850 },
                });
                return (HttpStatusCode.OK, envelope);
            });

            var gateway = new LlmGateway(
                dbOwner,
                keyStore,
                new FixedTimeProvider(new DateTimeOffset(2026, 12, 11, 14, 0, 0, TimeSpan.Zero)),
                NullLogger<LlmGateway>.Instance,
                () => new HttpClient(handler));

            var wordDoc = WordDocumentJson.ReadFromFile(LocateFixturePath("cards", "axis", fixtureName));
            var request = CardStatementExtraction.BuildCardRequest(DocTypes.AxisCard, documentId: null, wordDoc);

            request.Purpose.ShouldBe(LlmCallPurposes.ExtractCard);
            request.DocumentText.ShouldContain("=== PAGE 1 ===");
            request.DocumentText.ShouldContain("TRANSACTION DETAILS");

            var result = await gateway.ExtractCardStatementAsync(request, CancellationToken.None);

            capturedBodies.Count.ShouldBe(1);
            using (var wireDoc = JsonDocument.Parse(capturedBodies[0]))
            {
                wireDoc.RootElement.GetProperty("store").GetBoolean().ShouldBeFalse();
                wireDoc.RootElement.GetProperty("response_format").GetProperty("type").GetString().ShouldBe("json_schema");
            }

            var verification = ExtractedStatementVerifier.Verify(
                DocTypes.AxisCard,
                result.JsonPayload,
                result.ModelReturned,
                CardStatementExtraction.FormatParserVersion(request.PromptVersion, request.SchemaVersion));

            verification.Passed.ShouldBeTrue(verification.FailedDetail);
            verification.StagedStatement.ShouldNotBeNull();
            verification.StagedStatement.Sections.Count.ShouldBe(1);

            var section = verification.StagedStatement.Sections[0];
            section.IsLiabilityAccount.ShouldBeTrue();
            section.MaskedLast4.ShouldBe(expectedLast4);
            section.ClosingBalance.ShouldBe(Money.FromDecimal(expectedClosingBalance));
            section.Lines.Count.ShouldBe(expectedLineCount);
        }
        finally
        {
            Directory.Delete(keysDir, recursive: true);
        }
    }

    [Fact]
    public void Tampered_axis_card_balances_and_totals_fail_deterministic_checks()
    {
        const string badClosing = """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "623564******7161",
              "periodStart": "2026-09-12",
              "periodEnd": "2026-10-10",
              "openingBalance": "4608.97",
              "closingBalance": "9999.99",
              "totalDebits": "3729.52",
              "totalCredits": "4608.97",
              "lines": [
                { "postingDate": "2026-09-19", "amount": "4608.97", "direction": "C", "reference": null, "description": "GREL PAYMENT", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-09-30", "amount": "3729.52", "direction": "D", "reference": null, "description": "MERCHANT SPEND", "page": 1, "rowOnPage": 2 }
              ]
            }
            """;

        var badCloseResult = ExtractedStatementVerifier.Verify(DocTypes.AxisCard, badClosing);
        badCloseResult.Passed.ShouldBeFalse();
        badCloseResult.FailedCheck.ShouldBe("closing_balance");

        const string badDebits = """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "623564******7161",
              "periodStart": "2026-09-12",
              "periodEnd": "2026-10-10",
              "openingBalance": "4608.97",
              "closingBalance": "3729.52",
              "totalDebits": "5000.00",
              "totalCredits": "4608.97",
              "lines": [
                { "postingDate": "2026-09-19", "amount": "4608.97", "direction": "C", "reference": null, "description": "GREL PAYMENT", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-09-30", "amount": "3729.52", "direction": "D", "reference": null, "description": "MERCHANT SPEND", "page": 1, "rowOnPage": 2 }
              ]
            }
            """;

        var badDebitResult = ExtractedStatementVerifier.Verify(DocTypes.AxisCard, badDebits);
        badDebitResult.Passed.ShouldBeFalse();
        badDebitResult.FailedCheck.ShouldBe("total_debits");

        const string badSummaryParts = """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "857385******5574",
              "periodStart": "2026-09-12",
              "periodEnd": "2026-10-10",
              "openingBalance": "100.00",
              "closingBalance": "150.00",
              "summaryDebitParts": ["150.00", "0.00", "50.00"],
              "summaryCreditParts": ["100.00", "10.00"],
              "lines": [
                { "postingDate": "2026-09-15", "amount": "100.00", "direction": "C", "reference": null, "description": "BBPS PAYMENT", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-09-20", "amount": "150.00", "direction": "D", "reference": null, "description": "PURCHASE", "page": 1, "rowOnPage": 2 },
                { "postingDate": "2026-09-23", "amount": "50.00", "direction": "D", "reference": null, "description": "ANNUAL FEE", "page": 1, "rowOnPage": 3 }
              ]
            }
            """;

        var badCreditPartsResult = ExtractedStatementVerifier.Verify(DocTypes.AxisCard, badSummaryParts);
        badCreditPartsResult.Passed.ShouldBeFalse();
        badCreditPartsResult.FailedCheck.ShouldBe("total_credits");

        var negDebitPart = ExtractedStatementVerifier.Verify(DocTypes.AxisCard, badSummaryParts.Replace("\"150.00\", \"0.00\"", "\"-150.00\", \"0.00\"", StringComparison.Ordinal));
        negDebitPart.Passed.ShouldBeFalse();
        negDebitPart.FailedCheck.ShouldBe("total_debits");
    }

    [Fact]
    public async Task Replayed_sbi_card_extraction_passes_code_checks_and_detects_mismatched_closing_balance()
    {
        await using var dbOwner = new TemporaryLocalDb();
        await dbOwner.InitializeAsync();
        var keysDir = Path.Combine(Path.GetTempPath(), "truetally-sbicard-llm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(keysDir);

        try
        {
            var keyStore = new OpenAiKeyStore(keysDir, new InMemoryTestKeyProtector());
            keyStore.SaveApiKey("sk-test-sbi-card-key");

            // SBI Pulse 0826 reconciled rows: 9,782.51 C + 4 debits (3,310.55 + 4,629.14 + 3,701.51 + 4,836.82 = 16,478.02).
            const string validSbiJson = """
                {
                  "accountType": "CREDIT CARD",
                  "maskedAccountNumber": "XXXX XXXX XXXX XX32",
                  "periodStart": "2026-07-09",
                  "periodEnd": "2026-08-08",
                  "openingBalance": "9782.51",
                  "closingBalance": "16478.02",
                  "summaryDebitParts": ["16478.02", "0.00"],
                  "summaryCreditParts": ["9782.51"],
                  "lines": [
                    { "postingDate": "2026-07-25", "amount": "9782.51", "direction": "C", "reference": null, "description": "DIRECT DEBIT PAYMENT(ACH)", "page": 1, "rowOnPage": 1 },
                    { "postingDate": "2026-07-11", "amount": "3310.55", "direction": "D", "reference": null, "description": "NELIAMOR STORE", "page": 1, "rowOnPage": 2 },
                    { "postingDate": "2026-07-21", "amount": "4629.14", "direction": "D", "reference": null, "description": "QUELL HALONAR", "page": 1, "rowOnPage": 3 },
                    { "postingDate": "2026-07-24", "amount": "3701.51", "direction": "D", "reference": null, "description": "DRELN CRAVENF", "page": 1, "rowOnPage": 4 },
                    { "postingDate": "2026-07-24", "amount": "4836.82", "direction": "D", "reference": null, "description": "QUELL MARONZORA", "page": 1, "rowOnPage": 5 }
                  ]
                }
                """;

            var handler = new ReplayHttpHandler(_ =>
            {
                var envelope = JsonSerializer.Serialize(new
                {
                    id = "chatcmpl-sbi",
                    @object = "chat.completion",
                    created = 1733900000,
                    model = "gpt-6-luna",
                    choices = new[]
                    {
                        new
                        {
                            index = 0,
                            message = new { role = "assistant", content = validSbiJson },
                            finish_reason = "stop",
                        },
                    },
                    usage = new { prompt_tokens = 3200, completion_tokens = 480, total_tokens = 3680 },
                });
                return (HttpStatusCode.OK, envelope);
            });

            var gateway = new LlmGateway(
                dbOwner,
                keyStore,
                new FixedTimeProvider(new DateTimeOffset(2026, 12, 11, 14, 15, 0, TimeSpan.Zero)),
                NullLogger<LlmGateway>.Instance,
                () => new HttpClient(handler));

            var wordDoc = WordDocumentJson.ReadFromFile(LocateFixturePath("cards", "sbi", "sbi-pulse-0826.words.json"));
            var request = CardStatementExtraction.BuildCardRequest(DocTypes.SbiCard, documentId: null, wordDoc);

            request.Purpose.ShouldBe(LlmCallPurposes.ExtractCard);
            request.DocumentText.ShouldContain("DIRECT DEBIT PAYMENT(ACH)");
            request.DocumentText.ShouldContain("TAD=Total");

            var result = await gateway.ExtractCardStatementAsync(request, CancellationToken.None);
            var ok = ExtractedStatementVerifier.Verify(
                DocTypes.SbiCard,
                result.JsonPayload,
                result.ModelReturned,
                CardStatementExtraction.FormatParserVersion(request.PromptVersion, request.SchemaVersion));

            ok.Passed.ShouldBeTrue(ok.FailedDetail);
            ok.StagedStatement.ShouldNotBeNull();
            ok.StagedStatement.DocType.ShouldBe(DocTypes.SbiCard);
            ok.StagedStatement.Sections[0].IsLiabilityAccount.ShouldBeTrue();
            ok.StagedStatement.Sections[0].ClosingBalance.ShouldBe(Money.FromDecimal(16478.02m));
            ok.StagedStatement.Sections[0].Lines.Count.ShouldBe(5);

            // Printed Total Outstanding rounded within ₹1.00 (16,477.52 vs 16,478.02 = ₹0.50) passes and preserves exact running balance.
            var roundedJson = validSbiJson.Replace("\"closingBalance\": \"16478.02\"", "\"closingBalance\": \"16477.52\"", StringComparison.Ordinal);
            var roundedOk = ExtractedStatementVerifier.Verify(DocTypes.SbiCard, roundedJson);
            roundedOk.Passed.ShouldBeTrue(roundedOk.FailedDetail);
            roundedOk.StagedStatement.ShouldNotBeNull();
            roundedOk.StagedStatement.Sections[0].ClosingBalance.ShouldBe(Money.FromDecimal(16478.02m));

            // Out-of-tolerance mismatch (> ₹1.00, e.g. 16,477.01 vs 16,478.02) fails closing_balance check cleanly.
            var mismatchJson = validSbiJson.Replace("\"closingBalance\": \"16478.02\"", "\"closingBalance\": \"16477.01\"", StringComparison.Ordinal);
            var mismatched = ExtractedStatementVerifier.Verify(DocTypes.SbiCard, mismatchJson);
            mismatched.Passed.ShouldBeFalse();
            mismatched.FailedCheck.ShouldBe("closing_balance");
        }
        finally
        {
            Directory.Delete(keysDir, recursive: true);
        }
    }

    [Fact]
    public void Sbi_card_emi_fixture_skips_M_installment_line_and_reconciles_whole_rupee_rounded_total_outstanding()
    {
        var wordDoc = WordDocumentJson.ReadFromFile(LocateFixturePath("cards", "sbi", "sbi-pulse-1126.words.json"));
        var request = CardStatementExtraction.BuildCardRequest(DocTypes.SbiCard, documentId: null, wordDoc);

        request.SystemPrompt.ShouldContain("Monthly Installments");
        request.DocumentText.ShouldContain("INTEREST ON EMI");

        // Scrubbed sbi-pulse-1126: 58,148.44 - 17,691.08 + (1,559.30 + 1,772.95) = 43,789.61 exact vs 43,789.36 printed Total Outstanding (diff = -0.25).
        // The 8,438.58 M (Monthly Installments) line is excluded; INTEREST ON EMI (573.12 D) and IGST DB (270.45 D) are kept.
        const string validEmiSbiJson = """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "NELI NELI NELI PE83",
              "periodStart": "2026-10-06",
              "periodEnd": "2026-11-05",
              "openingBalance": "58148.44",
              "closingBalance": "43789.36",
              "summaryDebitParts": ["1559.30", "1772.95"],
              "summaryCreditParts": ["17691.08"],
              "lines": [
                { "postingDate": "2026-10-09", "amount": "17691.08", "direction": "C", "reference": "272ND049174", "description": "PAYMENT ZORANXER 272ND049174KLPIQYMISYM5", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-11-05", "amount": "929.38", "direction": "D", "reference": null, "description": "WORENA FEE SORINZE (MARO TAX 715.57)", "page": 1, "rowOnPage": 2 },
                { "postingDate": "2026-11-05", "amount": "573.12", "direction": "D", "reference": null, "description": "INTEREST ON EMI", "page": 1, "rowOnPage": 3 },
                { "postingDate": "2026-11-05", "amount": "270.45", "direction": "D", "reference": null, "description": "IGST DB @ 54.56%", "page": 1, "rowOnPage": 4 },
                { "postingDate": "2026-10-17", "amount": "1559.30", "direction": "D", "reference": null, "description": "ZENOR HALO VONDELO IN (Kav in zora)", "page": 1, "rowOnPage": 5 }
              ]
            }
            """;

        var ok = ExtractedStatementVerifier.Verify(DocTypes.SbiCard, validEmiSbiJson);
        ok.Passed.ShouldBeTrue(ok.FailedDetail);
        ok.StagedStatement.ShouldNotBeNull();
        ok.StagedStatement.Sections[0].OpeningBalance.ShouldBe(Money.FromDecimal(58148.44m));
        ok.StagedStatement.Sections[0].ClosingBalance.ShouldBe(Money.FromDecimal(43789.61m));
        ok.StagedStatement.Sections[0].Lines.Count.ShouldBe(5);
        ok.StagedStatement.Sections[0].RoundingAdjustments.ShouldBeEmpty();

        // Accidentally including the M (Monthly Installments) row as a D debit fails total_debits cleanly.
        const string withMRowJson = """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "NELI NELI NELI PE83",
              "periodStart": "2026-10-06",
              "periodEnd": "2026-11-05",
              "openingBalance": "58148.44",
              "closingBalance": "43789.36",
              "summaryDebitParts": ["1559.30", "1772.95"],
              "summaryCreditParts": ["17691.08"],
              "lines": [
                { "postingDate": "2026-10-09", "amount": "17691.08", "direction": "C", "reference": "272ND049174", "description": "PAYMENT ZORANXER 272ND049174KLPIQYMISYM5", "page": 1, "rowOnPage": 1 },
                { "postingDate": "2026-11-05", "amount": "929.38", "direction": "D", "reference": null, "description": "WORENA FEE SORINZE (MARO TAX 715.57)", "page": 1, "rowOnPage": 2 },
                { "postingDate": "2026-11-05", "amount": "8438.58", "direction": "D", "reference": null, "description": "VA EMI 45/59(OCHE TAX 547.20)", "page": 1, "rowOnPage": 3 },
                { "postingDate": "2026-11-05", "amount": "573.12", "direction": "D", "reference": null, "description": "INTEREST ON EMI", "page": 1, "rowOnPage": 4 },
                { "postingDate": "2026-11-05", "amount": "270.45", "direction": "D", "reference": null, "description": "IGST DB @ 54.56%", "page": 1, "rowOnPage": 5 },
                { "postingDate": "2026-10-17", "amount": "1559.30", "direction": "D", "reference": null, "description": "ZENOR HALO VONDELO IN (Kav in zora)", "page": 1, "rowOnPage": 6 }
              ]
            }
            """;

        var withMFailed = ExtractedStatementVerifier.Verify(DocTypes.SbiCard, withMRowJson);
        withMFailed.Passed.ShouldBeFalse();
        withMFailed.FailedCheck.ShouldBe("total_debits");

        // Axis Card and ICICI Card remain strictly exact (no ₹1.00 closing-balance rounding tolerance).
        const string axisSmallDiff = """
            {
              "accountType": "CREDIT CARD",
              "maskedAccountNumber": "623564******7161",
              "periodStart": "2026-09-12",
              "periodEnd": "2026-10-10",
              "openingBalance": "100.00",
              "closingBalance": "200.00",
              "summaryDebitParts": ["100.39", "0.00", "0.00"],
              "summaryCreditParts": ["0.00", "0.00"],
              "lines": [
                { "postingDate": "2026-09-20", "amount": "100.39", "direction": "D", "reference": null, "description": "PURCHASE", "page": 1, "rowOnPage": 1 }
              ]
            }
            """;
        var axisFailed = ExtractedStatementVerifier.Verify(DocTypes.AxisCard, axisSmallDiff);
        axisFailed.Passed.ShouldBeFalse();
        axisFailed.FailedCheck.ShouldBe("closing_balance");
        var iciciFailed = ExtractedStatementVerifier.Verify(DocTypes.IciciCard, axisSmallDiff);
        iciciFailed.Passed.ShouldBeFalse();
        iciciFailed.FailedCheck.ShouldBe("closing_balance");
    }

    [Fact]
    public async Task Replayed_icici_card_extraction_passes_code_checks_and_detects_tampered_balances()
    {
        await using var dbOwner = new TemporaryLocalDb();
        await dbOwner.InitializeAsync();
        var keysDir = Path.Combine(Path.GetTempPath(), "truetally-icicicard-llm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(keysDir);

        try
        {
            var keyStore = new OpenAiKeyStore(keysDir, new InMemoryTestKeyProtector());
            keyStore.SaveApiKey("sk-test-icici-card-key");

            // ICICI Amazon 1026: 11,584.56 prev - 11,584.56 CR + (98.28 + 121.68 + 368.94 + 1076.40 + 521.86 + 166.76 + 1173.90 = 3,527.82) = 3,527.82.
            const string validIciciJson = """
                {
                  "accountType": "CREDIT CARD",
                  "maskedAccountNumber": "6500XXXXXXXX4727",
                  "periodStart": "2026-09-12",
                  "periodEnd": "2026-10-12",
                  "openingBalance": "11584.56",
                  "closingBalance": "3527.82",
                  "summaryDebitParts": ["3527.82", "0.00"],
                  "summaryCreditParts": ["11584.56"],
                  "lines": [
                    { "postingDate": "2026-09-19", "amount": "11584.56", "direction": "C", "reference": "69539249968", "description": "ORVE Payment ulvertor", "page": 1, "rowOnPage": 1 },
                    { "postingDate": "2026-09-22", "amount": "98.28", "direction": "D", "reference": "50928063630", "description": "QUORIN SOV IN TARINVA SOVALMORI IN", "page": 1, "rowOnPage": 2 },
                    { "postingDate": "2026-09-26", "amount": "121.68", "direction": "D", "reference": "55387448351", "description": "QUORIN SOV IN TARINVA SOVALMORI IN", "page": 1, "rowOnPage": 3 },
                    { "postingDate": "2026-10-01", "amount": "368.94", "direction": "D", "reference": "60546505898", "description": "QUORIN SOV IN TARINVA SOVALMORI IN", "page": 1, "rowOnPage": 4 },
                    { "postingDate": "2026-10-02", "amount": "1076.40", "direction": "D", "reference": "47396517162", "description": "QUORIN SOV IN R BORENMO SOVALMORI IN", "page": 1, "rowOnPage": 5 },
                    { "postingDate": "2026-10-08", "amount": "521.86", "direction": "D", "reference": "22696958774", "description": "QUORIN SOV IN R BORENMO SOVALMORI IN", "page": 1, "rowOnPage": 6 },
                    { "postingDate": "2026-10-09", "amount": "166.76", "direction": "D", "reference": "95035525237", "description": "QUORIN SOV IN TARINVA SOVALMORI IN", "page": 1, "rowOnPage": 7 },
                    { "postingDate": "2026-10-09", "amount": "1173.90", "direction": "D", "reference": "72479928764", "description": "QUORIN SOV IN TARINVA SOVALMORI IN", "page": 1, "rowOnPage": 8 }
                  ]
                }
                """;

            var handler = new ReplayHttpHandler(_ =>
            {
                var envelope = JsonSerializer.Serialize(new
                {
                    id = "chatcmpl-icici",
                    @object = "chat.completion",
                    created = 1733900000,
                    model = "gpt-6-luna",
                    choices = new[]
                    {
                        new
                        {
                            index = 0,
                            message = new { role = "assistant", content = validIciciJson },
                            finish_reason = "stop",
                        },
                    },
                    usage = new { prompt_tokens = 2900, completion_tokens = 620, total_tokens = 3520 },
                });
                return (HttpStatusCode.OK, envelope);
            });

            var gateway = new LlmGateway(
                dbOwner,
                keyStore,
                new FixedTimeProvider(new DateTimeOffset(2026, 12, 11, 14, 30, 0, TimeSpan.Zero)),
                NullLogger<LlmGateway>.Instance,
                () => new HttpClient(handler));

            var wordDoc = WordDocumentJson.ReadFromFile(LocateFixturePath("cards", "icici", "icici-amazon-1026.words.json"));
            var request = CardStatementExtraction.BuildCardRequest(DocTypes.IciciCard, documentId: null, wordDoc);

            request.Purpose.ShouldBe(LlmCallPurposes.ExtractCard);
            request.DocumentText.ShouldContain("SerNo.");
            request.DocumentText.ShouldContain("11,584.56 CR");

            var result = await gateway.ExtractCardStatementAsync(request, CancellationToken.None);
            var ok = ExtractedStatementVerifier.Verify(
                DocTypes.IciciCard,
                result.JsonPayload,
                result.ModelReturned,
                CardStatementExtraction.FormatParserVersion(request.PromptVersion, request.SchemaVersion));

            ok.Passed.ShouldBeTrue(ok.FailedDetail);
            ok.StagedStatement.ShouldNotBeNull();
            ok.StagedStatement.DocType.ShouldBe(DocTypes.IciciCard);
            ok.StagedStatement.Sections[0].MaskedLast4.ShouldBe("4727");
            ok.StagedStatement.Sections[0].ClosingBalance.ShouldBe(Money.FromDecimal(3527.82m));
            ok.StagedStatement.Sections[0].Lines.Count.ShouldBe(8);
            ok.StagedStatement.Sections[0].Lines[0].Reference.ShouldBe("69539249968");

            var tampered = validIciciJson.Replace("\"closingBalance\": \"3527.82\"", "\"closingBalance\": \"4527.82\"", StringComparison.Ordinal);
            var bad = ExtractedStatementVerifier.Verify(DocTypes.IciciCard, tampered);
            bad.Passed.ShouldBeFalse();
            bad.FailedCheck.ShouldBe("closing_balance");
        }
        finally
        {
            Directory.Delete(keysDir, recursive: true);
        }
    }

    private static string LocateFixturePath(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(
                [dir.FullName, "tests", "TrueTally.Importers.Tests", "Fixtures", .. relativeParts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate fixture '{Path.Combine(relativeParts)}'.");
    }

    private sealed class ReplayHttpHandler(Func<string, (HttpStatusCode Status, string Body)> responder)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var (status, responseJson) = responder(body);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
            };
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class TemporaryLocalDb : IDbContextFactory<TrueTallyDbContext>, IAsyncDisposable
    {
        private readonly string _connectionString;
        private readonly DbContextOptions<TrueTallyDbContext> _options;

        public TemporaryLocalDb()
        {
            var dbName = $"tt_test_{Guid.NewGuid():N}";
            _connectionString = LocalDbGuard.BuildLocalDbConnectionString(dbName);
            LocalDbGuard.EnsureLocalDb(_connectionString);
            _options = new DbContextOptionsBuilder<TrueTallyDbContext>()
                .UseSqlServer(_connectionString)
                .Options;
        }

        public TrueTallyDbContext CreateDbContext() => new(_options);

        public async Task InitializeAsync()
        {
            await using var db = CreateDbContext();
            await db.Database.MigrateAsync();
        }

        public async ValueTask DisposeAsync()
        {
            LocalDbGuard.EnsureLocalDb(_connectionString);
            await using var db = CreateDbContext();
            SqlConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
