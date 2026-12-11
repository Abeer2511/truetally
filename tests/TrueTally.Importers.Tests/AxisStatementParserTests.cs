using Shouldly;
using TrueTally.Core;
using TrueTally.Importers;

namespace TrueTally.Importers.Tests;

public sealed class AxisStatementParserTests
{
    [Theory]
    [InlineData("axis-01.words.json", 2, "4762", "2026-11-01", "2026-11-30", 114312.99, 244632.47, 27)]
    [InlineData("axis-02.words.json", 3, "0128", "2026-10-01", "2026-10-31", 161737.90, 172830.35, 39)]
    [InlineData("axis-03.words.json", 3, "7321", "2026-09-01", "2026-09-30", 59249.62, 90420.40, 48)]
    [InlineData("axis-04.words.json", 8, "2320", "2026-04-01", "2026-08-31", 129032.45, 68429.14, 205)]
    public void Parses_all_scrubbed_axis_fixtures_with_exact_counts_and_balances(
        string fileName,
        int expectedPages,
        string expectedLast4,
        string expectedStart,
        string expectedEnd,
        double expectedOpening,
        double expectedClosing,
        int expectedLines)
    {
        var doc = WordDocumentJson.ReadFromFile(LocateFixturePath(fileName));

        DocumentTypeDetector.DetectPdfDocType(doc).ShouldBe(DocTypes.AxisStatement);

        var parsed = AxisStatementParser.Parse(doc);

        parsed.DocType.ShouldBe(DocTypes.AxisStatement);
        parsed.ParserName.ShouldBe("axis_statement");
        parsed.ParserVersion.ShouldBe("1.0.0");
        parsed.PageCount.ShouldBe(expectedPages);
        parsed.Sections.Count.ShouldBe(1);

        var section = parsed.Sections[0];
        section.HasTransactionTable.ShouldBeTrue();
        section.IsLiabilityAccount.ShouldBeFalse();
        section.MaskedLast4.ShouldBe(expectedLast4);
        section.MaskedAccountNumber.ShouldNotBeNull();
        section.MaskedAccountNumber.ShouldEndWith(expectedLast4);
        section.MaskedAccountNumber.ShouldStartWith("X");
        section.PeriodStart.ShouldBe(DateOnly.Parse(expectedStart));
        section.PeriodEnd.ShouldBe(DateOnly.Parse(expectedEnd));
        section.OpeningBalance.ShouldBe(Money.FromDecimal((decimal)expectedOpening));
        section.ClosingBalance.ShouldBe(Money.FromDecimal((decimal)expectedClosing));
        section.Lines.Count.ShouldBe(expectedLines);

        // The OPENING BALANCE row must never become a transaction line; all descriptions must be populated.
        section.Lines.ShouldAllBe(l => !l.Description.Contains("OPENING BALANCE", StringComparison.OrdinalIgnoreCase));
        section.Lines.ShouldAllBe(l => !string.IsNullOrWhiteSpace(l.Description));
    }

    [Fact]
    public void Axis_01_joins_wrapped_particulars_and_extracts_upi_neft_rd_lines()
    {
        var doc = WordDocumentJson.ReadFromFile(LocateFixturePath("axis-01.words.json"));
        var parsed = AxisStatementParser.Parse(doc);
        var lines = parsed.Sections[0].Lines;

        var first = lines[0];
        first.PostingDate.ShouldBe(new DateOnly(2026, 11, 1));
        first.Direction.ShouldBe(LineDirections.Debit);
        first.Amount.ShouldBe(Money.FromDecimal(84.84m));
        first.RunningBalance.ShouldBe(Money.FromDecimal(114228.15m));
        first.Channel.ShouldBe(Channels.Upi);
        first.UpiKind.ShouldBe(UpiKinds.P2M);
        first.Reference.ShouldNotBeNull();
        first.Reference.Length.ShouldBe(12);
        first.CounterpartyBank.ShouldBe("VALENB BANK");

        lines.ShouldContain(l => l.Channel == Channels.Rd && l.Reference != null && l.CounterpartyName != null);
        lines.ShouldContain(l => l.Channel == Channels.Neft && l.Reference != null && l.CounterpartyBank != null);
    }

