using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using TrueTally.Core;

namespace TrueTally.Importers;

public sealed record ExtractedStatementPayload(
    [property: JsonPropertyName("accountType")] string? AccountType,
    [property: JsonPropertyName("maskedAccountNumber")] string? MaskedAccountNumber,
    [property: JsonPropertyName("periodStart")] string? PeriodStart,
    [property: JsonPropertyName("periodEnd")] string? PeriodEnd,
    [property: JsonPropertyName("openingBalance")] string OpeningBalance,
    [property: JsonPropertyName("closingBalance")] string ClosingBalance,
    [property: JsonPropertyName("totalDebits")] string? TotalDebits,
    [property: JsonPropertyName("totalCredits")] string? TotalCredits,
    [property: JsonPropertyName("lines")] IReadOnlyList<ExtractedTransactionRow> Lines,
    [property: JsonPropertyName("summaryDebitParts")] IReadOnlyList<string>? SummaryDebitParts = null,
    [property: JsonPropertyName("summaryCreditParts")] IReadOnlyList<string>? SummaryCreditParts = null,
    [property: JsonPropertyName("taxHints")] IReadOnlyList<string>? TaxHints = null);

public sealed record ExtractedTransactionRow(
    [property: JsonPropertyName("postingDate")] string PostingDate,
    [property: JsonPropertyName("amount")] string Amount,
    [property: JsonPropertyName("direction")] string Direction,
    [property: JsonPropertyName("reference")] string? Reference,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("page")] int Page = 1,
    [property: JsonPropertyName("rowOnPage")] int RowOnPage = 1);

public sealed record ExtractionVerificationResult(
    bool Passed,
    string? FailedCheck,
    string? FailedDetail,
    ParsedStatement? StagedStatement,
    string? WarningNote = null);

/// <summary>
/// Deterministic arithmetic and structural check for structured LLM extractions before staging (D-073).
/// </summary>
public static partial class ExtractedStatementVerifier
{
    public const decimal SbiCardClosingBalanceRoundingTolerance = 1.00m;
    public const decimal SbiCardNettedTaxSideTolerance = 0.02m;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static ExtractionVerificationResult Verify(
        string docType,
        string extractedJson,
        string? parserName = null,
        string? parserVersion = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(docType);

        if (docType is not (DocTypes.AxisCard
            or DocTypes.SbiCard
            or DocTypes.IciciCard
            or DocTypes.SbiStatement
            or DocTypes.AxisStatement))
        {
            return Fail("unsupported_doc_type", $"unsupported_doc_type for {docType}");
        }

        ExtractedStatementPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ExtractedStatementPayload>(extractedJson, JsonOptions);
        }
        catch (JsonException)
        {
            return Fail("json_schema", "json_schema at document: invalid structured payload");
        }

        if (payload is null || payload.Lines is null)
        {
            return Fail("json_schema", "json_schema at document: missing statement fields");
        }

        if (!TryParseStatementMoney(payload.OpeningBalance, out var openingBalance))
        {
            return Fail("opening_balance", "opening_balance at document: invalid decimal amount");
        }

        if (!TryParseStatementMoney(payload.ClosingBalance, out var closingBalance))
        {
            return Fail("closing_balance", "closing_balance at document: invalid decimal amount");
        }

        DateOnly? periodStart = null;
        if (!string.IsNullOrWhiteSpace(payload.PeriodStart))
        {
            if (!DateOnly.TryParseExact(payload.PeriodStart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ps))
            {
                return Fail("period_dates", "period_dates at document: invalid periodStart");
            }

            periodStart = ps;
        }

        DateOnly? periodEnd = null;
        if (!string.IsNullOrWhiteSpace(payload.PeriodEnd))
        {
            if (!DateOnly.TryParseExact(payload.PeriodEnd, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var pe))
            {
                return Fail("period_dates", "period_dates at document: invalid periodEnd");
            }

            periodEnd = pe;
        }

