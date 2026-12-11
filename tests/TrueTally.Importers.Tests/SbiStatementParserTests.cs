using Shouldly;
using TrueTally.Core;
using TrueTally.Importers;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace TrueTally.Importers.Tests;

public sealed class SbiStatementParserTests
{
    [Fact]
    public void Parses_sbi_01_fixture_with_exact_sections_counts_wrapped_narration_and_balances()
    {
        var doc = WordDocumentJson.ReadFromFile(LocateFixturePath("sbi-01.words.json"));
        var parsed = SbiStatementParser.Parse(doc);

        parsed.DocType.ShouldBe(DocTypes.SbiStatement);
        parsed.ParserName.ShouldBe("sbi_statement");
        parsed.ParserVersion.ShouldBe("1.0.0");
        parsed.PageCount.ShouldBe(10);
        parsed.Sections.Count.ShouldBe(3);

        // Section 0: Page 7 SAVING ACCOUNT XXXXXXX5951 (16 lines)
        var savings = parsed.Sections[0];
        savings.AccountType.ShouldBe("SAVING ACCOUNT");
        savings.IsLiabilityAccount.ShouldBeFalse();
        savings.MaskedAccountNumber.ShouldBe("XXXXXXX5951");
        savings.MaskedLast4.ShouldBe("5951");
        savings.HasTransactionTable.ShouldBeTrue();
        savings.PeriodStart.ShouldBe(new DateOnly(2026, 10, 1));
        savings.PeriodEnd.ShouldBe(new DateOnly(2026, 10, 31));
        savings.OpeningBalance.ShouldBe(Money.FromDecimal(22592.51m));
        savings.ClosingBalance.ShouldBe(Money.FromDecimal(12378.01m));
        savings.Lines.Count.ShouldBe(16);

        // First line has wrapped narration joined cleanly and UPI fields extracted
        var first = savings.Lines[0];
        first.PostingDate.ShouldBe(new DateOnly(2026, 10, 1));
        first.Direction.ShouldBe(LineDirections.Credit);
        first.Amount.ShouldBe(Money.FromDecimal(77.02m));
        first.RunningBalance.ShouldBe(Money.FromDecimal(22669.53m));
        first.Channel.ShouldBe(Channels.Upi);
        first.UpiKind.ShouldBe(UpiKinds.Cr);
        first.Reference.ShouldBe("689857693934");
        first.CounterpartyName.ShouldBe("PAVELHA");
        first.CounterpartyBank.ShouldBe("HDFC");
        first.CounterpartyVpa.ShouldBe("fki3569@ok");
        first.Page.ShouldBe((short)7);
        first.RowOnPage.ShouldBe((short)1);

        var last = savings.Lines[^1];
        last.PostingDate.ShouldBe(new DateOnly(2026, 10, 31));
        last.Channel.ShouldBe(Channels.Ach);
        last.Reference.ShouldBe("KLXO47977324402010");
        last.CounterpartyName.ShouldBe("DOVAN ELMORXER");
        last.RunningBalance.ShouldBe(Money.FromDecimal(12378.01m));

        // Section 1: Page 9 empty SAVING ACCOUNT (0 transactions)
        var emptySavings = parsed.Sections[1];
        emptySavings.AccountType.ShouldBe("SAVING ACCOUNT");
        emptySavings.IsLiabilityAccount.ShouldBeFalse();
        emptySavings.HasTransactionTable.ShouldBeFalse();
        emptySavings.Lines.ShouldBeEmpty();

        // Section 2: Page 10 DL/TL ACCOUNT loan (2 lines, debt polarity)
        var loan = parsed.Sections[2];
        loan.AccountType.ShouldBe("DL/TL ACCOUNT");
        loan.IsLiabilityAccount.ShouldBeTrue();
        loan.MaskedAccountNumber.ShouldBe("XXXXXXX8411");
        loan.MaskedLast4.ShouldBe("8411");
        loan.HasTransactionTable.ShouldBeTrue();
        loan.OpeningBalance.ShouldBe(Money.FromDecimal(166544.10m));
        loan.ClosingBalance.ShouldBe(Money.FromDecimal(161031.20m));
        loan.SignedOpeningBalance.ShouldBe(Money.FromDecimal(-166544.10m));
        loan.SignedClosingBalance.ShouldBe(Money.FromDecimal(-161031.20m));
        loan.Lines.Count.ShouldBe(2);
        loan.Lines[0].Direction.ShouldBe(LineDirections.Credit);
        loan.Lines[0].Amount.ShouldBe(Money.FromDecimal(6741.34m));
        loan.Lines[0].RunningBalance.ShouldBe(Money.FromDecimal(159802.76m));
        loan.Lines[1].Direction.ShouldBe(LineDirections.Debit);
        loan.Lines[1].Channel.ShouldBe(Channels.Interest);
        loan.Lines[1].RunningBalance.ShouldBe(Money.FromDecimal(161031.20m));
    }