    [Fact]
    public void Assigns_incrementing_occurrence_for_identical_same_day_rows()
    {
        var doc = BuildSyntheticAxisWordDoc(
            opening: "10000.00",
            rows:
            [
                ("05-11-2026", "UPI/P2M/111222333444/SHOP/note/AXIS BANK", "100.00", "", "9900.00"),
                ("05-11-2026", "UPI/P2M/111222333444/SHOP/note/AXIS BANK", "100.00", "", "9800.00"),
            ],
            totalDebit: "200.00",
            totalCredit: "0.00",
            closing: "9800.00");

        var parsed = AxisStatementParser.Parse(doc);
        var lines = parsed.Sections[0].Lines;

        lines.Count.ShouldBe(2);
        lines[0].Occurrence.ShouldBe((byte)1);
        lines[1].Occurrence.ShouldBe((byte)2);
    }

    [Fact]
    public void Tampered_running_balance_rejects_at_exact_page_and_row_without_input_text()
    {
        var doc = WordDocumentJson.ReadFromFile(LocateFixturePath("axis-01.words.json"));
        var page1Words = doc.Pages[0].Words.ToList();

        // Alter row 2 running balance (02-11-2026 row) on page 1.
        var row2Index = page1Words.FindIndex(w => w.Text == "02-11-2026");
        row2Index.ShouldBeGreaterThanOrEqualTo(0);
        var row2Y = page1Words[row2Index].Y;
        var row2BalIdx = page1Words.FindIndex(w => Math.Abs(w.Y - row2Y) <= 2.5 && w.X > 460 && w.X < 535);
        row2BalIdx.ShouldBeGreaterThanOrEqualTo(0);

        var originalBalText = page1Words[row2BalIdx].Text;
        page1Words[row2BalIdx] = page1Words[row2BalIdx] with { Text = "99999.99" };

        var tampered = doc with
        {
            Pages =
            [
                doc.Pages[0] with { Words = page1Words },
                .. doc.Pages.Skip(1),
            ],
        };

        var ex = Should.Throw<StatementParseException>(() => AxisStatementParser.Parse(tampered));
        ex.Code.ShouldBe("balance_check_failed");
        ex.Check.ShouldBe("running_balance");
        ex.Location.ShouldBe("page 1, row 2");
        ex.Expected.ShouldBe(originalBalText.Replace(",", string.Empty, StringComparison.Ordinal));
        ex.Found.ShouldBe("99999.99");
        ex.Message.ShouldNotContain("VALENB");
    }

    [Fact]
    public void Tampered_closing_balance_or_transaction_totals_are_rejected()
    {
        var badClosing = BuildSyntheticAxisWordDoc(
            opening: "10000.00",
            rows: [("05-11-2026", "UPI/P2M/111222333444/SHOP/note/AXIS BANK", "100.00", "", "9900.00")],
            totalDebit: "100.00",
            totalCredit: "0.00",
            closing: "9905.00");

        var closingEx = Should.Throw<StatementParseException>(() => AxisStatementParser.Parse(badClosing));
        closingEx.Code.ShouldBe("balance_check_failed");
        closingEx.Check.ShouldBe("opening_closing");
        closingEx.Expected.ShouldBe("9900.00");
        closingEx.Found.ShouldBe("9905.00");

        var badTotals = BuildSyntheticAxisWordDoc(
            opening: "10000.00",
            rows: [("05-11-2026", "UPI/P2M/111222333444/SHOP/note/AXIS BANK", "100.00", "", "9900.00")],
            totalDebit: "200.00",
            totalCredit: "0.00",
            closing: "9900.00");

        var totalsEx = Should.Throw<StatementParseException>(() => AxisStatementParser.Parse(badTotals));
        totalsEx.Code.ShouldBe("balance_check_failed");
        totalsEx.Check.ShouldBe("transaction_totals");
        totalsEx.Expected.ShouldBe("100.00");
        totalsEx.Found.ShouldBe("200.00");
    }

    [Fact]
    public void Tolerates_small_bank_rounding_jump_on_axis_and_records_adjustment()
    {
        var doc = BuildSyntheticAxisWordDoc(
            opening: "5000.00",
            rows:
            [
                ("01-11-2026", "UPI/P2A/111111111111/VENDOR/Food", "1000.00", "", "4000.01"),
                ("15-11-2026", "NEFT/222222/SALARY", "", "200.00", "4200.01"),
            ],
            totalDebit: "1000.00",
            totalCredit: "200.00",
            closing: "4200.01");

        var parsed = AxisStatementParser.Parse(doc);

        var section = parsed.Sections[0];
        section.Lines.Count.ShouldBe(2);
        section.RoundingAdjustments.Count.ShouldBe(1);
        var adj = section.RoundingAdjustments[0];
        adj.Check.ShouldBe("running_balance");
        adj.Location.ShouldBe("page 1, row 1");
        adj.PostingDate.ShouldBe(new DateOnly(2026, 11, 1));
        adj.ExpectedBalance.ShouldBe(Money.FromDecimal(4000.00m));
        adj.FoundBalance.ShouldBe(Money.FromDecimal(4000.01m));
        adj.AccountDelta.ShouldBe(Money.FromDecimal(0.01m));
    }

