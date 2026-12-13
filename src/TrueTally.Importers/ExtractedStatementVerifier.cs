using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    [property: JsonPropertyName("summaryCreditParts")] IReadOnlyList<string>? SummaryCreditParts = null);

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
    ParsedStatement? StagedStatement);

/// <summary>
/// Deterministic arithmetic and structural check for structured LLM extractions before staging (D-073).
/// </summary>
public static class ExtractedStatementVerifier
{
    public const decimal SbiCardClosingBalanceRoundingTolerance = 1.00m;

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

        if (!Money.TryParse(payload.OpeningBalance, out var openingBalance))
        {
            return Fail("opening_balance", "opening_balance at document: invalid decimal amount");
        }

        if (!Money.TryParse(payload.ClosingBalance, out var closingBalance))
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

            if (!Money.TryParse(row.Amount, out var amount) || !amount.IsPositive)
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

        if (VerifySummaryTotal("total_debits", payload.SummaryDebitParts, payload.TotalDebits, totalDebits) is { } debitFailure)
        {
            return debitFailure;
        }

        if (VerifySummaryTotal("total_credits", payload.SummaryCreditParts, payload.TotalCredits, totalCredits) is { } creditFailure)
        {
            return creditFailure;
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

        return new ExtractionVerificationResult(true, null, null, parsedStatement);
    }

    private static ExtractionVerificationResult? VerifySummaryTotal(
        string checkName,
        IReadOnlyList<string>? summaryParts,
        string? legacyTotal,
        Money computedLineSum)
    {
        if (summaryParts is { Count: > 0 })
        {
            var expected = Money.Zero;
            foreach (var rawPart in summaryParts)
            {
                if (!Money.TryParse(rawPart, out var part) || part.IsNegative)
                {
                    return Fail(checkName, $"{checkName} at document: invalid decimal amount");
                }

                expected += part;
            }

            if (computedLineSum != expected)
            {
                return Fail(
                    checkName,
                    $"{checkName} at document: expected {expected.ToApiString()}, found {computedLineSum.ToApiString()}");
            }

            return null;
        }

        if (!string.IsNullOrWhiteSpace(legacyTotal))
        {
            if (!Money.TryParse(legacyTotal, out var expected))
            {
                return Fail(checkName, $"{checkName} at document: invalid decimal amount");
            }

            if (computedLineSum != expected)
            {
                return Fail(
                    checkName,
                    $"{checkName} at document: expected {expected.ToApiString()}, found {computedLineSum.ToApiString()}");
            }
        }

        return null;
    }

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
