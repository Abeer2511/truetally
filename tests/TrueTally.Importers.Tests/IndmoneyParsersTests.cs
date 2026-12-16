using ClosedXML.Excel;
using Shouldly;
using TrueTally.Core;
using TrueTally.Importers;

namespace TrueTally.Importers.Tests;

public sealed class IndmoneyParsersTests
{
    [Fact]
    public void Detector_identifies_all_three_indmoney_xlsx_fixtures_and_rejects_encrypted_cfb()
    {
        var lrsBytes = File.ReadAllBytes(LocateFixturePath("lrs.xlsx"));
        var walletBytes = File.ReadAllBytes(LocateFixturePath("wallet.xlsx"));
        var holdingsBytes = File.ReadAllBytes(LocateFixturePath("holdings.xlsx"));

        var lrsInsp = DocumentTypeDetector.InspectForUpload("lrs.xlsx", lrsBytes);
        lrsInsp.Outcome.ShouldBe(UploadInspectionOutcome.Queued);
        lrsInsp.DocType.ShouldBe(DocTypes.IndmoneyLrs);

        var walletInsp = DocumentTypeDetector.InspectForUpload("wallet.xlsx", walletBytes);
        walletInsp.Outcome.ShouldBe(UploadInspectionOutcome.Queued);
        walletInsp.DocType.ShouldBe(DocTypes.IndmoneyWallet);

        var holdingsInsp = DocumentTypeDetector.InspectForUpload("holdings.xlsx", holdingsBytes);
        holdingsInsp.Outcome.ShouldBe(UploadInspectionOutcome.Queued);
        holdingsInsp.DocType.ShouldBe(DocTypes.IndmoneyHoldings);

        byte[] encryptedCfb = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0x00, 0x00];
        var encInsp = DocumentTypeDetector.InspectForUpload("protected.xlsx", encryptedCfb);
        encInsp.Outcome.ShouldBe(UploadInspectionOutcome.PasswordProtected);