    [Fact]
    public void Rejects_axis_balance_difference_exceeding_five_paise()
    {
        var doc = BuildSyntheticAxisWordDoc(
            opening: "5000.00",
            rows:
            [
                ("01-11-2026", "UPI/P2A/111111111111/VENDOR/Food", "1000.00", "", "4000.06"),
            ],
            totalDebit: "1000.00",
            totalCredit: "0.00",
            closing: "4000.06");

        var ex = Should.Throw<StatementParseException>(() => AxisStatementParser.Parse(doc));
        ex.Code.ShouldBe("balance_check_failed");
        ex.Check.ShouldBe("running_balance");
    }

    private static WordDocument BuildSyntheticAxisWordDoc(
        string opening,
        IReadOnlyList<(string Date, string Particulars, string Debit, string Credit, string Balance)> rows,
        string totalDebit,
        string totalCredit,
        string closing)
    {
        var words = new List<WordBox>
        {
            new("Statement", 84.9, 617, 44, 9, 9),
            new("of", 130.7, 617, 9, 9, 9),
            new("Axis", 141.6, 617, 19, 9, 9),
            new("Account", 162.9, 617, 35, 9, 9),
            new("No:", 201.0, 617, 16, 9, 9),
            new("911010012345678", 219.0, 617, 70, 9, 9),
            new("(From:", 357.9, 617, 30, 9, 9),
            new("01-11-2026", 391.0, 617, 45, 9, 9),
            new("To:", 442.6, 617, 15, 9, 9),
            new("30-11-2026)", 460.1, 617, 48, 9, 9),

            new("Tran", 39.66, 596, 19.50, 9, 9),
            new("Date", 61.41, 596, 17.99, 9, 9),
            new("Chq", 91.73, 596, 16.51, 9, 9),
            new("No", 110.49, 596, 11.00, 9, 9),
            new("Particulars", 202.78, 596, 42.99, 9, 9),
            new("Debit", 339.30, 596, 21.00, 9, 9),
            new("Credit", 400.06, 596, 24.99, 9, 9),
            new("Balance", 473.14, 596, 30.50, 9, 9),
            new("Init.", 537.80, 596, 16.25, 9, 9),
            new("Br", 540.90, 587, 10.00, 9, 9),

            new("OPENING", 132.14, 567, 42.00, 9, 9),
            new("BALANCE", 176.39, 567, 44.00, 9, 9),
            new(opening, 492.60, 567, 38.25, 9, 9),
        };

        var y = 545.0;
        foreach (var r in rows)
        {
            words.Add(new WordBox(r.Date, 38.54, y, 41.99, 9, 9));
            words.Add(new WordBox(r.Particulars, 132.14, y, 160.00, 9, 9));
            if (!string.IsNullOrEmpty(r.Debit))
            {
                words.Add(new WordBox(r.Debit, 354.43, y, 24.75, 9, 9));
            }
            if (!string.IsNullOrEmpty(r.Credit))
            {
                words.Add(new WordBox(r.Credit, 408.19, y, 33.75, 9, 9));
            }
            words.Add(new WordBox(r.Balance, 492.60, y, 38.25, 9, 9));
            words.Add(new WordBox("858", 539.17, y, 13.50, 9, 9));
            y -= 22.0;
        }

        words.Add(new WordBox("TRANSACTION", 132.14, y, 66.50, 9, 9));
        words.Add(new WordBox("TOTAL", 200.89, y, 31.51, 9, 9));
        words.Add(new WordBox(totalDebit, 354.43, y, 24.75, 9, 9));
        words.Add(new WordBox(totalCredit, 408.19, y, 33.75, 9, 9));

        y -= 20.0;
        words.Add(new WordBox("CLOSING", 132.14, y, 41.51, 9, 9));
        words.Add(new WordBox("BALANCE", 175.90, y, 44.00, 9, 9));
        words.Add(new WordBox(closing, 492.60, y, 38.25, 9, 9));

        return new WordDocument(
            WordDocument.CurrentFormatVersion,
            [new WordPage(1, 595, 842, words)]);
    }

    private static string LocateFixturePath(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "TrueTally.Importers.Tests", "Fixtures", "axis", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate Axis fixture '{fileName}'.");
    }
}
