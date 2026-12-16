using System.Globalization;
using System.Text.Json;
using ClosedXML.Excel;
using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Deterministic ClosedXML parser and verifier for INDmoney Holdings exports (architecture §4.8, D-075).
/// </summary>
public static class IndmoneyHoldingsParser
{
    public const string ParserName = "indmoney_holdings";
    public const string ParserVersion = "1.0.0";
    public const decimal HoldingsMathTolerance = 0.0001m;
    public const decimal WalletReconciliationToleranceUsd = 0.10m;

    private static readonly JsonSerializerOptions ReviewJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static IndmoneyHoldingsStatement ParseWorkbook(byte[] bytes)
    {
        using var workbook = IndmoneyWorkbookHelpers.OpenWorkbook(bytes);
        return ParseWorkbook(workbook);
    }

    internal static IndmoneyHoldingsStatement ParseWorkbook(XLWorkbook workbook)
    {
        var (sheet, headerRow) = FindSheetAndHeader(workbook);
        if (sheet is null || headerRow is null)
        {
            throw new StatementParseException("unknown_layout", "holdings_header", "workbook");
        }

        DateOnly? asOfDate = null;
        string? accountNumber = null;
        for (var r = 1; r < headerRow.Value; r++)
        {
            var label = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, 1));
            if (label.Equals("As Of Date", StringComparison.OrdinalIgnoreCase))
            {
                if (!IndmoneyWorkbookHelpers.TryReadDate(sheet.Cell(r, 2), out var parsedDate))
                {
                    throw new StatementParseException("invalid_date", "holdings_as_of_date", $"row {r}");
                }

                asOfDate = parsedDate;
            }
            else if (label.Equals("Account Number", StringComparison.OrdinalIgnoreCase))
            {
                var accText = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, 2));
                if (!string.IsNullOrWhiteSpace(accText))
                {
                    accountNumber = accText;
                }
            }
        }

        if (asOfDate is null)
        {
            throw new StatementParseException("unknown_layout", "holdings_as_of_date", "header");
        }

        var colMap = IndmoneyWorkbookHelpers.ReadHeaderColumnMap(sheet, headerRow.Value);
        var symbolCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Symbol");
        var nameCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Name");
        var qtyCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "Quantity");
        var costPriceCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "($) Cost Pri", prefixMatch: true);
        var investedCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "($) Invested", prefixMatch: true);
        var marketPriceCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "($) Market P", prefixMatch: true);
        var marketValueCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "($) Market V", prefixMatch: true);
        var unrealizedCol = IndmoneyWorkbookHelpers.FindRequiredColumn(colMap, "($) Unrealiz", prefixMatch: true);
        IndmoneyWorkbookHelpers.TryFindColumn(colMap, "Broker", prefixMatch: false, out var brokerCol);

        var maxCol = colMap.Values.Max();
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? headerRow.Value;
        var rows = new List<IndmoneyHoldingRow>();

        for (var r = headerRow.Value + 1; r <= lastRow; r++)
        {
            if (IndmoneyWorkbookHelpers.IsRowBlankOrDisclaimer(sheet, r, maxCol))
            {
                break;
            }

            var symbol = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, symbolCol)).ToUpperInvariant();
            var name = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, nameCol));
            if (string.IsNullOrEmpty(symbol) || string.IsNullOrEmpty(name))
            {
                throw new StatementParseException("invalid_row", "holdings_symbol_name", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, qtyCol), out var rawQty) || rawQty is null || rawQty < 0m)
            {
                throw new StatementParseException("invalid_quantity", "holdings_quantity", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, costPriceCol), out var rawCostPrice) || rawCostPrice is null || rawCostPrice < 0m)
            {
                throw new StatementParseException("invalid_amount", "holdings_cost_price", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, investedCol), out var rawInvested) || rawInvested is null || rawInvested < 0m)
            {
                throw new StatementParseException("invalid_amount", "holdings_invested", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, marketPriceCol), out var rawMarketPrice) || rawMarketPrice is null || rawMarketPrice < 0m)
            {
                throw new StatementParseException("invalid_amount", "holdings_market_price", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, marketValueCol), out var rawMarketValue) || rawMarketValue is null || rawMarketValue < 0m)
            {
                throw new StatementParseException("invalid_amount", "holdings_market_value", $"row {r}");
            }

            if (!IndmoneyWorkbookHelpers.TryReadDecimal(sheet.Cell(r, unrealizedCol), out var rawUnrealized) || rawUnrealized is null)
            {
                throw new StatementParseException("invalid_amount", "holdings_unrealized", $"row {r}");
            }

            var broker = brokerCol > 0 ? NullIfEmpty(IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(r, brokerCol))) : null;

            rows.Add(new IndmoneyHoldingRow(
                RowNumber: r,
                Symbol: symbol,
                Name: name,
                Quantity: decimal.Round(rawQty.Value, 8, MidpointRounding.AwayFromZero),
                CostPriceUsd: decimal.Round(rawCostPrice.Value, 6, MidpointRounding.AwayFromZero),
                InvestedUsd: decimal.Round(rawInvested.Value, 4, MidpointRounding.AwayFromZero),
                MarketPriceUsd: decimal.Round(rawMarketPrice.Value, 6, MidpointRounding.AwayFromZero),
                MarketValueUsd: decimal.Round(rawMarketValue.Value, 4, MidpointRounding.AwayFromZero),
                UnrealizedReturnsUsd: decimal.Round(rawUnrealized.Value, 4, MidpointRounding.AwayFromZero),
                Broker: broker));
        }

        return new IndmoneyHoldingsStatement(asOfDate.Value, accountNumber, rows);
    }

    public static IndmoneyHoldingsCheckResult Verify(
        IndmoneyHoldingsStatement holdings,
        IReadOnlyDictionary<string, RebuiltWalletHolding>? rebuiltWalletHoldings)
    {
        ArgumentNullException.ThrowIfNull(holdings);

        if (holdings.Rows.Count == 0)
        {
            return new IndmoneyHoldingsCheckResult(false, "no_statement_table", "no_statement_table at document");
        }

        foreach (var row in holdings.Rows)
        {
            var expectedMarketValue = decimal.Round(row.Quantity * row.MarketPriceUsd, 4, MidpointRounding.AwayFromZero);
            var actualMarketValue = decimal.Round(row.MarketValueUsd, 4, MidpointRounding.AwayFromZero);
            if (Math.Abs(expectedMarketValue - actualMarketValue) > HoldingsMathTolerance)
            {
                return new IndmoneyHoldingsCheckResult(
                    false,
                    "holdings_market_value_math",
                    $"holdings_market_value_math at row {row.RowNumber}: expected {expectedMarketValue.ToString("0.0000", CultureInfo.InvariantCulture)}, found {actualMarketValue.ToString("0.0000", CultureInfo.InvariantCulture)}");
            }

            var expectedUnrealized = decimal.Round(row.MarketValueUsd - row.InvestedUsd, 4, MidpointRounding.AwayFromZero);
            var actualUnrealized = decimal.Round(row.UnrealizedReturnsUsd, 4, MidpointRounding.AwayFromZero);
            if (Math.Abs(expectedUnrealized - actualUnrealized) > HoldingsMathTolerance)
            {
                return new IndmoneyHoldingsCheckResult(
                    false,
                    "holdings_unrealized_pnl_math",
                    $"holdings_unrealized_pnl_math at row {row.RowNumber}: expected {expectedUnrealized.ToString("0.0000", CultureInfo.InvariantCulture)}, found {actualUnrealized.ToString("0.0000", CultureInfo.InvariantCulture)}");
            }
        }

        if (rebuiltWalletHoldings is not null && rebuiltWalletHoldings.Count > 0)
        {
            var seenTickers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var row in holdings.Rows)
            {
                seenTickers.Add(row.Symbol);
                var walletQty = rebuiltWalletHoldings.TryGetValue(row.Symbol, out var rebuilt) ? rebuilt.Units : 0m;
                var qtyGap = Math.Abs(row.Quantity - walletQty);
                var usdGap = decimal.Round(qtyGap * row.MarketPriceUsd, 4, MidpointRounding.AwayFromZero);

                if (usdGap > WalletReconciliationToleranceUsd || (row.MarketPriceUsd == 0m && qtyGap > HoldingsMathTolerance))
                {
                    var expectedVal = decimal.Round(walletQty * row.MarketPriceUsd, 2, MidpointRounding.AwayFromZero);
                    var foundVal = decimal.Round(row.MarketValueUsd, 2, MidpointRounding.AwayFromZero);
                    return new IndmoneyHoldingsCheckResult(
                        false,
                        "holdings_wallet_reconciliation",
                        $"holdings_wallet_reconciliation at ticker {row.Symbol}: expected {expectedVal.ToString("0.00", CultureInfo.InvariantCulture)}, found {foundVal.ToString("0.00", CultureInfo.InvariantCulture)}");
                }
            }

            foreach (var (symbol, rebuilt) in rebuiltWalletHoldings)
            {
                if (seenTickers.Contains(symbol))
                {
                    continue;
                }

                var usdGap = Math.Abs(decimal.Round(rebuilt.InvestedUsd, 2, MidpointRounding.AwayFromZero));
                if (usdGap > WalletReconciliationToleranceUsd)
                {
                    return new IndmoneyHoldingsCheckResult(
                        false,
                        "holdings_wallet_reconciliation",
                        $"holdings_wallet_reconciliation at ticker {symbol}: expected {usdGap.ToString("0.00", CultureInfo.InvariantCulture)}, found 0.00");
                }
            }
        }

        return new IndmoneyHoldingsCheckResult(true, null, null);
    }

    public static ParsedStatement ToParsedStatement(IndmoneyHoldingsStatement holdings)
    {
        ArgumentNullException.ThrowIfNull(holdings);

        var trailing4 = ExtractedStatementVerifier.ExtractTrailingDigits(holdings.AccountNumber);
        var parsedLines = new List<ParsedStatementLine>(holdings.Rows.Count);
        decimal totalMarketUsd = 0m;

        for (var i = 0; i < holdings.Rows.Count; i++)
        {
            var row = holdings.Rows[i];
            totalMarketUsd += row.MarketValueUsd;
            var roundedMarket = decimal.Round(row.MarketValueUsd, 2, MidpointRounding.AwayFromZero);
            var roundedInvested = decimal.Round(row.InvestedUsd, 2, MidpointRounding.AwayFromZero);
            var lineAmount = roundedMarket > 0m ? roundedMarket : 0.01m;

            parsedLines.Add(new ParsedStatementLine(
                SectionIndex: 0,
                LineIndex: i,
                PostingDate: holdings.AsOfDate,
                ValueDate: holdings.AsOfDate,
                Amount: Money.FromDecimal(lineAmount),
                Direction: LineDirections.Credit,
                RunningBalance: Money.FromDecimal(roundedInvested),
                Reference: row.Symbol.Length <= 40 ? row.Symbol : row.Symbol[..40],
                Occurrence: 1,
                Description: $"{row.Symbol} — {row.Name} ({row.Quantity.ToString("0.########", CultureInfo.InvariantCulture)} units @ ${row.MarketPriceUsd.ToString("0.####", CultureInfo.InvariantCulture)})",
                Channel: Channels.Other,
                UpiKind: null,
                CounterpartyName: row.Broker ?? "INDMONEY GLOBAL",
                CounterpartyVpa: null,
                CounterpartyBank: null,
                Page: 1,
                RowOnPage: (short)Math.Min(short.MaxValue, row.RowNumber)));
        }

        var section = new ParsedStatementSection(
            SectionIndex: 0,
            AccountType: "US_BROKER",
            IsLiabilityAccount: false,
            MaskedAccountNumber: holdings.AccountNumber,
            MaskedLast4: trailing4,
            PeriodStart: holdings.AsOfDate,
            PeriodEnd: holdings.AsOfDate,
            OpeningBalance: Money.Zero,
            ClosingBalance: Money.FromDecimal(decimal.Round(totalMarketUsd, 2, MidpointRounding.AwayFromZero)),
            HasTransactionTable: parsedLines.Count > 0,
            Lines: parsedLines,
            RoundingAdjustments: []);

        return new ParsedStatement(
            DocType: DocTypes.IndmoneyHoldings,
            ParserName: ParserName,
            ParserVersion: ParserVersion,
            PageCount: 1,
            Sections: [section]);
    }

    public static string SerializeReviewJson(IndmoneyHoldingsStatement holdings)
    {
        ArgumentNullException.ThrowIfNull(holdings);
        var payload = new ReviewPayload(
            AsOfDate: holdings.AsOfDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            AccountNumber: holdings.AccountNumber,
            Rows: holdings.Rows.Select(static r => new ReviewRowPayload(
                r.RowNumber,
                r.Symbol,
                r.Name,
                r.Quantity,
                r.CostPriceUsd,
                r.InvestedUsd,
                r.MarketPriceUsd,
                r.MarketValueUsd,
                r.UnrealizedReturnsUsd,
                r.Broker)).ToList());
        return JsonSerializer.Serialize(payload, ReviewJsonOptions);
    }

    public static bool TryParseReviewJson(string json, out IndmoneyHoldingsStatement? holdings)
    {
        holdings = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<ReviewPayload>(json, ReviewJsonOptions);
            if (payload is null
                || !DateOnly.TryParseExact(payload.AsOfDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var asOf)
                || payload.Rows is null)
            {
                return false;
            }

            var rows = new List<IndmoneyHoldingRow>(payload.Rows.Count);
            foreach (var r in payload.Rows)
            {
                if (string.IsNullOrWhiteSpace(r.Symbol) || string.IsNullOrWhiteSpace(r.Name) || r.Quantity < 0m)
                {
                    return false;
                }

                rows.Add(new IndmoneyHoldingRow(
                    r.RowNumber > 0 ? r.RowNumber : rows.Count + 1,
                    r.Symbol.Trim().ToUpperInvariant(),
                    r.Name.Trim(),
                    decimal.Round(r.Quantity, 8, MidpointRounding.AwayFromZero),
                    decimal.Round(r.CostPriceUsd, 6, MidpointRounding.AwayFromZero),
                    decimal.Round(r.InvestedUsd, 4, MidpointRounding.AwayFromZero),
                    decimal.Round(r.MarketPriceUsd, 6, MidpointRounding.AwayFromZero),
                    decimal.Round(r.MarketValueUsd, 4, MidpointRounding.AwayFromZero),
                    decimal.Round(r.UnrealizedReturnsUsd, 4, MidpointRounding.AwayFromZero),
                    string.IsNullOrWhiteSpace(r.Broker) ? null : r.Broker.Trim()));
            }

            holdings = new IndmoneyHoldingsStatement(asOf, payload.AccountNumber, rows);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static (IXLWorksheet? Sheet, int? HeaderRow) FindSheetAndHeader(XLWorkbook workbook)
    {
        foreach (var sheet in workbook.Worksheets)
        {
            var headerRow = IndmoneyWorkbookHelpers.FindHeaderRow(sheet, "Symbol");
            if (headerRow is int r)
            {
                var cols = IndmoneyWorkbookHelpers.ReadHeaderColumnMap(sheet, r);
                if (cols.ContainsKey("Name")
                    && cols.ContainsKey("Quantity")
                    && IndmoneyWorkbookHelpers.TryFindColumn(cols, "($) Market V", prefixMatch: true, out _))
                {
                    return (sheet, r);
                }
            }
        }

        return (null, null);
    }

    private static string? NullIfEmpty(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private sealed record ReviewPayload(
        string AsOfDate,
        string? AccountNumber,
        IReadOnlyList<ReviewRowPayload> Rows);

    private sealed record ReviewRowPayload(
        int RowNumber,
        string Symbol,
        string Name,
        decimal Quantity,
        decimal CostPriceUsd,
        decimal InvestedUsd,
        decimal MarketPriceUsd,
        decimal MarketValueUsd,
        decimal UnrealizedReturnsUsd,
        string? Broker);
}