    [Fact]
    public void Parses_sbi_02_fixture_and_assigns_occurrence_indices_for_identical_same_day_ach_rows()
    {
        var doc = WordDocumentJson.ReadFromFile(LocateFixturePath("sbi-02.words.json"));
        var parsed = SbiStatementParser.Parse(doc);

        parsed.Sections.Count.ShouldBe(3);

        var savings1 = parsed.Sections[0];
        savings1.MaskedAccountNumber.ShouldBe("XXXXXXX3562");
        savings1.OpeningBalance.ShouldBe(Money.FromDecimal(51439.19m));
        savings1.ClosingBalance.ShouldBe(Money.FromDecimal(54144.13m));
        savings1.Lines.Count.ShouldBe(11);

        // Two identical ACHDr rows on 28-09-26 for 4170.00 must receive occurrences 1 and 2 (D-054).
        var duplicatePair = savings1.Lines
            .Where(l => l.PostingDate == new DateOnly(2026, 9, 28) && l.Amount == Money.FromDecimal(4170.00m))
            .ToList();
        duplicatePair.Count.ShouldBe(2);
        duplicatePair[0].Reference.ShouldBe("CLBP45423846481278");
        duplicatePair[0].Occurrence.ShouldBe((byte)1);
        duplicatePair[1].Occurrence.ShouldBe((byte)2);

        var savings2 = parsed.Sections[1];
        savings2.MaskedAccountNumber.ShouldBe("XXXXXXX2137");
        savings2.OpeningBalance.ShouldBe(Money.FromDecimal(1565.14m));
        savings2.ClosingBalance.ShouldBe(Money.FromDecimal(1684.68m));
        savings2.Lines.Count.ShouldBe(1);
        savings2.Lines[0].Channel.ShouldBe(Channels.Interest);

        var loan = parsed.Sections[2];
        loan.MaskedAccountNumber.ShouldBe("XXXXXXX8505");
        loan.IsLiabilityAccount.ShouldBeTrue();
        loan.OpeningBalance.ShouldBe(Money.FromDecimal(412340.72m));
        loan.ClosingBalance.ShouldBe(Money.FromDecimal(399131.55m));
        loan.Lines.Count.ShouldBe(2);
    }

    [Fact]
    public void Fixture_with_altered_row_balance_is_rejected_at_exact_page_and_row_without_leaking_text()
    {
        var doc = WordDocumentJson.ReadFromFile(LocateFixturePath("sbi-01.words.json"));

        // Corrupt row 5 balance on page 7 ("26079.93" -> "26099.93").
        var page7 = doc.Pages[6];
        var tamperedWords = page7.Words
            .Select(w => w.Text == "26079.93" ? w with { Text = "26099.93" } : w)
            .ToList();
        tamperedWords.ShouldContain(w => w.Text == "26099.93");

        var tamperedPages = doc.Pages.ToList();
        tamperedPages[6] = page7 with { Words = tamperedWords };
        var tamperedDoc = doc with { Pages = tamperedPages };

        var ex = Should.Throw<StatementParseException>(() => SbiStatementParser.Parse(tamperedDoc));
        ex.Code.ShouldBe("balance_check_failed");
        ex.Check.ShouldBe("running_balance");
        ex.Location.ShouldBe("page 7, row 5");
        ex.Expected.ShouldBe("26079.93");
        ex.Found.ShouldBe("26099.93");

        // D-063: no narration text or VPA ever leaks into the exception message.
        ex.Message.ShouldNotContain("PERON");
        ex.Message.ShouldNotContain("UPI");
        ex.Message.ShouldNotContain("zvbry");
    }

