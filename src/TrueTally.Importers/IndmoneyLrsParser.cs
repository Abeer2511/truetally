using System.Globalization;
using ClosedXML.Excel;
using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Deterministic ClosedXML parser for INDmoney LRS reports (architecture §4.8, D-075).
/// </summary>
public static class IndmoneyLrsParser
{
    public const string ParserName = "indmoney_lrs";
    public const string ParserVersion = "1.0.0";
    private const decimal SummaryTolerance = 0.02m;
    private const decimal FxRowToleranceUsd = 0.05m;

    public static IndmoneyLrsStatement ParseWorkbook(byte[] bytes)
    {
        using var workbook = IndmoneyWorkbookHelpers.OpenWorkbook(bytes);
        return ParseWorkbook(workbook);
    }

    internal static IndmoneyLrsStatement ParseWorkbook(XLWorkbook workbook)
    {
        var (sheet, headerRow) = FindSheetAndHeader(workbook);
        if (sheet is null || headerRow is null)
        {
            throw new StatementParseException("unknown_layout", "lrs_header", "workbook");
        }

        var colMap = IndmoneyWorkbookHelpers.ReadHeaderColumnMap(sheet, headerRow.Value);
        var dateCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Transaction Date");
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "Bank Used", prefixMatch: false, out var bankCol);
        var movementCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Money Movement");
        var inrCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "INR Amount");
        var gstCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "GST Charged");
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "TCS Charged", prefixMatch: true, out var tcsCol);
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "Bank Fixed Fee", prefixMatch: true, out var fixedFeeCol);
        var rateCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Exchange Rate");
        var usdCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "USD Amount");
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "Broker", prefixMatch: false, out var brokerCol);

        var maxCol = colMap.Values.Max();
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? headerRow.Value;

        var rows = new List<IndmoneyLrsRow>();
        for (var r = headerRow.Value + 1; r <= lastRow; r++)
        {
            if (IndmoneyWorkbookHelpers.IsRowBlankOrDisclaimer(sheet, r, maxCol))
            {
                break;
            }

            if (!IndmoneyWorkbookHelpers.TryReadDate(sheet.Cell(r, dateCol), out var txDate))
            {
                throw new StatementParseException("invalid_date", "lrs_date", $"row {r}");
            }

            var movement = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, movementCol));
            if (!string.Equals(movement, "Deposit", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(movement, "Withdrawal", StringComparison.OrdinalIgnoreCase))
            {
                throw new StatementParseException("invalid_movement", "lrs_movement", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, inrCol), out var rawInr) || rawInr is null || rawInr < 0m)
            {
                throw new StatementParseException("invalid_amount", "lrs_inr_amount", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, gstCol), out var rawGst))
            {
                throw new StatementParseException("invalid_amount", "lrs_gst", $"row {r}");
            }

            decimal? rawTcs = null;
            if (tcsCol > 0 && !IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, tcsCol), out rawTcs))
            {
                throw new StatementParseException("invalid_amount", "lrs_tcs", $"row {r}");
            }

            decimal? rawFixedFee = null;
            if (fixedFeeCol > 0 && !IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, fixedFeeCol), out rawFixedFee))
            {
                throw new StatementParseException("invalid_amount", "lrs_bank_fee", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, rateCol), out var rawRate))
            {
                throw new StatementParseException("invalid_amount", "lrs_exchange_rate", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, usdCol), out var rawUsd) || rawUsd is null || rawUsd == 0m)
            {
                throw new StatementParseException("invalid_amount", "lrs_usd_amount", $"row {r}");
            }

            var isDeposit = string.Equals(movement, "Deposit", StringComparison.OrdinalIgnoreCase);
            var inrAmount = decimal.Round(rawInr.Value, 2, MidpointRounding.AwayFromZero);
            var gstCharged = decimal.Round(rawGst ?? 0m, 2, MidpointRounding.AwayFromZero);
            var tcsCharged = decimal.Round(rawTcs ?? 0m, 2, MidpointRounding.AwayFromZero);
            var bankFixedFee = decimal.Round(rawFixedFee ?? 0m, 2, MidpointRounding.AwayFromZero);
            var exchangeRate = decimal.Round(rawRate ?? 0m, 6, MidpointRounding.AwayFromZero);

            // Architecture §4.8: USD withdrawals are negative.
            var signedUsd = isDeposit
                ? Math.Abs(decimal.Round(rawUsd.Value, 2, MidpointRounding.AwayFromZero))
                : -Math.Abs(decimal.Round(rawUsd.Value, 2, MidpointRounding.AwayFromZero));

            if (isDeposit && exchangeRate > 0m)
            {
                var expectedUsd = decimal.Round(inrAmount / exchangeRate, 2, MidpointRounding.AwayFromZero);
                if (Math.Abs(expectedUsd - signedUsd) > FxRowToleranceUsd)
                {
                    throw new StatementParseException(
                        "lrs_fx_mismatch",
                        "lrs_fx_mismatch",
                        $"row {r}",
                        expectedUsd.ToString("0.00", CultureInfo.InvariantCulture),
                        signedUsd.ToString("0.00", CultureInfo.InvariantCulture));
                }
            }

            var bankUsed = bankCol > 0 ? NullIfEmpty(IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, bankCol))) : null;
            var broker = brokerCol > 0 ? NullIfEmpty(IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, brokerCol))) : null;

            rows.Add(new IndmoneyLrsRow(
                RowNumber: r,
                TransactionDate: txDate,
                BankUsed: bankUsed,
                MoneyMovement: isDeposit ? "Deposit" : "Withdrawal",
                InrAmount: inrAmount,
                GstCharged: gstCharged,
                TcsCharged: tcsCharged,
                BankFixedFee: bankFixedFee,
                ExchangeRate: exchangeRate,
                UsdAmount: signedUsd,
                Broker: broker));
        }

        VerifySummaryTotals(sheet, headerRow.Value, rows);

        var totalInr = decimal.Round(rows.Sum(static x => x.InrAmount), 2, MidpointRounding.AwayFromZero);
        var totalGst = decimal.Round(rows.Sum(static x => x.GstCharged), 2, MidpointRounding.AwayFromZero);
        var totalUsd = decimal.Round(rows.Sum(static x => x.UsdAmount), 2, MidpointRounding.AwayFromZero);
        var periodStart = rows.Count > 0 ? rows.Min(static x => x.TransactionDate) : DateOnly.FromDateTime(DateTime.UtcNow);
        var periodEnd = rows.Count > 0 ? rows.Max(static x => x.TransactionDate) : periodStart;

        return new IndmoneyLrsStatement(
            PeriodStart: periodStart,
            PeriodEnd: periodEnd,
            TotalInr: totalInr,
            TotalGstInr: totalGst,
            TotalUsd: totalUsd,
            Rows: rows);
    }

    public static ParsedStatement ToParsedStatement(IndmoneyLrsStatement lrs)
    {
        ArgumentNullException.ThrowIfNull(lrs);

        var chronological = lrs.Rows
            .OrderBy(static r => r.TransactionDate)
            .ThenBy(static r => r.RowNumber)
            .ToList();

        var occMap = new Dictionary<(DateOnly Date, decimal Amount, string Direction, string? Ref), int>();
        var parsedLines = new List<ParsedStatementLine>(chronological.Count);
        var runningUsd = 0m;

        for (var i = 0; i < chronological.Count; i++)
        {
            var row = chronological[i];
            runningUsd = decimal.Round(runningUsd + row.UsdAmount, 2, MidpointRounding.AwayFromZero);
            var absUsd = Money.FromDecimal(Math.Abs(row.UsdAmount));
            var direction = row.IsDeposit ? LineDirections.Credit : LineDirections.Debit;
            var refTag = row.IsDeposit ? "LRS-DEP" : "LRS-WDR";

            var key = (row.TransactionDate, absUsd.Amount, direction, (string?)refTag);
            occMap[key] = occMap.GetValueOrDefault(key) + 1;
            var occ = (byte)occMap[key];

            var fxDisplay = row.ExchangeRate > 0m ? row.ExchangeRate.ToString("0.####", CultureInfo.InvariantCulture) : "derived";
            var gstText = row.TotalFeeInr > 0m
                ? $"; fee ₹{row.TotalFeeInr.ToString("0.00", CultureInfo.InvariantCulture)}"
                : string.Empty;
            var desc = row.IsDeposit
                ? $"INDmoney LRS Deposit (${absUsd.ToApiString()} @ {fxDisplay}, ₹{row.InrAmount.ToString("0.00", CultureInfo.InvariantCulture)}{gstText})"
                : $"INDmoney LRS Withdrawal (${absUsd.ToApiString()}, ₹{row.InrAmount.ToString("0.00", CultureInfo.InvariantCulture)}{gstText})";

            parsedLines.Add(new ParsedStatementLine(
                SectionIndex: 0,
                LineIndex: i,
                PostingDate: row.TransactionDate,
                ValueDate: row.TransactionDate,
                Amount: absUsd,
                Direction: direction,
                RunningBalance: Money.FromDecimal(runningUsd),
                Reference: refTag,
                Occurrence: occ,
                Description: desc,
                Channel: Channels.Other,
                UpiKind: null,
                CounterpartyName: row.Broker ?? "INDMONEY GLOBAL",
                CounterpartyVpa: null,
                CounterpartyBank: row.BankUsed,
                Page: 1,
                RowOnPage: (short)Math.Min(short.MaxValue, row.RowNumber)));
        }

        var section = new ParsedStatementSection(
            SectionIndex: 0,
            AccountType: "US_BROKER",
            IsLiabilityAccount: false,
            MaskedAccountNumber: null,
            MaskedLast4: null,
            PeriodStart: lrs.PeriodStart,
            PeriodEnd: lrs.PeriodEnd,
            OpeningBalance: Money.Zero,
            ClosingBalance: Money.FromDecimal(runningUsd),
            HasTransactionTable: parsedLines.Count > 0,
            Lines: parsedLines,
            RoundingAdjustments: []);

        return new ParsedStatement(
            DocType: DocTypes.IndmoneyLrs,
            ParserName: ParserName,
            ParserVersion: ParserVersion,
            PageCount: 1,
            Sections: [section]);
    }

    internal static (IXLWorksheet? Sheet, int? HeaderRow) FindSheetAndHeader(XLWorkbook workbook)
    {
        foreach (var sheet in workbook.Worksheets)
        {
            var headerRow = IndmoneyWorkbookHelpers.FindHeaderRow(sheet, "Transaction Date");
            if (headerRow is int r)
            {
                var cols = IndmoneyWorkbookHelpers.ReadHeaderColumnMap(sheet, r);
                if (cols.ContainsKey("Money Movement") && cols.ContainsKey("INR Amount") && cols.ContainsKey("USD Amount"))
                {
                    return (sheet, r);
                }
            }
        }

        return (null, null);
    }

    private static void VerifySummaryTotals(IXLWorksheet sheet, int headerRow, IReadOnlyList<IndmoneyLrsRow> rows)
    {
        var summary = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        for (var r = 1; r < headerRow; r++)
        {
            var label = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, 1));
            if (string.IsNullOrEmpty(label))
            {
                continue;
            }

            if (IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, 2), out var val) && val is decimal d)
            {
                summary[label] = d;
            }
        }

        var depInr = decimal.Round(rows.Where(static x => x.IsDeposit).Sum(static x => x.InrAmount), 2, MidpointRounding.AwayFromZero);
        var wdrInr = decimal.Round(rows.Where(static x => !x.IsDeposit).Sum(static x => x.InrAmount), 2, MidpointRounding.AwayFromZero);
        var totInr = decimal.Round(depInr + wdrInr, 2, MidpointRounding.AwayFromZero);

        var depGst = decimal.Round(rows.Where(static x => x.IsDeposit).Sum(static x => x.GstCharged), 2, MidpointRounding.AwayFromZero);
        var wdrGst = decimal.Round(rows.Where(static x => !x.IsDeposit).Sum(static x => x.GstCharged), 2, MidpointRounding.AwayFromZero);
        var totGst = decimal.Round(depGst + wdrGst, 2, MidpointRounding.AwayFromZero);

        var depUsd = decimal.Round(rows.Where(static x => x.IsDeposit).Sum(static x => x.UsdAmount), 2, MidpointRounding.AwayFromZero);
        var wdrUsd = decimal.Round(rows.Where(static x => !x.IsDeposit).Sum(static x => x.UsdAmount), 2, MidpointRounding.AwayFromZero);
        var totUsd = decimal.Round(depUsd + wdrUsd, 2, MidpointRounding.AwayFromZero);

        CheckSummaryField(summary, "Total funds converted(INR)", totInr, "lrs_summary_total_inr");
        CheckSummaryField(summary, "a. Total funds converted(INR) for Deposit", depInr, "lrs_summary_deposit_inr");
        CheckSummaryField(summary, "b. Total funds converted(INR) for withdrawals", wdrInr, "lrs_summary_withdrawal_inr");
        CheckSummaryField(summary, "Total GST paid(INR)", totGst, "lrs_summary_total_gst");
        CheckSummaryField(summary, "a. Total GST paid(INR) for Deposits", depGst, "lrs_summary_deposit_gst");
        CheckSummaryField(summary, "b. Total GST paid(INR) for Withdrawals", wdrGst, "lrs_summary_withdrawal_gst");
        CheckSummaryField(summary, "Total funds(USD)", totUsd, "lrs_summary_total_usd");
        CheckSummaryField(summary, "a. Total funds(USD) for Deposits", depUsd, "lrs_summary_deposit_usd");
        CheckSummaryField(summary, "b. Total funds(USD) for Withdrawals", wdrUsd, "lrs_summary_withdrawal_usd");
    }

    private static void CheckSummaryField(
        IReadOnlyDictionary<string, decimal> summary,
        string label,
        decimal computed,
        string checkName)
    {
        if (!summary.TryGetValue(label, out var printed))
        {
            return;
        }

        var roundedPrinted = decimal.Round(printed, 2, MidpointRounding.AwayFromZero);
        if (Math.Abs(roundedPrinted - computed) > SummaryTolerance)
        {
            throw new StatementParseException(
                "lrs_summary_mismatch",
                checkName,
                "summary",
                computed.ToString("0.00", CultureInfo.InvariantCulture),
                roundedPrinted.ToString("0.00", CultureInfo.InvariantCulture));
        }
    }

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
