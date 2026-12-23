using System.Globalization;
using System.Text.Json;
using TrueTally.Core;

namespace TrueTally.Importers;

public sealed record CdslCasHoldingRow(
    string Kind,
    string? Isin,
    string? Symbol,
    string Name,
    decimal? Units,
    decimal? Price,
    decimal ValueInr,
    decimal? CostInr);

public sealed record CdslCasStatement(
    string FileType,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    int ParseWarningCount,
    int AccountCount,
    IReadOnlyList<CdslCasHoldingRow> Holdings);

/// <summary>
/// Parses sanitized JSON produced by tools/casparser-bridge/parse_cas.py (casparser 1.5+ NSDLCASData schema).
/// Aggregates duplicate ISINs (or unnamed-ISIN keys) across multiple accounts/folios so each account snapshot stays unique.
/// </summary>
public static class CdslCasParser
{
    public const string ParserName = "casparser-bridge";
    public const string ParserVersion = "1.0";

    private static readonly string[] DateFormats =
    [
        "dd-MMM-yyyy",
        "d-MMM-yyyy",
        "yyyy-MM-dd",
        "dd/MM/yyyy",
        "dd-MM-yyyy",
    ];

    public static CdslCasStatement ParseBridgeJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new StatementParseException("cas_parse_failed", "empty_payload", "document");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new StatementParseException("cas_parse_failed", "invalid_json", "document");
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new StatementParseException("cas_parse_failed", "invalid_json", "document");
            }

            var fileType = ReadString(root, "file_type")?.ToUpperInvariant() ?? "CDSL";
            if (!root.TryGetProperty("statement_period", out var periodEl)
                || periodEl.ValueKind != JsonValueKind.Object)
            {
                throw new StatementParseException("cas_parse_failed", "missing_statement_period", "document");
            }

            var fromRaw = ReadString(periodEl, "from") ?? ReadString(periodEl, "from_");
            var toRaw = ReadString(periodEl, "to");
            if (!TryParseCasDate(toRaw, out var periodEnd))
            {
                throw new StatementParseException("cas_parse_failed", "invalid_statement_period", "document");
            }

            var periodStart = TryParseCasDate(fromRaw, out var parsedStart)
                ? parsedStart
                : periodEnd;
            if (periodStart > periodEnd)
            {
                periodStart = periodEnd;
            }

            var warningCount = ReadInt(root, "parse_warning_count") ?? 0;
            if (warningCount == 0
                && root.TryGetProperty("parse_warnings", out var warnArr)
                && warnArr.ValueKind == JsonValueKind.Array)
            {
                warningCount = warnArr.GetArrayLength();
            }

            var rawRows = new List<CdslCasHoldingRow>();
            var accountCount = 0;

            if (root.TryGetProperty("accounts", out var accountsEl) && accountsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var accEl in accountsEl.EnumerateArray())
                {
                    if (accEl.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    accountCount++;
                    ReadMutualFunds(accEl, rawRows);
                    ReadEquities(accEl, rawRows);
                    ReadBonds(accEl, rawRows);
                }
            }

            if (root.TryGetProperty("nps", out var npsEl) && npsEl.ValueKind == JsonValueKind.Object)
            {
                ReadNpsSchemes(npsEl, rawRows);
            }

            var aggregated = AggregateHoldings(rawRows);
            if (aggregated.Count == 0)
            {
                throw new StatementParseException("cas_parse_failed", "no_holdings", "document");
            }

            return new CdslCasStatement(
                FileType: fileType,
                PeriodStart: periodStart,
                PeriodEnd: periodEnd,
                ParseWarningCount: warningCount,
                AccountCount: accountCount,
                Holdings: aggregated);
        }
    }

    public static ParsedStatement ToParsedStatement(CdslCasStatement cas)
    {
        ArgumentNullException.ThrowIfNull(cas);

        var lines = new List<ParsedStatementLine>(cas.Holdings.Count);
        decimal totalValueInr = 0m;

        for (var i = 0; i < cas.Holdings.Count; i++)
        {
            var row = cas.Holdings[i];
            totalValueInr += row.ValueInr;

            var roundedValue = decimal.Round(row.ValueInr, 2, MidpointRounding.AwayFromZero);
            var roundedCost = row.CostInr is decimal c
                ? decimal.Round(c, 2, MidpointRounding.AwayFromZero)
                : 0m;
            var lineAmount = roundedValue > 0m ? roundedValue : 0.01m;

            var unitsText = row.Units is decimal u
                ? u.ToString("0.########", CultureInfo.InvariantCulture)
                : "?";
            var priceText = row.Price is decimal p
                ? p.ToString("0.####", CultureInfo.InvariantCulture)
                : "?";
            var kindTag = row.Kind switch
            {
                InstrumentKinds.Mf => "MF",
                InstrumentKinds.StockIn => "Stock",
                InstrumentKinds.Etf => "ETF",
                InstrumentKinds.Bond => "Bond",
                _ => "NPS/Other",
            };
            var costPart = row.CostInr is decimal costVal
                ? $" · Cost ₹{decimal.Round(costVal, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture)}"
                : string.Empty;

            var description = Truncate($"[{kindTag}] {row.Name} ({unitsText} units @ ₹{priceText}{costPart})", 400);
            var reference = row.Isin ?? row.Symbol;
            if (reference is { Length: > 40 })
            {
                reference = reference[..40];
            }

            lines.Add(new ParsedStatementLine(
                SectionIndex: 0,
                LineIndex: i,
                PostingDate: cas.PeriodEnd,
                ValueDate: cas.PeriodEnd,
                Amount: Money.FromDecimal(lineAmount),
                Direction: LineDirections.Credit,
                RunningBalance: Money.FromDecimal(roundedCost),
                Reference: reference,
                Occurrence: 1,
                Description: description,
                Channel: Channels.Other,
                UpiKind: null,
                CounterpartyName: cas.FileType == "NSDL" ? "NSDL CAS" : "CDSL CAS",
                CounterpartyVpa: null,
                CounterpartyBank: null,
                Page: 1,
                RowOnPage: (short)Math.Min(short.MaxValue, i + 1)));
        }

        var section = new ParsedStatementSection(
            SectionIndex: 0,
            AccountType: "INVESTMENT",
            IsLiabilityAccount: false,
            MaskedAccountNumber: null,
            MaskedLast4: null,
            PeriodStart: cas.PeriodStart,
            PeriodEnd: cas.PeriodEnd,
            OpeningBalance: Money.Zero,
            ClosingBalance: Money.FromDecimal(decimal.Round(totalValueInr, 2, MidpointRounding.AwayFromZero)),
            HasTransactionTable: lines.Count > 0,
            Lines: lines,
            RoundingAdjustments: []);

        return new ParsedStatement(
            DocType: DocTypes.CdslCas,
            ParserName: ParserName,
            ParserVersion: ParserVersion,
            PageCount: 1,
            Sections: [section]);
    }

    private static void ReadMutualFunds(JsonElement accEl, List<CdslCasHoldingRow> target)
    {
        if (!accEl.TryGetProperty("mutual_funds", out var mfEl) || mfEl.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var row in mfEl.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var units = ReadDecimal(row, "balance");
            var value = ReadDecimal(row, "value");
            if ((units is null or <= 0m) && (value is null or <= 0m))
            {
                continue;
            }

            var isin = NormalizeIsin(ReadString(row, "isin"));
            var amfi = TruncateNullable(ReadString(row, "amfi"), 20);
            var cleanedName = InstrumentNameCleaner.CleanDisplayName(ReadString(row, "name"));
            var name = Truncate(
                !string.IsNullOrEmpty(cleanedName) ? cleanedName : (isin ?? "Mutual Fund"),
                150);
            var price = ReadDecimal(row, "nav");
            var totalCost = ReadDecimal(row, "total_cost");
            if (totalCost is null && ReadDecimal(row, "avg_cost") is decimal avgCost && units is decimal u && u > 0m)
            {
                totalCost = decimal.Round(avgCost * u, 2, MidpointRounding.AwayFromZero);
            }

            target.Add(new CdslCasHoldingRow(
                Kind: InstrumentKinds.Mf,
                Isin: isin,
                Symbol: amfi,
                Name: name,
                Units: units is decimal un ? RoundUnits(un) : null,
                Price: price is decimal pr ? RoundPrice(pr) : null,
                ValueInr: RoundValue(value ?? 0m),
                CostInr: totalCost is decimal tc && tc > 0m ? decimal.Round(tc, 2, MidpointRounding.AwayFromZero) : null));
        }
    }

    private static void ReadEquities(JsonElement accEl, List<CdslCasHoldingRow> target)
    {
        if (!accEl.TryGetProperty("equities", out var eqEl) || eqEl.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var row in eqEl.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var units = ReadDecimal(row, "num_shares");
            var value = ReadDecimal(row, "value");
            if ((units is null or <= 0m) && (value is null or <= 0m))
            {
                continue;
            }

            var isin = NormalizeIsin(ReadString(row, "isin"));
            var symbol = TruncateNullable(ReadString(row, "symbol"), 20);
            var cleanedName = InstrumentNameCleaner.CleanDisplayName(ReadString(row, "name"));
            var name = Truncate(
                !string.IsNullOrEmpty(cleanedName) ? cleanedName : (symbol ?? isin ?? "Equity"),
                150);
            var price = ReadDecimal(row, "price");

            target.Add(new CdslCasHoldingRow(
                Kind: InstrumentKinds.StockIn,
                Isin: isin,
                Symbol: symbol,
                Name: name,
                Units: units is decimal un ? RoundUnits(un) : null,
                Price: price is decimal pr ? RoundPrice(pr) : null,
                ValueInr: RoundValue(value ?? 0m),
                CostInr: null));
        }
    }

    private static void ReadBonds(JsonElement accEl, List<CdslCasHoldingRow> target)
    {
        if (!accEl.TryGetProperty("bonds", out var bondsEl) || bondsEl.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var row in bondsEl.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var units = ReadDecimal(row, "num_bonds");
            var value = ReadDecimal(row, "value");
            if ((units is null or <= 0m) && (value is null or <= 0m))
            {
                continue;
            }

            var isin = NormalizeIsin(ReadString(row, "isin"));
            var cleanedName = InstrumentNameCleaner.CleanDisplayName(ReadString(row, "name"));
            var name = Truncate(
                !string.IsNullOrEmpty(cleanedName) ? cleanedName : (isin ?? "Bond"),
                150);
            var price = ReadDecimal(row, "market_price") ?? ReadDecimal(row, "face_value");

            target.Add(new CdslCasHoldingRow(
                Kind: InstrumentKinds.Bond,
                Isin: isin,
                Symbol: null,
                Name: name,
                Units: units is decimal un ? RoundUnits(un) : null,
                Price: price is decimal pr ? RoundPrice(pr) : null,
                ValueInr: RoundValue(value ?? 0m),
                CostInr: null));
        }
    }

    private static void ReadNpsSchemes(JsonElement npsEl, List<CdslCasHoldingRow> target)
    {
        if (!npsEl.TryGetProperty("schemes", out var schemesEl) || schemesEl.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var row in schemesEl.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var units = ReadDecimal(row, "units");
            var value = ReadDecimal(row, "value");
            if ((units is null or <= 0m) && (value is null or <= 0m))
            {
                continue;
            }

            var cleanedScheme = InstrumentNameCleaner.CleanDisplayName(ReadString(row, "scheme"));
            var schemeName = !string.IsNullOrEmpty(cleanedScheme) ? cleanedScheme : "NPS Scheme";
            var tier = TruncateNullable(ReadString(row, "tier"), 20);
            var price = ReadDecimal(row, "nav");

            target.Add(new CdslCasHoldingRow(
                Kind: InstrumentKinds.Other,
                Isin: null,
                Symbol: tier,
                Name: Truncate(schemeName, 150),
                Units: units is decimal un ? RoundUnits(un) : null,
                Price: price is decimal pr ? RoundPrice(pr) : null,
                ValueInr: RoundValue(value ?? 0m),
                CostInr: null));
        }
    }

    private static IReadOnlyList<CdslCasHoldingRow> AggregateHoldings(List<CdslCasHoldingRow> rows)
    {
        var grouped = new Dictionary<string, List<CdslCasHoldingRow>>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        foreach (var row in rows)
        {
            var key = row.Isin is not null
                ? $"ISIN|{row.Isin}"
                : $"NAME|{row.Kind}|{row.Name}";

            if (!grouped.TryGetValue(key, out var list))
            {
                list = [];
                grouped[key] = list;
                order.Add(key);
            }

            list.Add(row);
        }

        var result = new List<CdslCasHoldingRow>(order.Count);
        foreach (var key in order)
        {
            var items = grouped[key];
            if (items.Count == 1)
            {
                result.Add(items[0]);
                continue;
            }

            var first = items[0];
            var totalUnits = items.All(static x => x.Units is not null)
                ? RoundUnits(items.Sum(static x => x.Units!.Value))
                : items.Any(static x => x.Units is not null)
                    ? RoundUnits(items.Sum(static x => x.Units ?? 0m))
                    : (decimal?)null;
            var totalValue = RoundValue(items.Sum(static x => x.ValueInr));
            var totalCost = items.All(static x => x.CostInr is not null)
                ? decimal.Round(items.Sum(static x => x.CostInr!.Value), 2, MidpointRounding.AwayFromZero)
                : (decimal?)null;
            var weightedPrice = totalUnits is decimal u && u > 0m
                ? RoundPrice(totalValue / u)
                : first.Price;

            result.Add(new CdslCasHoldingRow(
                Kind: first.Kind,
                Isin: first.Isin,
                Symbol: first.Symbol ?? items.Select(static x => x.Symbol).FirstOrDefault(static s => !string.IsNullOrWhiteSpace(s)),
                Name: first.Name,
                Units: totalUnits,
                Price: weightedPrice,
                ValueInr: totalValue,
                CostInr: totalCost));
        }

        return result;
    }

    private static bool TryParseCasDate(string? raw, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return DateOnly.TryParseExact(
            raw.Trim(),
            DateFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    private static string? NormalizeIsin(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var normalized = raw.Trim().ToUpperInvariant();
        return normalized.Length == 12 ? normalized : null;
    }

    private static string? ReadString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = el.GetString()?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static int? ReadInt(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var el))
        {
            return null;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var n))
        {
            return n;
        }

        return null;
    }

    private static decimal? ReadDecimal(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var d))
        {
            return d;
        }

        if (el.ValueKind == JsonValueKind.String)
        {
            var text = el.GetString()?.Trim().Replace(",", string.Empty, StringComparison.Ordinal);
            if (!string.IsNullOrEmpty(text)
                && decimal.TryParse(text, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static decimal RoundUnits(decimal value) =>
        decimal.Round(value, 8, MidpointRounding.AwayFromZero);

    private static decimal RoundPrice(decimal value) =>
        decimal.Round(value, 6, MidpointRounding.AwayFromZero);

    private static decimal RoundValue(decimal value) =>
        decimal.Round(value, 6, MidpointRounding.AwayFromZero);

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static string? TruncateNullable(string? value, int maxLength) =>
        value is null ? null : Truncate(value, maxLength);
}