        var badInsp = DocumentTypeDetector.InspectForUpload("broken.xlsx", [0x50, 0x4B, 0x03, 0x04, 0x00]);
        badInsp.Outcome.ShouldBe(UploadInspectionOutcome.Queued);
        badInsp.DocType.ShouldBe(DocTypes.Unknown);
    }

    [Fact]
    public void Parses_lrs_fixture_verifies_summary_and_rejects_summary_mismatch_without_leaking_text()
    {
        var bytes = File.ReadAllBytes(LocateFixturePath("lrs.xlsx"));
        var lrs = IndmoneyLrsParser.ParseWorkbook(bytes);

        lrs.Rows.Count.ShouldBe(5);
        lrs.Rows.Count(static r => r.IsDeposit).ShouldBe(4);
        lrs.Rows.Count(static r => !r.IsDeposit).ShouldBe(1);
        lrs.TotalInr.ShouldBe(59199.79m);
        lrs.TotalGstInr.ShouldBe(180.00m);
        lrs.TotalUsd.ShouldBe(534.45m);

        var withdrawal = lrs.Rows.Single(static r => !r.IsDeposit);
        withdrawal.UsdAmount.ShouldBe(-50.00m);
        withdrawal.TcsCharged.ShouldBe(0m);
        withdrawal.BankFixedFee.ShouldBe(0m);

        var parsed = IndmoneyLrsParser.ToParsedStatement(lrs);
        parsed.DocType.ShouldBe(DocTypes.IndmoneyLrs);
        parsed.NonEmptySections.Count.ShouldBe(1);
        parsed.NonEmptySections[0].Lines.Count.ShouldBe(5);

        // Tamper summary INR total in a synthetic workbook -> throws privacy-safe StatementParseException.
        var badBytes = BuildSyntheticLrsXlsx(summaryTotalInrOverride: 99999.00m);
        var ex = Should.Throw<StatementParseException>(() => IndmoneyLrsParser.ParseWorkbook(badBytes));
        ex.Code.ShouldBe("lrs_summary_mismatch");
        ex.Message.ShouldNotContain("SYNTHBANK");
    }

    [Fact]
    public void Parses_wallet_fixture_skips_settlement_duplicates_trims_line_breaks_and_rebuilds_holdings()
    {
        var bytes = File.ReadAllBytes(LocateFixturePath("wallet.xlsx"));
        var wallet = IndmoneyWalletParser.ParseWorkbook(bytes);

        wallet.PeriodStart.ShouldBe(new DateOnly(2025, 1, 1));
        wallet.PeriodEnd.ShouldBe(new DateOnly(2026, 12, 6));
        wallet.TotalMoneyInUsd.ShouldBe(418.98m);
        wallet.TotalMoneyOutUsd.ShouldBe(418.98m);
        wallet.Rows.Count(static r => r.IsSettlementDuplicate).ShouldBe(2);

        var parsed = IndmoneyWalletParser.ToParsedStatement(wallet);
        parsed.DocType.ShouldBe(DocTypes.IndmoneyWallet);
        parsed.NonEmptySections[0].Lines.Any(static l => l.Description.Contains("Settlement", StringComparison.OrdinalIgnoreCase)).ShouldBeFalse();

        // Synthetic wallet with stray newlines + BUY/SELL + overlapping duplicate export.
        var w1 = BuildSyntheticWalletXlsx(
            rows:
            [
                (new DateOnly(2026, 5, 1), "DEPOSIT", "Deposit\nof $100", "Money In", 100.00m, null, 0m, 0m, 0m, 100.00m),
                (new DateOnly(2026, 5, 1), "DEPOSIT SETTLEMENT", "Settlement\nof $100", "Money In", 100.00m, null, 0m, 0m, 0m, 100.00m),
                (new DateOnly(2026, 5, 2), "BUY", "Bought\n1.0 AAPL", "Money Out", 80.00m, "AAPL", 1.00000000m, 80.00m, 0m, 20.00m),
                (new DateOnly(2026, 5, 3), "COMMISSION", "Commission\nfee", "Money Out", 0.25m, null, 0m, 0m, 0.25m, 19.75m),
            ],
            totalIn: 100.00m,
            totalOut: 80.25m);

        var w2Overlapping = BuildSyntheticWalletXlsx(
            rows:
            [
                (new DateOnly(2026, 5, 2), "BUY", "Bought\n1.0 AAPL", "Money Out", 80.00m, "AAPL", 1.00000000m, 80.00m, 0m, 20.00m),
                (new DateOnly(2026, 5, 4), "SELL", "Sold 0.25 AAPL", "Money In", 25.00m, "AAPL", 0.25000000m, 100.00m, 0m, 44.75m),
            ],
            totalIn: 25.00m,
            totalOut: 80.00m);

        var parsed1 = IndmoneyWalletParser.ParseWorkbook(w1);
        parsed1.Rows.ShouldAllBe(static r => !r.Description.Contains('\n'));

        var parsed2 = IndmoneyWalletParser.ParseWorkbook(w2Overlapping);
        var rebuilt = IndmoneyWalletParser.RebuildHoldingsByTicker([parsed1, parsed2]);
        rebuilt.ContainsKey("AAPL").ShouldBeTrue();
        rebuilt["AAPL"].Units.ShouldBe(0.75000000m);
        rebuilt["AAPL"].InvestedUsd.ShouldBe(60.0000m);
    }

    [Fact]
    public void Parses_holdings_fixture_checks_4_decimal_math_and_enforces_ten_cent_wallet_tolerance()
    {
        var bytes = File.ReadAllBytes(LocateFixturePath("holdings.xlsx"));
        var holdings = IndmoneyHoldingsParser.ParseWorkbook(bytes);

        holdings.AsOfDate.ShouldBe(new DateOnly(2026, 12, 16));
        holdings.Rows.Count.ShouldBe(8);

        var mathCheck = IndmoneyHoldingsParser.Verify(holdings, rebuiltWalletHoldings: null);
        mathCheck.Passed.ShouldBeTrue();

        var json = IndmoneyHoldingsParser.SerializeReviewJson(holdings);
        IndmoneyHoldingsParser.TryParseReviewJson(json, out var roundTripped).ShouldBeTrue();
        roundTripped!.Rows.Count.ShouldBe(8);

        // Wallet reconciliation <= $0.10 passes; > $0.10 fails.
        var walletMap = new Dictionary<string, RebuiltWalletHolding>(StringComparer.OrdinalIgnoreCase)
        {
            ["AAPL"] = new RebuiltWalletHolding("AAPL", 1.00000000m, 100.00m),
        };

        var withinTolerance = IndmoneyHoldingsParser.ParseWorkbook(
            BuildSyntheticHoldingsXlsx(qty: 1.00080000m, marketPrice: 100.00m, marketValue: 100.0800m, invested: 100.00m, unrealized: 0.0800m));
        IndmoneyHoldingsParser.Verify(withinTolerance, walletMap).Passed.ShouldBeTrue();

        var overTolerance = IndmoneyHoldingsParser.ParseWorkbook(
            BuildSyntheticHoldingsXlsx(qty: 1.00150000m, marketPrice: 100.00m, marketValue: 100.1500m, invested: 100.00m, unrealized: 0.1500m));
        var failResult = IndmoneyHoldingsParser.Verify(overTolerance, walletMap);
        failResult.Passed.ShouldBeFalse();
        failResult.FailedCheck.ShouldBe("holdings_wallet_reconciliation");

        // Tampered market value fails 4-decimal math check.
        var badMath = IndmoneyHoldingsParser.ParseWorkbook(
            BuildSyntheticHoldingsXlsx(qty: 1.00000000m, marketPrice: 100.00m, marketValue: 105.0000m, invested: 100.00m, unrealized: 5.0000m));
        var mathFail = IndmoneyHoldingsParser.Verify(badMath, rebuiltWalletHoldings: null);
        mathFail.Passed.ShouldBeFalse();
        mathFail.FailedCheck.ShouldBe("holdings_market_value_math");
    }

    internal static byte[] BuildSyntheticLrsXlsx(decimal? summaryTotalInrOverride = null)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("LRS Report");
        ws.Cell(1, 1).Value = "Name";
        ws.Cell(1, 2).Value = "Synthetic Owner";
        ws.Cell(2, 1).Value = "Financial Year";
        ws.Cell(2, 2).Value = "2026-27";
        ws.Cell(3, 1).Value = "Total funds converted(INR)";
        ws.Cell(3, 2).Value = summaryTotalInrOverride ?? 9955.00m;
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

    internal static byte[] BuildSyntheticWalletXlsx(
        IReadOnlyList<(DateOnly Date, string Type, string Desc, string Movement, decimal Amount, string? Ticker, decimal Qty, decimal Price, decimal Comm, decimal Balance)> rows,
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
            ws.Cell(r, 6).Value = row.Ticker ?? string.Empty;
            ws.Cell(r, 7).Value = row.Qty;
            ws.Cell(r, 8).Value = row.Price;
            ws.Cell(r, 9).Value = row.Comm;
            ws.Cell(r, 10).Value = row.Balance;
            ws.Cell(r, 11).Value = row.Balance;
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    internal static byte[] BuildSyntheticHoldingsXlsx(
        decimal qty,
        decimal marketPrice,
        decimal marketValue,
        decimal invested,
        decimal unrealized,
        string symbol = "AAPL",
        string name = "Apple Inc")
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Holdings Report");
        ws.Cell(1, 1).Value = "Holdings Details";
        ws.Cell(2, 1).Value = "As Of Date";
        ws.Cell(2, 2).Value = "2026-05-31";
        ws.Cell(3, 1).Value = "Account Number";
        ws.Cell(3, 2).Value = "99001122";

        string[] headers =
        [
            "Symbol", "Name", "Quantity", "($) Cost Price", "($) Invested Value",
            "($) Market Price", "($) Market Value", "($) Unrealized Returns", "Broker",
        ];
        for (var c = 0; c < headers.Length; c++)
        {
            ws.Cell(6, c + 1).Value = headers[c];
        }

        ws.Cell(7, 1).Value = symbol;
        ws.Cell(7, 2).Value = name;
        ws.Cell(7, 3).Value = qty;
        ws.Cell(7, 4).Value = qty > 0 ? decimal.Round(invested / qty, 6) : 0m;
        ws.Cell(7, 5).Value = invested;
        ws.Cell(7, 6).Value = marketPrice;
        ws.Cell(7, 7).Value = marketValue;
        ws.Cell(7, 8).Value = unrealized;
        ws.Cell(7, 9).Value = "INDMONEY GLOBAL";

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static string LocateFixturePath(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(
                dir.FullName, "tests", "TrueTally.Importers.Tests", "Fixtures", "indmoney", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate fixture '{fileName}'.");
    }
}