        var isLiability = docType is DocTypes.AxisCard or DocTypes.SbiCard or DocTypes.IciciCard;
        var running = openingBalance;
        var totalDebits = Money.Zero;
        var totalCredits = Money.Zero;
        var parsedLines = new List<ParsedStatementLine>(payload.Lines.Count);
        var occurrenceCounts = new Dictionary<(DateOnly Date, decimal Amount, string Direction, string Reference), byte>();

        for (var i = 0; i < payload.Lines.Count; i++)
        {
            var row = payload.Lines[i];
            var page = Math.Max(1, row.Page);
            var rowOnPage = row.RowOnPage >= 1 ? row.RowOnPage : i + 1;
            var loc = $"page {page}, row {rowOnPage}";

            if (!DateOnly.TryParseExact(row.PostingDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var postingDate))
            {
                return Fail("line_date", $"line_date at {loc}");
            }

            if (!TryParseStatementMoney(row.Amount, out var amount) || !amount.IsPositive)
            {
                return Fail("line_amount", $"line_amount at {loc}");
            }

            var direction = row.Direction?.Trim().ToUpperInvariant();
            if (direction is not (LineDirections.Debit or LineDirections.Credit))
            {
                return Fail("line_direction", $"line_direction at {loc}");
            }

            var desc = string.IsNullOrWhiteSpace(row.Description)
                ? string.Empty
                : row.Description.Trim();
            if (desc.Length == 0 || desc.Length > 400)
            {
                return Fail("line_description", $"line_description at {loc}");
            }

            if (direction == LineDirections.Debit)
            {
                totalDebits += amount;
                running = isLiability ? running + amount : running - amount;
            }
            else
            {
                totalCredits += amount;
                running = isLiability ? running - amount : running + amount;
            }

            var split = docType is DocTypes.AxisStatement or DocTypes.AxisCard
                ? AxisNarrationSplitter.Split(desc, row.Reference)
                : SbiNarrationSplitter.Split(desc, row.Reference);

            var normalizedRef = (split.Reference ?? string.Empty).Trim().ToUpperInvariant();
            var occKey = (postingDate, amount.Amount, direction, normalizedRef);
            var nextOcc = occurrenceCounts.TryGetValue(occKey, out var prevOcc)
                ? (byte)Math.Min(byte.MaxValue, prevOcc + 1)
                : (byte)1;
            occurrenceCounts[occKey] = nextOcc;

            parsedLines.Add(new ParsedStatementLine(
                SectionIndex: 0,
                LineIndex: i,
                PostingDate: postingDate,
                ValueDate: null,
                Amount: amount,
                Direction: direction,
                RunningBalance: running,
                Reference: split.Reference,
                Occurrence: nextOcc,
                Description: desc,
                Channel: split.Channel,
                UpiKind: split.UpiKind,
                CounterpartyName: split.CounterpartyName,
                CounterpartyVpa: split.CounterpartyVpa,
                CounterpartyBank: split.CounterpartyBank,
                Page: (short)Math.Min(short.MaxValue, page),
                RowOnPage: (short)Math.Min(short.MaxValue, rowOnPage)));
        }

        var (summaryFailure, warningNote) = VerifySummaryTotals(
            docType,
            payload,
            totalDebits,
            totalCredits,
            parsedLines);
        if (summaryFailure is not null)
        {
            return summaryFailure;
        }

        var effectiveClosingBalance = closingBalance;
        if (running != closingBalance)
        {
            var diff = Math.Abs(closingBalance.Amount - running.Amount);
            if (docType == DocTypes.SbiCard && diff <= SbiCardClosingBalanceRoundingTolerance)
            {
                // SBI Card displays Total Outstanding rounded to whole rupees while carrying exact paise into the next cycle's Previous Balance.
                effectiveClosingBalance = running;
            }
            else
            {
                return Fail(
                    "closing_balance",
                    $"closing_balance at document: expected {running.ToApiString()}, found {closingBalance.ToApiString()}");
            }
        }