    [Fact]
    public void Fixture_with_altered_closing_balance_is_rejected_with_opening_closing_check()
    {
        var doc = WordDocumentJson.ReadFromFile(LocateFixturePath("sbi-01.words.json"));

        var page7 = doc.Pages[6];
        var tamperedWords = page7.Words
            .Select(w => Math.Abs(w.Y - 97.73) < 1 && w.Text == "12378.01"
                ? w with { Text = "12399.01" }
                : w)
            .ToList();
        tamperedWords.ShouldContain(w => w.Text == "12399.01");

        var tamperedPages = doc.Pages.ToList();
        tamperedPages[6] = page7 with { Words = tamperedWords };
        var tamperedDoc = doc with { Pages = tamperedPages };

        var ex = Should.Throw<StatementParseException>(() => SbiStatementParser.Parse(tamperedDoc));
        ex.Code.ShouldBe("balance_check_failed");
        ex.Check.ShouldBe("opening_closing");
        ex.Location.ShouldBe("page 7, row 17");
        ex.Expected.ShouldBe("12378.01");
        ex.Found.ShouldBe("12399.01");
    }

    [Fact]
    public void Parses_multi_page_table_with_multi_line_narration_and_rejects_empty_or_non_statement_docs()
    {
        var emptyDoc = new WordDocument(WordDocument.CurrentFormatVersion, [new WordPage(1, 595, 842, [])]);
        Should.Throw<StatementParseException>(() => SbiStatementParser.Parse(emptyDoc))
            .Code.ShouldBe("no_text_layer");

        var nonTableDoc = new WordDocument(
            WordDocument.CurrentFormatVersion,
            [new WordPage(1, 595, 842, [new WordBox("Hello", 20, 700, 30, 10, 10)])]);
        Should.Throw<StatementParseException>(() => SbiStatementParser.Parse(nonTableDoc))
            .Code.ShouldBe("no_statement_table");

        // Multi-page synthetic statement where row 1 wraps across two lines
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText("TRANSACTION DETAILS", 10, new PdfPoint(10, 760), font);
        p1.AddText("SAVING ACCOUNT", 10, new PdfPoint(15, 745), font);
        p1.AddText("XXXXXXX4321", 10, new PdfPoint(15, 730), font);
        AddRow(p1, font, 700, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        p1.AddText("Your Opening Balance on 01-11-26: 1,000.00", 8, new PdfPoint(12, 685), font);
        AddRow(p1, font, 665, "05-11-26", "UPI/DR/123456789012/ALICE/SBIN/alice@oksbi/", "-", "0", "100.00", "900.00");
        p1.AddText("CoffeeCorner", 9, new PdfPoint(62, 654), font);

        var p2 = builder.AddPage(PageSize.A4);
        AddRow(p2, font, 740, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        AddRow(p2, font, 720, "10-11-26", "INTEREST CREDIT", "-", "25.00", "0", "925.00");
        p2.AddText("Your Closing Balance on 30-11-26: 925.00", 8, new PdfPoint(12, 700), font);

        var multiPageDoc = PdfWordReader.Read(builder.Build());
        var parsed = SbiStatementParser.Parse(multiPageDoc);

        parsed.Sections.Count.ShouldBe(1);
        parsed.Sections[0].Lines.Count.ShouldBe(2);
        parsed.Sections[0].Lines[0].Description.ShouldBe("UPI/DR/123456789012/ALICE/SBIN/alice@oksbi/CoffeeCorner");
        parsed.Sections[0].Lines[0].Page.ShouldBe((short)1);
        parsed.Sections[0].Lines[1].Page.ShouldBe((short)2);
        parsed.Sections[0].Lines[1].RowOnPage.ShouldBe((short)1);
    }

    [Fact]
    public void Parses_sbi_04_fixture_with_exact_sections_counts_and_balances()
    {
        var doc = WordDocumentJson.ReadFromFile(LocateFixturePath("sbi-04.words.json"));
        var parsed = SbiStatementParser.Parse(doc);

        parsed.DocType.ShouldBe(DocTypes.SbiStatement);
        parsed.PageCount.ShouldBe(11);
        parsed.Sections.Count.ShouldBe(3);

        var savings1 = parsed.Sections[0];
        savings1.AccountType.ShouldBe("SAVING ACCOUNT");
        savings1.IsLiabilityAccount.ShouldBeFalse();
        savings1.MaskedAccountNumber.ShouldBe("XXXXXXX1676");
        savings1.OpeningBalance.ShouldBe(Money.FromDecimal(9894.69m));
        savings1.ClosingBalance.ShouldBe(Money.FromDecimal(11676.89m));
        savings1.Lines.Count.ShouldBe(7);

        var savings2 = parsed.Sections[1];
        savings2.AccountType.ShouldBe("SAVING ACCOUNT");
        savings2.IsLiabilityAccount.ShouldBeFalse();
        savings2.MaskedAccountNumber.ShouldBe("XXXXXXX9395");
        savings2.OpeningBalance.ShouldBe(Money.FromDecimal(30510.20m));
        savings2.ClosingBalance.ShouldBe(Money.FromDecimal(30564.73m));
        savings2.Lines.Count.ShouldBe(5);

        var loan = parsed.Sections[2];
        loan.AccountType.ShouldBe("DL/TL ACCOUNT");
        loan.IsLiabilityAccount.ShouldBeTrue();
        loan.MaskedAccountNumber.ShouldBe("XXXXXXX8122");
        loan.OpeningBalance.ShouldBe(Money.FromDecimal(660097.62m));
        loan.ClosingBalance.ShouldBe(Money.FromDecimal(649581.31m));
        loan.Lines.Count.ShouldBe(2);
    }

    [Fact]
    public void Parses_multi_page_table_with_rows_near_bottom_margin_above_footer()
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText("TRANSACTION DETAILS", 10, new PdfPoint(10, 760), font);
        p1.AddText("SAVING ACCOUNT", 10, new PdfPoint(15, 745), font);
        p1.AddText("XXXXXXX4321", 10, new PdfPoint(15, 730), font);
        AddRow(p1, font, 700, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        p1.AddText("Your Opening Balance on 01-12-25: 5,000.00", 8, new PdfPoint(12, 685), font);
        // Bottom rows at y=60 and y=45 (below 65pt, above y=28 footer) must not be discarded as footers.
        AddRow(p1, font, 60, "26-12-25", "ACHDr MANDATE01", "-", "0", "1,000.00", "4,000.00");
        AddRow(p1, font, 45, "26-12-25", "UPI/DR/123456789012/ALICE/SBIN/alice@oksbi/", "-", "0", "250.00", "3,750.00");
        p1.AddText("https://sbi.co.in 1 of 2", 8, new PdfPoint(20, 28), font);

        var p2 = builder.AddPage(PageSize.A4);
        p2.AddText("Transaction Fixed Deposits Details", 8, new PdfPoint(144, 737), font);
        AddRow(p2, font, 685, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        AddRow(p2, font, 670, "27-12-25", "INTEREST CREDIT", "-", "50.00", "0", "3,800.00");
        p2.AddText("Your Closing Balance on 31-12-25: 3,800.00", 8, new PdfPoint(12, 650), font);
        p2.AddText("https://sbi.co.in 2 of 2", 8, new PdfPoint(20, 28), font);

        var doc = PdfWordReader.Read(builder.Build());
        var parsed = SbiStatementParser.Parse(doc);

        parsed.Sections.Count.ShouldBe(1);
        parsed.Sections[0].Lines.Count.ShouldBe(3);
        parsed.Sections[0].Lines[0].RunningBalance.ShouldBe(Money.FromDecimal(4000.00m));
        parsed.Sections[0].Lines[1].RunningBalance.ShouldBe(Money.FromDecimal(3750.00m));
        parsed.Sections[0].Lines[2].RunningBalance.ShouldBe(Money.FromDecimal(3800.00m));
        parsed.Sections[0].ClosingBalance.ShouldBe(Money.FromDecimal(3800.00m));
        parsed.Sections[0].RoundingAdjustments.ShouldBeEmpty();
    }

    [Fact]
    public void Tolerates_small_bank_rounding_jump_up_to_five_paise_and_continues_from_printed_balance()
    {
        var bytes = BuildSingleSectionPdf(
            accountType: "SAVING ACCOUNT",
            maskedAccount: "XXXXXXX5951",
            opening: "8,779.61",
            rows:
            [
                ("01-04-26", "DIRECT DR", "-", "0", "6,000.00", "2,779.62"),
                ("15-04-26", "INTEREST CREDIT", "-", "100.00", "0", "2,879.62"),
            ],
            closingDate: "30-04-26",
            closing: "2,879.62");

        var doc = PdfWordReader.Read(bytes);
        var parsed = SbiStatementParser.Parse(doc);

        parsed.Sections.Count.ShouldBe(1);
        var section = parsed.Sections[0];
        section.Lines.Count.ShouldBe(2);
        section.RoundingAdjustments.Count.ShouldBe(1);
        var adj = section.RoundingAdjustments[0];
        adj.Check.ShouldBe("running_balance");
        adj.Location.ShouldBe("page 1, row 1");
        adj.PostingDate.ShouldBe(new DateOnly(2026, 4, 1));
        adj.LineIndex.ShouldBe(0);
        adj.ExpectedBalance.ShouldBe(Money.FromDecimal(2779.61m));
        adj.FoundBalance.ShouldBe(Money.FromDecimal(2779.62m));
        adj.AccountDelta.ShouldBe(Money.FromDecimal(0.01m));
    }

    [Fact]
    public void Records_negative_account_delta_when_liability_balance_rounds_up()
    {
        var bytes = BuildSingleSectionPdf(
            accountType: "DL/TL ACCOUNT",
            maskedAccount: "XXXXXXX8411",
            opening: "10,000.00",
            rows:
            [
                ("05-04-26", "REPAYMENT", "-", "1,000.00", "0", "9,000.01"),
            ],
            closingDate: "30-04-26",
            closing: "9,000.01");

        var doc = PdfWordReader.Read(bytes);
        var parsed = SbiStatementParser.Parse(doc);

        var section = parsed.Sections[0];
        section.IsLiabilityAccount.ShouldBeTrue();
        section.RoundingAdjustments.Count.ShouldBe(1);
        section.RoundingAdjustments[0].AccountDelta.ShouldBe(Money.FromDecimal(-0.01m));
    }

    [Fact]
    public void Tolerates_opening_closing_rounding_up_to_five_paise()
    {
        var bytes = BuildSingleSectionPdf(
            accountType: "SAVING ACCOUNT",
            maskedAccount: "XXXXXXX5951",
            opening: "5,000.00",
            rows:
            [
                ("10-04-26", "DIRECT DR", "-", "0", "1,000.00", "4,000.00"),
            ],
            closingDate: "30-04-26",
            closing: "3,999.95");

        var doc = PdfWordReader.Read(bytes);
        var parsed = SbiStatementParser.Parse(doc);

        var section = parsed.Sections[0];
        section.RoundingAdjustments.Count.ShouldBe(1);
        var adj = section.RoundingAdjustments[0];
        adj.Check.ShouldBe("opening_closing");
        adj.LineIndex.ShouldBeNull();
        adj.AccountDelta.ShouldBe(Money.FromDecimal(-0.05m));
    }

    [Fact]
    public void Rejects_balance_difference_exceeding_five_paise()
    {
        var bytes = BuildSingleSectionPdf(
            accountType: "SAVING ACCOUNT",
            maskedAccount: "XXXXXXX5951",
            opening: "8,779.61",
            rows:
            [
                ("01-04-26", "DIRECT DR", "-", "0", "6,000.00", "2,779.67"),
            ],
            closingDate: "30-04-26",
            closing: "2,779.67");

        var doc = PdfWordReader.Read(bytes);
        var ex = Should.Throw<StatementParseException>(() => SbiStatementParser.Parse(doc));
        ex.Code.ShouldBe("balance_check_failed");
        ex.Check.ShouldBe("running_balance");
        ex.Expected.ShouldBe("2779.61");
        ex.Found.ShouldBe("2779.67");
    }

    [Fact]
    public void Rejects_tiny_rounding_jump_if_subsequent_row_fails_arithmetic()
    {
        var bytes = BuildSingleSectionPdf(
            accountType: "SAVING ACCOUNT",
            maskedAccount: "XXXXXXX5951",
            opening: "8,779.61",
            rows:
            [
                ("01-04-26", "DIRECT DR", "-", "0", "6,000.00", "2,779.62"),
                ("02-04-26", "DIRECT DR", "-", "0", "100.00", "2,669.62"),
            ],
            closingDate: "30-04-26",
            closing: "2,669.62");

        var doc = PdfWordReader.Read(bytes);
        var ex = Should.Throw<StatementParseException>(() => SbiStatementParser.Parse(doc));
        ex.Code.ShouldBe("balance_check_failed");
        ex.Check.ShouldBe("running_balance");
        ex.Location.ShouldBe("page 1, row 2");
    }

    private static byte[] BuildSingleSectionPdf(
        string accountType,
        string maskedAccount,
        string opening,
        IReadOnlyList<(string Date, string Narration, string RefNo, string Credit, string Debit, string Balance)> rows,
        string closingDate,
        string closing)
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);

        p1.AddText("TRANSACTION DETAILS", 10, new PdfPoint(10, 760), font);
        p1.AddText(accountType, 10, new PdfPoint(15, 745), font);
        p1.AddText(maskedAccount, 10, new PdfPoint(15, 730), font);
        AddRow(p1, font, 700, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        var openDate = rows.Count > 0 ? rows[0].Date : closingDate;
        p1.AddText($"Your Opening Balance on {openDate}: {opening}", 8, new PdfPoint(12, 685), font);

        var y = 665.0;
        foreach (var row in rows)
        {
            AddRow(p1, font, y, row.Date, row.Narration, row.RefNo, row.Credit, row.Debit, row.Balance);
            y -= 20.0;
        }

        p1.AddText($"Your Closing Balance on {closingDate}: {closing}", 8, new PdfPoint(12, y - 5), font);
        return builder.Build();
    }

    private static void AddRow(
        PdfPageBuilder page,
        PdfDocumentBuilder.AddedFont font,
        double y,
        string date,
        string narration,
        string refNo,
        string credit,
        string debit,
        string balance)
    {
        page.AddText(date, 9, new PdfPoint(19, y), font);
        page.AddText(narration, 9, new PdfPoint(62, y), font);
        page.AddText(refNo, 9, new PdfPoint(295, y), font);
        page.AddText(credit, 9, new PdfPoint(405, y), font);
        page.AddText(debit, 9, new PdfPoint(465, y), font);
        page.AddText(balance, 9, new PdfPoint(520, y), font);
    }

    private static string LocateFixturePath(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "TrueTally.Importers.Tests", "Fixtures", "sbi", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate fixture '{fileName}'.");
    }
}
