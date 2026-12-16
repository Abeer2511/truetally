using System.Globalization;
using ClosedXML.Excel;
using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Deterministic ClosedXML parser for INDmoney Wallet statements (architecture §4.8, D-075).
/// </summary>
public static class IndmoneyWalletParser
{
    public const string ParserName = "indmoney_wallet";
    public const string ParserVersion = "1.0.0";
    public const string TradeChannelMarker = "INDTRADE";
    private const decimal SummaryToleranceUsd = 0.05m;

    public static IndmoneyWalletStatement ParseWorkbook(byte[] bytes)
    {
        using var workbook = IndmoneyWorkbookHelpers.OpenWorkbook(bytes);
        return ParseWorkbook(workbook);
    }

    internal static IndmoneyWalletStatement ParseWorkbook(XLWorkbook workbook)
    {
        var (sheet, headerRow) = FindSheetAndHeader(workbook);
        if (sheet is null || headerRow is null)
        {
            throw new StatementParseException("unknown_layout", "wallet_header", "workbook");
        }

        var colMap = IndmoneyWorkbookHelpers.ReadHeaderColumnMap(sheet, headerRow.Value);
        var dateCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Date");
        var typeCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Type");
        var descCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Description");
        var movementCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Money Movement");
        var amountCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "($) Amount");
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "Ticker", prefixMatch: false, out var tickerCol);
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "Quantity", prefixMatch: false, out var qtyCol);
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "($) Price", prefixMatch: false, out var priceCol);
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "($) Commission", prefixMatch: false, out var commCol);
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "($) Updated Trade Balance", prefixMatch: false, out var tradeBalCol);
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "($) Updated Withdrawable Balance", prefixMatch: false, out var withdrawBalCol);

        var (periodStartMeta, periodEndMeta, totalInMeta, totalOutMeta) = ReadMetadata(sheet, headerRow.Value);

        var maxCol = colMap.Values.Max();
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? headerRow.Value;
        var rows = new List<IndmoneyWalletRow>();

        for (var r = headerRow.Value + 1; r <= lastRow; r++)
        {
            if (IndmoneyWorkbookHelpers.IsRowBlankOrDisclaimer(sheet, r, maxCol))
            {
                break;
            }

            if (!IndmoneyWorkbookHelpers.TryReadDate(sheet.Cell(r, dateCol), out var txDate))
            {
                throw new StatementParseException("invalid_date", "wallet_date", $"row {r}");
            }

            var type = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, typeCol));
            if (string.IsNullOrEmpty(type))
            {
                throw new StatementParseException("invalid_type", "wallet_type", $"row {r}");
            }

            var description = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, descCol));
            var movement = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, movementCol));
            if (!string.Equals(movement, "Money In", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(movement, "Money Out", StringComparison.OrdinalIgnoreCase))
            {
                throw new StatementParseException("invalid_movement", "wallet_movement", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, amountCol), out var rawAmount) || rawAmount is null || rawAmount < 0m)
            {
                throw new StatementParseException("invalid_amount", "wallet_amount", $"row {r}");
            }

            var ticker = tickerCol > 0 ? NullIfEmpty(IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, tickerCol))) : null;

            decimal? qty = null;
            if (qtyCol > 0 && !IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, qtyCol), out qty))
            {
                throw new StatementParseException("invalid_quantity", "wallet_quantity", $"row {r}");
            }

            decimal? price = null;
            if (priceCol > 0 && !IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, priceCol), out price))
            {
                throw new StatementParseException("invalid_price", "wallet_price", $"row {r}");
            }

            decimal? comm = null;
            if (commCol > 0 && !IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, commCol), out comm))
            {
                throw new StatementParseException("invalid_commission", "wallet_commission", $"row {r}");
            }

            decimal? tradeBal = null;
            if (tradeBalCol > 0 && !IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, tradeBalCol), out tradeBal))
            {
                throw new StatementParseException("invalid_balance", "wallet_trade_balance", $"row {r}");
            }

            decimal? withdrawBal = null;
            if (withdrawBalCol > 0 && !IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, withdrawBalCol), out withdrawBal))
            {
                throw new StatementParseException("invalid_balance", "wallet_withdrawable_balance", $"row {r}");
            }

            rows.Add(new IndmoneyWalletRow(
                RowNumber: r,
                Date: txDate,
                Type: type.ToUpperInvariant(),
                Description: description,
                MoneyMovement: string.Equals(movement, "Money In", StringComparison.OrdinalIgnoreCase) ? "Money In" : "Money Out",
                AmountUsd: decimal.Round(rawAmount.Value, 2, MidpointRounding.AwayFromZero),
                Ticker: ticker?.ToUpperInvariant(),
                Quantity: decimal.Round(qty ?? 0m, 8, MidpointRounding.AwayFromZero),
                PriceUsd: decimal.Round(price ?? 0m, 6, MidpointRounding.AwayFromZero),
                CommissionUsd: decimal.Round(comm ?? 0m, 2, MidpointRounding.AwayFromZero),
                UpdatedTradeBalanceUsd: decimal.Round(tradeBal ?? 0m, 2, MidpointRounding.AwayFromZero),
                UpdatedWithdrawableBalanceUsd: decimal.Round(withdrawBal ?? 0m, 2, MidpointRounding.AwayFromZero)));
        }

        // Total Money In excludes DEPOSIT SETTLEMENT rows (settlement updates withdrawable balance only).
        var computedIn = decimal.Round(
            rows.Where(static r => r.IsMoneyIn && !r.IsSettlementDuplicate).Sum(static r => r.AmountUsd),
            2,
            MidpointRounding.AwayFromZero);
        var computedOut = decimal.Round(
            rows.Where(static r => !r.IsMoneyIn && !r.IsSettlementDuplicate).Sum(static r => r.AmountUsd),
            2,
            MidpointRounding.AwayFromZero);

        if (totalInMeta is decimal expectedIn && Math.Abs(expectedIn - computedIn) > SummaryToleranceUsd)
        {
            throw new StatementParseException(
                "wallet_summary_mismatch",
                "wallet_total_money_in",
                "summary",
                computedIn.ToString("0.00", CultureInfo.InvariantCulture),
                expectedIn.ToString("0.00", CultureInfo.InvariantCulture));
        }

        if (totalOutMeta is decimal expectedOut && Math.Abs(expectedOut - computedOut) > SummaryToleranceUsd)
        {
            throw new StatementParseException(
                "wallet_summary_mismatch",
                "wallet_total_money_out",
                "summary",
                computedOut.ToString("0.00", CultureInfo.InvariantCulture),
                expectedOut.ToString("0.00", CultureInfo.InvariantCulture));
        }

        var minDate = rows.Count > 0 ? rows.Min(static r => r.Date) : DateOnly.FromDateTime(DateTime.UtcNow);
        var maxDate = rows.Count > 0 ? rows.Max(static r => r.Date) : minDate;

        var periodStart = periodStartMeta ?? minDate;
        var periodEnd = periodEndMeta ?? maxDate;
        if (periodEnd < periodStart)
        {
            periodStart = minDate;
            periodEnd = maxDate;
        }

        return new IndmoneyWalletStatement(
            PeriodStart: periodStart,
            PeriodEnd: periodEnd,
            TotalMoneyInUsd: totalInMeta ?? computedIn,
            TotalMoneyOutUsd: totalOutMeta ?? computedOut,
            Rows: rows);
    }

    public static ParsedStatement ToParsedStatement(IndmoneyWalletStatement wallet)
    {
        ArgumentNullException.ThrowIfNull(wallet);

        // Skip DEPOSIT SETTLEMENT (settlement-only duplicate) and DEPOSIT/WITHDRAWAL (handled by LRS report).
        var actionable = wallet.Rows
            .Where(static r => !r.IsSettlementDuplicate && !r.IsDepositOrWithdrawal && r.AmountUsd > 0m)
            .OrderBy(static r => r.Date)
            .ThenBy(static r => r.RowNumber)
            .ToList();

        var occMap = new Dictionary<(DateOnly Date, decimal Amount, string Direction, string? Ref), int>();
        var parsedLines = new List<ParsedStatementLine>(actionable.Count);

        for (var i = 0; i < actionable.Count; i++)
        {
            var row = actionable[i];
            var amount = Money.FromDecimal(row.AmountUsd);
            var direction = row.IsMoneyIn ? LineDirections.Credit : LineDirections.Debit;
            var reference = row.IsTrade
                ? $"{TradeChannelMarker}:{row.Type}:{(row.Ticker ?? "US")}"
                : $"IND-{row.Type.Replace(' ', '_')}";
            if (reference.Length > 40)
            {
                reference = reference[..40];
            }

            var key = (row.Date, amount.Amount, direction, (string?)reference);
            occMap[key] = occMap.GetValueOrDefault(key) + 1;

            parsedLines.Add(new ParsedStatementLine(
                SectionIndex: 0,
                LineIndex: i,
                PostingDate: row.Date,
                ValueDate: row.Date,
                Amount: amount,
                Direction: direction,
                RunningBalance: Money.FromDecimal(row.UpdatedTradeBalanceUsd),
                Reference: reference,
                Occurrence: (byte)occMap[key],
                Description: string.IsNullOrWhiteSpace(row.Description) ? row.Type : row.Description,
                Channel: Channels.Other,
                UpiKind: null,
                CounterpartyName: row.Ticker,
                CounterpartyVpa: null,
                CounterpartyBank: row.Type,
                Page: 1,
                RowOnPage: (short)Math.Min(short.MaxValue, row.RowNumber)));
        }

        var chronologicalLatest = wallet.Rows
            .OrderBy(static r => r.Date)
            .ThenBy(static r => r.RowNumber)
            .LastOrDefault();
        var closingTradeBal = chronologicalLatest?.UpdatedTradeBalanceUsd ?? 0m;

        var section = new ParsedStatementSection(
            SectionIndex: 0,
            AccountType: "US_BROKER",
            IsLiabilityAccount: false,
            MaskedAccountNumber: null,
            MaskedLast4: null,
            PeriodStart: wallet.PeriodStart,
            PeriodEnd: wallet.PeriodEnd,
            OpeningBalance: Money.Zero,
            ClosingBalance: Money.FromDecimal(closingTradeBal),
            HasTransactionTable: parsedLines.Count > 0,
            Lines: parsedLines,
            RoundingAdjustments: []);

        return new ParsedStatement(
            DocType: DocTypes.IndmoneyWallet,
            ParserName: ParserName,
            ParserVersion: ParserVersion,
            PageCount: 1,
            Sections: [section]);
    }

    /// <summary>
    /// Rebuilds net USD holdings per ticker across one or more INDmoney wallet statements,
    /// deduplicating identical trade rows across overlapping exports.
    /// </summary>
    public static IReadOnlyDictionary<string, RebuiltWalletHolding> RebuildHoldingsByTicker(
        IEnumerable<IndmoneyWalletStatement> walletStatements)
    {
        ArgumentNullException.ThrowIfNull(walletStatements);

        var dedupedTrades = new Dictionary<string, IndmoneyWalletRow>(StringComparer.Ordinal);
        foreach (var statement in walletStatements)
        {
            var withinDocCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in statement.Rows)
            {
                if (!row.IsTrade || string.IsNullOrWhiteSpace(row.Ticker) || row.Quantity <= 0m)
                {
                    continue;
                }

                var baseSig = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{row.Date:yyyy-MM-dd}|{row.Type}|{row.Ticker}|{row.MoneyMovement}|{row.AmountUsd:0.00}|{row.Quantity:0.00000000}|{row.PriceUsd:0.000000}|{row.UpdatedTradeBalanceUsd:0.00}");
                withinDocCounts[baseSig] = withinDocCounts.GetValueOrDefault(baseSig) + 1;
                var fullKey = $"{baseSig}#{withinDocCounts[baseSig]}";
                dedupedTrades.TryAdd(fullKey, row);
            }
        }

        var orderedTrades = dedupedTrades.Values
            .OrderBy(static t => t.Date)
            .ThenBy(static t => string.Equals(t.Type, "BUY", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(static t => t.RowNumber)
            .ToList();

        var accumulators = new Dictionary<string, (decimal Units, decimal CostUsd)>(StringComparer.OrdinalIgnoreCase);
        foreach (var trade in orderedTrades)
        {
            var ticker = trade.Ticker!;
            accumulators.TryGetValue(ticker, out var cur);

            if (string.Equals(trade.Type, "BUY", StringComparison.OrdinalIgnoreCase))
            {
                accumulators[ticker] = (cur.Units + trade.Quantity, cur.CostUsd + trade.AmountUsd);
            }
            else if (string.Equals(trade.Type, "SELL", StringComparison.OrdinalIgnoreCase))
            {
                var soldCost = cur.Units > 0m
                    ? decimal.Round(cur.CostUsd * Math.Min(1m, trade.Quantity / cur.Units), 4, MidpointRounding.AwayFromZero)
                    : 0m;
                accumulators[ticker] = (cur.Units - trade.Quantity, cur.CostUsd - soldCost);
            }
        }

        var result = new Dictionary<string, RebuiltWalletHolding>(StringComparer.OrdinalIgnoreCase);
        foreach (var (ticker, acc) in accumulators)
        {
            var units = decimal.Round(acc.Units, 8, MidpointRounding.AwayFromZero);
            var invested = decimal.Round(acc.CostUsd, 4, MidpointRounding.AwayFromZero);
            if (Math.Abs(units) > 0.00000001m)
            {
                result[ticker] = new RebuiltWalletHolding(ticker, units, invested);
            }
        }

        return result;
    }

    internal static (IXLWorksheet? Sheet, int? HeaderRow) FindSheetAndHeader(XLWorkbook workbook)
    {
        foreach (var sheet in workbook.Worksheets)
        {
            var headerRow = IndmoneyWorkbookHelpers.FindHeaderRow(sheet, "Date");
            if (headerRow is int r)
            {
                var cols = IndmoneyWorkbookHelpers.ReadHeaderColumnMap(sheet, r);
                if (cols.ContainsKey("Type") && cols.ContainsKey("Money Movement") && cols.ContainsKey("($) Amount"))
                {
                    return (sheet, r);
                }
            }
        }

        return (null, null);
    }

    private static (DateOnly? PeriodStart, DateOnly? PeriodEnd, decimal? TotalIn, decimal? TotalOut) ReadMetadata(
        IXLWorksheet sheet,
        int headerRow)
    {
        DateOnly? periodStart = null;
        DateOnly? periodEnd = null;
        decimal? totalIn = null;
        decimal? totalOut = null;

        for (var r = 1; r < headerRow; r++)
        {
            var label = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, 1));
            if (string.IsNullOrEmpty(label))
            {
                continue;
            }

            if (label.Equals("Period From", StringComparison.OrdinalIgnoreCase)
                && IndmoneyWorkbookHelpers.TryReadDate(sheet.Cell(r, 2), out var ps))
            {
                periodStart = ps;
            }
            else if (label.Equals("Period To", StringComparison.OrdinalIgnoreCase)
                && IndmoneyWorkbookHelpers.TryReadDate(sheet.Cell(r, 2), out var pe))
            {
                periodEnd = pe;
            }
            else if (label.Equals("Total Money In ($)", StringComparison.OrdinalIgnoreCase)
                && IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, 2), out var tin)
                && tin is decimal inVal)
            {
                totalIn = decimal.Round(inVal, 2, MidpointRounding.AwayFromZero);
            }
            else if (label.Equals("Total Money Out ($)", StringComparison.OrdinalIgnoreCase)
                && IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, 2), out var tout)
                && tout is decimal outVal)
            {
                totalOut = decimal.Round(outVal, 2, MidpointRounding.AwayFromZero);
            }
        }

        return (periodStart, periodEnd, totalIn, totalOut);
    }

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