        var effectiveStart = periodStart
            ?? (parsedLines.Count > 0 ? parsedLines[0].PostingDate : DateOnly.FromDateTime(DateTime.UtcNow));
        var effectiveEnd = periodEnd
            ?? (parsedLines.Count > 0 ? parsedLines[^1].PostingDate : effectiveStart);
        if (effectiveEnd < effectiveStart)
        {
            return Fail("period_dates", "period_dates at document: periodEnd before periodStart");
        }

        var maskedNumber = string.IsNullOrWhiteSpace(payload.MaskedAccountNumber)
            ? null
            : payload.MaskedAccountNumber.Trim();
        var maskedLast4 = ExtractLast4(maskedNumber);
        var accountType = string.IsNullOrWhiteSpace(payload.AccountType)
            ? (isLiability ? "CREDIT CARD" : "SAVING ACCOUNT")
            : payload.AccountType.Trim();

        var section = new ParsedStatementSection(
            SectionIndex: 0,
            AccountType: accountType,
            IsLiabilityAccount: isLiability,
            MaskedAccountNumber: maskedNumber,
            MaskedLast4: maskedLast4,
            PeriodStart: effectiveStart,
            PeriodEnd: effectiveEnd,
            OpeningBalance: openingBalance,
            ClosingBalance: effectiveClosingBalance,
            HasTransactionTable: parsedLines.Count > 0,
            Lines: parsedLines,
            RoundingAdjustments: []);

        var maxPage = parsedLines.Count > 0 ? parsedLines.Max(static l => (int)l.Page) : 1;
        var parsedStatement = new ParsedStatement(
            DocType: docType,
            ParserName: parserName ?? docType,
            ParserVersion: parserVersion ?? "llm-v1",
            PageCount: maxPage,
            Sections: [section]);

