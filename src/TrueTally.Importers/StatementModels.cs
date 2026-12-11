using TrueTally.Core;

namespace TrueTally.Importers;

public sealed record ParsedNarration(
    string Channel,
    string? UpiKind,
    string? Reference,
    string? CounterpartyName,
    string? CounterpartyVpa,
    string? CounterpartyBank);

public sealed record ParsedStatementLine(
    int SectionIndex,
    int LineIndex,
    DateOnly PostingDate,
    DateOnly? ValueDate,
    Money Amount,
    string Direction,
    Money RunningBalance,
    string? Reference,
    byte Occurrence,
    string Description,
    string Channel,
    string? UpiKind,
    string? CounterpartyName,
    string? CounterpartyVpa,
    string? CounterpartyBank,
    short Page,
    short RowOnPage);

public sealed record StatementRoundingAdjustment(
    string Check,
    string Location,
    DateOnly PostingDate,
    int? LineIndex,
    Money ExpectedBalance,
    Money FoundBalance,
    Money AccountDelta);

public sealed record ParsedStatementSection(
    int SectionIndex,
    string AccountType,
    bool IsLiabilityAccount,
    string? MaskedAccountNumber,
    string? MaskedLast4,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    Money OpeningBalance,
    Money ClosingBalance,
    bool HasTransactionTable,
    IReadOnlyList<ParsedStatementLine> Lines,
    IReadOnlyList<StatementRoundingAdjustment> RoundingAdjustments)
{
    public Money SignedOpeningBalance => IsLiabilityAccount ? -OpeningBalance : OpeningBalance;

    public Money SignedClosingBalance => IsLiabilityAccount ? -ClosingBalance : ClosingBalance;
}

public sealed record ParsedStatement(
    string DocType,
    string ParserName,
    string ParserVersion,
    int PageCount,
    IReadOnlyList<ParsedStatementSection> Sections)
{
    public IReadOnlyList<ParsedStatementSection> NonEmptySections =>
        Sections.Where(static s => s.HasTransactionTable).ToArray();
}

/// <summary>
/// Exception thrown by statement parsers. Contains safe codes, check names, locations, and numeric expectations only (D-063).
/// </summary>
public sealed class StatementParseException : Exception
{
    public string Code { get; }
    public string? Check { get; }
    public string? Location { get; }
    public string? Expected { get; }
    public string? Found { get; }

    public StatementParseException(
        string code,
        string? check = null,
        string? location = null,
        string? expected = null,
        string? found = null)
        : base(BuildMessage(code, check, location, expected, found))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
        Check = check;
        Location = location;
        Expected = expected;
        Found = found;
    }

    public string FormatRejectDetail()
    {
        var checkPart = Check ?? Code;
        if (Expected is not null && Found is not null && Location is not null)
        {
            return $"{checkPart} at {Location}: expected {Expected}, found {Found}";
        }

        if (Location is not null)
        {
            return $"{checkPart} at {Location}";
        }

        return checkPart;
    }

    private static string BuildMessage(
        string code,
        string? check,
        string? location,
        string? expected,
        string? found)
    {
        var parts = new List<string>(4) { code };
        if (!string.IsNullOrWhiteSpace(check))
        {
            parts.Add($"check={check}");
        }
        if (!string.IsNullOrWhiteSpace(location))
        {
            parts.Add($"location={location}");
        }
        if (!string.IsNullOrWhiteSpace(expected) && !string.IsNullOrWhiteSpace(found))
        {
            parts.Add($"expected={expected} found={found}");
        }
        return string.Join(" ", parts);
    }
}