        return new ExtractionVerificationResult(true, null, null, parsedStatement, warningNote);
    }

    private static (ExtractionVerificationResult? Failure, string? WarningNote) VerifySummaryTotals(
        string docType,
        ExtractedStatementPayload payload,
        Money computedDebits,
        Money computedCredits,
        IReadOnlyList<ParsedStatementLine> parsedLines)
    {
        if (!TryResolveExpectedSummaryTotal(
                "total_debits",
                payload.SummaryDebitParts,
                payload.TotalDebits,
                out var expectedDebits,
                out var debitParseFailure))
        {
            return (debitParseFailure, null);
        }

        if (!TryResolveExpectedSummaryTotal(
                "total_credits",
                payload.SummaryCreditParts,
                payload.TotalCredits,
                out var expectedCredits,
                out var creditParseFailure))
        {
            return (creditParseFailure, null);
        }

        if (!TryParseTaxHints(payload.TaxHints, out var skippedTaxHints, out var taxHintFailure))
        {
            return (taxHintFailure, null);
        }

        var debitsMatch = expectedDebits is not Money expDeb || computedDebits == expDeb;
        var creditsMatch = expectedCredits is not Money expCred || computedCredits == expCred;
        if (debitsMatch && creditsMatch)
        {
            return (null, null);
        }

        if (docType == DocTypes.SbiCard
            && expectedDebits is Money targetDebits
            && expectedCredits is Money targetCredits)
        {
            var debitGap = targetDebits - computedDebits;
            var creditGap = targetCredits - computedCredits;

            if (debitGap.IsPositive
                && creditGap.IsPositive
                && Math.Abs(debitGap.Amount - creditGap.Amount) <= SbiCardNettedTaxSideTolerance
                && HasNettedTaxEvidence(debitGap, creditGap, skippedTaxHints, parsedLines))
            {
                var offset = creditGap <= debitGap ? creditGap : debitGap;
                return (null, $"netted_tax_offset at document: {offset.ToApiString()} offset on both sides");
            }
        }

        if (!debitsMatch && expectedDebits is Money failedDebits)
        {
            return (
                Fail(
                    "total_debits",
                    $"total_debits at document: expected {failedDebits.ToApiString()}, found {computedDebits.ToApiString()}"),
                null);
        }

        if (!creditsMatch && expectedCredits is Money failedCredits)
        {
            return (
                Fail(
                    "total_credits",
                    $"total_credits at document: expected {failedCredits.ToApiString()}, found {computedCredits.ToApiString()}"),
                null);
        }

        return (null, null);
    }

    private static bool TryResolveExpectedSummaryTotal(
        string checkName,
        IReadOnlyList<string>? summaryParts,
        string? legacyTotal,
        out Money? expectedTotal,
        out ExtractionVerificationResult? failure)
    {
        if (summaryParts is { Count: > 0 })
        {
            var expected = Money.Zero;
            foreach (var rawPart in summaryParts)
            {
                if (!TryParseStatementMoney(rawPart, out var part) || part.IsNegative)
                {
                    expectedTotal = null;
                    failure = Fail(checkName, $"{checkName} at document: invalid decimal amount");
                    return false;
                }

                expected += part;
            }

            expectedTotal = expected;
            failure = null;
            return true;
        }

        if (!string.IsNullOrWhiteSpace(legacyTotal))
        {
            if (!TryParseStatementMoney(legacyTotal, out var expected))
            {
                expectedTotal = null;
                failure = Fail(checkName, $"{checkName} at document: invalid decimal amount");
                return false;
            }

            expectedTotal = expected;
            failure = null;
            return true;
        }

        expectedTotal = null;
        failure = null;
        return true;
    }

    private static bool TryParseTaxHints(
        IReadOnlyList<string>? rawHints,
        out List<Money> hints,
        out ExtractionVerificationResult? failure)
    {
        hints = [];
        if (rawHints is not { Count: > 0 })
        {
            failure = null;
            return true;
        }

        foreach (var raw in rawHints)
        {
            if (!TryParseStatementMoney(raw, out var amount) || amount.IsNegative)
            {
                failure = Fail("tax_hints", "tax_hints at document: invalid decimal amount");
                return false;
            }

            if (amount.IsPositive)
            {
                hints.Add(amount);
            }
        }

        failure = null;
        return true;
    }

    private static bool HasNettedTaxEvidence(
        Money debitGap,
        Money creditGap,
        IReadOnlyList<Money> skippedTaxHints,
        IReadOnlyList<ParsedStatementLine> parsedLines)
    {
        var lineExclTaxes = new List<Money>();
        var lineTaxPostings = new List<Money>();

        foreach (var line in parsedLines)
        {
            foreach (Match match in ExclTaxAmountRegex().Matches(line.Description))
            {
                var cleaned = match.Groups["amt"].Value.Replace(",", string.Empty, StringComparison.Ordinal);
                if (Money.TryParse(cleaned, out var exclTax) && exclTax.IsPositive)
                {
                    lineExclTaxes.Add(exclTax);
                }
            }

            if (GstLineRegex().IsMatch(line.Description) && line.Amount.IsPositive)
            {
                lineTaxPostings.Add(line.Amount);
            }
        }

        var taxComponents = new List<Money>(skippedTaxHints.Count + lineExclTaxes.Count);
        taxComponents.AddRange(skippedTaxHints);
        taxComponents.AddRange(lineExclTaxes);

        if (taxComponents.Count > 0)
        {
            if (taxComponents.Count <= 16 && lineTaxPostings.Count <= 8)
            {
                var componentSums = ComputeSubsetSums(taxComponents, includeEmpty: false);
                var printedTaxSums = ComputeSubsetSums(lineTaxPostings, includeEmpty: true);

                foreach (var taxSum in componentSums)
                {
                    if (MatchesBothGaps(taxSum, debitGap, creditGap))
                    {
                        return true;
                    }

                    foreach (var printedSum in printedTaxSums)
                    {
                        var diff = Math.Abs(taxSum.Amount - printedSum.Amount);
                        if (diff > 0m && MatchesBothGaps(Money.FromDecimal(diff), debitGap, creditGap))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        // Fallback when no unscrambled EXCL TAX text exists (e.g. scrubbed fixtures or unannotated reversals):
        // allow equal-and-opposite summary gaps only when a printed IGST/CGST/SGST/GST row is present.
        return lineTaxPostings.Count > 0;
    }

    private static bool MatchesBothGaps(Money candidate, Money debitGap, Money creditGap) =>
        Math.Abs(candidate.Amount - debitGap.Amount) <= SbiCardNettedTaxSideTolerance
        && Math.Abs(candidate.Amount - creditGap.Amount) <= SbiCardNettedTaxSideTolerance;

    private static IReadOnlyList<Money> ComputeSubsetSums(IReadOnlyList<Money> items, bool includeEmpty)
    {
        var sums = new HashSet<decimal> { 0m };
        foreach (var item in items)
        {
            if (!item.IsPositive)
            {
                continue;
            }

            var next = sums.Select(s => s + item.Amount).ToList();
            foreach (var value in next)
            {
                sums.Add(value);
            }
        }

        if (!includeEmpty)
        {
            sums.Remove(0m);
        }

        return sums.Select(Money.FromDecimal).ToList();
    }

    /// <summary>
    /// Accepts plain two-decimal strings as well as Western/Indian thousands-grouped decimals
    /// (e.g. "2,842.00" or "1,11,175.04") emitted by LLM extraction or manual review edits.
    /// </summary>
    private static bool TryParseStatementMoney(string? raw, out Money amount)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            amount = default;
            return false;
        }

        var trimmed = raw.Trim();
        if (!StatementMoneyRegex().IsMatch(trimmed))
        {
            amount = default;
            return false;
        }

        var normalized = trimmed.Contains(',', StringComparison.Ordinal)
            ? trimmed.Replace(",", string.Empty, StringComparison.Ordinal)
            : trimmed;
        return Money.TryParse(normalized, out amount);
    }

    [GeneratedRegex(@"^-?(?:\d{1,16}|\d{1,3}(?:,\d{2,3})*,\d{3})\.\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex StatementMoneyRegex();

    [GeneratedRegex(@"EXCL\s+TAX\s+(?<amt>[0-9][0-9,]*\.[0-9]{2})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExclTaxAmountRegex();

    [GeneratedRegex(@"\b(?:IGST|CGST|SGST|GST)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GstLineRegex();

    private static ExtractionVerificationResult Fail(string check, string detail) =>
        new(false, check, detail, null);

    public static string? ExtractTrailingDigits(string? maskedAccountNumber)
    {
        if (string.IsNullOrWhiteSpace(maskedAccountNumber))
        {
            return null;
        }

        var trimmed = maskedAccountNumber.Trim();
        var end = trimmed.Length - 1;
        while (end >= 0 && !char.IsAsciiDigit(trimmed[end]) && !char.IsAsciiLetter(trimmed[end]))
        {
            end--;
        }

        if (end < 0 || !char.IsAsciiDigit(trimmed[end]))
        {
            return null;
        }

        var start = end;
        while (start > 0 && char.IsAsciiDigit(trimmed[start - 1]) && (end - start + 1) < 4)
        {
            start--;
        }

        var trailing = trimmed[start..(end + 1)];
        return trailing.Length >= 2 ? trailing : null;
    }

    private static string? ExtractLast4(string? maskedAccountNumber)
    {
        var trailing = ExtractTrailingDigits(maskedAccountNumber);
        return trailing is { Length: 4 } ? trailing : null;
    }
}
