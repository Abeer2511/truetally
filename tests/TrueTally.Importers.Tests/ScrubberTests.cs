using System.Globalization;
using Shouldly;
using TrueTally.Importers;
using TrueTally.Scrubber;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace TrueTally.Importers.Tests;

public sealed class ScrubberTests
{
    [Fact]
    public async Task Scrubbing_synthetic_sbi_statement_keeps_layout_reconciles_balances_and_removes_originals()
    {
        var pdfBytes = BuildSyntheticSbiPdf();
        var originalDoc = PdfWordReader.Read(pdfBytes);

        var tempDir = Path.Combine(Path.GetTempPath(), $"tt-scrub-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var inputPdfPath = Path.Combine(tempDir, "sbi.pdf");
        var outJsonPath = Path.Combine(tempDir, "sbi-01.words.json");
        await File.WriteAllBytesAsync(inputPdfPath, pdfBytes);

        try
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            var exitCode = await ScrubberCli.RunAsync(
                [inputPdfPath, "--bank", "sbi", "--out", outJsonPath, "--seed", "42"],
                stdout,
                stderr);

            exitCode.ShouldBe(0);
            stderr.ToString().ShouldBeEmpty();
            stdout.ToString().ShouldContain("4 reconciled row(s)");
            File.Exists(outJsonPath).ShouldBeTrue();

            var scrubbedJson = await File.ReadAllTextAsync(outJsonPath);
            var scrubbedDoc = WordDocumentJson.ReadFromFile(outJsonPath);

            // 1. Layout and word counts are preserved verbatim.
            scrubbedDoc.Pages.Count.ShouldBe(originalDoc.Pages.Count);
            for (var p = 0; p < originalDoc.Pages.Count; p++)
            {
                var origPage = originalDoc.Pages[p];
                var scrubPage = scrubbedDoc.Pages[p];
                scrubPage.PageNumber.ShouldBe(origPage.PageNumber);
                scrubPage.Width.ShouldBe(origPage.Width);
                scrubPage.Height.ShouldBe(origPage.Height);
                scrubPage.Words.Count.ShouldBe(origPage.Words.Count);

                for (var w = 0; w < origPage.Words.Count; w++)
                {
                    scrubPage.Words[w].X.ShouldBe(origPage.Words[w].X);
                    scrubPage.Words[w].Y.ShouldBe(origPage.Words[w].Y);
                    scrubPage.Words[w].Width.ShouldBe(origPage.Words[w].Width);
                    scrubPage.Words[w].Height.ShouldBe(origPage.Words[w].Height);
                    scrubPage.Words[w].FontSize.ShouldBe(origPage.Words[w].FontSize);
                }
            }

            // 2. Parse rows back and verify row count and running balances reconcile.
            var parsed = ParseScrubbedSbiTable(scrubbedDoc);
            parsed.Rows.Count.ShouldBe(4);
            parsed.OpeningBalance.ShouldNotBe(41250.00m);

            var running = parsed.OpeningBalance;
            foreach (var row in parsed.Rows)
            {
                running = running + row.Credit - row.Debit;
                row.Balance.ShouldBe(running);
            }

            parsed.ClosingBalance.ShouldBe(running);

            // 3. Repeated 12-digit UPI ref maps consistently across rows.
            var refRow1 = ExtractUpiRef(parsed.Rows[0].Description);
            var refRow2 = ExtractUpiRef(parsed.Rows[1].Description);
            var refRow3 = ExtractUpiRef(parsed.Rows[2].Description);
            refRow1.Length.ShouldBe(12);
            refRow1.ShouldBe(refRow3);
            refRow1.ShouldNotBe("987654321012");
            refRow2.Length.ShouldBe(12);
            refRow2.ShouldNotBe(refRow1);
            refRow2.ShouldNotBe("555666777888");

            // 4. Zero original values survive in the scrubbed fixture.
            string[] forbiddenOriginals =
            [
                "Abeer",
                "Sample",
                "99887766554",
                "1234",
                "SBIN0001234",
                "Oak",
                "Street",
                "RAHUL",
                "rahul@okaxis",
                "CoffeeHouse",
                "MANDATE998811",
                "ACMECORP",
                "PRIYA",
                "priya@okhdfc",
                "Bonus",
                "987654321012",
                "555666777888",
                "41,250.00",
                "40,000.00",
                "1,250.00",
                "5,000.00",
                "45,000.00",
                "39,250.00",
                "750.00",
                "44,250.00",
                "CHQ9012",
                "REF0001",
                "REF0002",
                "REF0003",
            ];

            foreach (var forbidden in forbiddenOriginals)
            {
                scrubbedJson.ShouldNotContain(forbidden);
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Scrubbing_synthetic_axis_statement_with_opening_row_reconciles_and_removes_originals()
    {
        var pdfBytes = BuildSyntheticAxisPdf();
        var tempDir = Path.Combine(Path.GetTempPath(), $"tt-scrub-axis-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var inputPdfPath = Path.Combine(tempDir, "axis.pdf");
        var outJsonPath = Path.Combine(tempDir, "axis-01.words.json");
        await File.WriteAllBytesAsync(inputPdfPath, pdfBytes);

        try
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            var exitCode = await ScrubberCli.RunAsync(
                [inputPdfPath, "--bank", "axis", "--out", outJsonPath, "--seed", "7"],
                stdout,
                stderr);

            exitCode.ShouldBe(0);
            stderr.ToString().ShouldBeEmpty();

            var scrubbedJson = await File.ReadAllTextAsync(outJsonPath);
            var scrubbedDoc = WordDocumentJson.ReadFromFile(outJsonPath);

            var parsed = ParseScrubbedAxisTable(scrubbedDoc);
            parsed.Rows.Count.ShouldBe(2);
            parsed.OpeningBalance.ShouldNotBe(10000.00m);

            var running = parsed.OpeningBalance;
            foreach (var row in parsed.Rows)
            {
                running = running + row.Credit - row.Debit;
                row.Balance.ShouldBe(running);
            }

            foreach (var forbidden in new[]
            {
                "Arjun", "Patel", "arjun@okaxis", "777888999000", "10,000.00", "250.00", "9,750.00", "2,000.00", "11,750.00", "GrocerMart"
            })
            {
                scrubbedJson.ShouldNotContain(forbidden);
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Scrubbing_axis_statement_with_right_aligned_debit_near_credit_header_reconciles_totals()
    {
        var doc = new WordDocument(
            FormatVersion: WordDocument.CurrentFormatVersion,
            Pages:
            [
                new WordPage(
                    PageNumber: 1,
                    Width: 595,
                    Height: 842,
                    Words:
                    [
                        new WordBox("Tran", 39.66, 596, 19.50, 9, 9),
                        new WordBox("Date", 61.41, 596, 17.99, 9, 9),
                        new WordBox("Chq", 91.73, 596, 16.51, 9, 9),
                        new WordBox("No", 110.49, 596, 11.00, 9, 9),
                        new WordBox("Particulars", 202.78, 596, 42.99, 9, 9),
                        new WordBox("Debit", 339.30, 596, 21.00, 9, 9),
                        new WordBox("Credit", 400.06, 596, 24.99, 9, 9),
                        new WordBox("Balance", 473.14, 596, 30.50, 9, 9),
                        new WordBox("Init.", 537.80, 596, 16.25, 9, 9),

                        new WordBox("OPENING", 132.14, 567, 42.00, 9, 9),
                        new WordBox("BALANCE", 176.39, 567, 44.00, 9, 9),
                        new WordBox("50000.00", 492.60, 567, 38.25, 9, 9),

                        // Right-aligned Debit ends at x2 = 379.18 (> Credit.X - 24 = 376.06).
                        new WordBox("01-11-2026", 38.54, 545, 41.99, 9, 9),
                        new WordBox("UPI/P2M/123456789012/SHOP", 132.14, 545, 110.00, 9, 9),
                        new WordBox("100.00", 354.43, 545, 24.75, 9, 9),
                        new WordBox("49900.00", 492.60, 545, 38.25, 9, 9),
                        new WordBox("858", 539.17, 545, 13.50, 9, 9),

                        new WordBox("06-11-2026", 38.54, 523, 41.99, 9, 9),
                        new WordBox("NEFT/99887766/ACME", 132.14, 523, 95.00, 9, 9),
                        new WordBox("1000.00", 408.19, 523, 33.75, 9, 9),
                        new WordBox("50900.00", 492.60, 523, 38.25, 9, 9),
                        new WordBox("858", 539.17, 523, 13.50, 9, 9),

                        new WordBox("TRANSACTION", 132.14, 490, 66.50, 9, 9),
                        new WordBox("TOTAL", 200.89, 490, 31.51, 9, 9),
                        new WordBox("100.00", 354.43, 490, 24.75, 9, 9),
                        new WordBox("1000.00", 408.19, 490, 33.75, 9, 9),

                        new WordBox("CLOSING", 132.14, 470, 41.51, 9, 9),
                        new WordBox("BALANCE", 175.90, 470, 44.00, 9, 9),
                        new WordBox("50900.00", 492.60, 470, 38.25, 9, 9),
                    ]),
            ]);

        var scrubbed = StatementScrubber.Scrub(doc, ScrubBank.Axis, seed: 23);
        scrubbed.TransactionRowsReconciled.ShouldBe(2);

        var words = scrubbed.Document.Pages[0].Words;
        var openBal = ParseDecimal(words.Single(w => w.Y == 567 && w.X > 480).Text);
        var row1Debit = ParseDecimal(words.Single(w => w.Y == 545 && w.X > 340 && w.X < 380).Text);
        var row1Bal = ParseDecimal(words.Single(w => w.Y == 545 && w.X > 480 && w.X < 535).Text);
        var row2Credit = ParseDecimal(words.Single(w => w.Y == 523 && w.X > 400 && w.X < 445).Text);
        var row2Bal = ParseDecimal(words.Single(w => w.Y == 523 && w.X > 480 && w.X < 535).Text);
        var totalDebit = ParseDecimal(words.Single(w => w.Y == 490 && w.X > 340 && w.X < 380).Text);
        var totalCredit = ParseDecimal(words.Single(w => w.Y == 490 && w.X > 400 && w.X < 445).Text);
        var closeBal = ParseDecimal(words.Single(w => w.Y == 470 && w.X > 480).Text);

        row1Bal.ShouldBe(openBal - row1Debit);
        row2Bal.ShouldBe(row1Bal + row2Credit);
        totalDebit.ShouldBe(row1Debit);
        totalCredit.ShouldBe(row2Credit);
        closeBal.ShouldBe(row2Bal);
    }

    [Fact]
    public async Task Scrubber_cli_fails_cleanly_on_invalid_args_or_encrypted_pdf()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        (await ScrubberCli.RunAsync([], stdout, stderr)).ShouldBe(1);
        stderr.ToString().ShouldContain("Usage:");

        var tempDir = Path.Combine(Path.GetTempPath(), $"tt-scrub-err-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var encPath = Path.Combine(tempDir, "enc.pdf");
        await File.WriteAllBytesAsync(encPath, PdfProbeTests.BuildMinimalEncryptedAes256Pdf());

        try
        {
            using var stderrEnc = new StringWriter();
            var exitCode = await ScrubberCli.RunAsync(
                [encPath, "--bank", "sbi", "--out", Path.Combine(tempDir, "out.words.json")],
                stdout,
                stderrEnc);

            exitCode.ShouldBe(1);
            stderrEnc.ToString().ShouldContain("password_protected");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static byte[] BuildSyntheticSbiPdf()
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText("Account Name: Abeer Sample", 10, new PdfPoint(30, 800), font);
        p1.AddText("Account Number: 99887766554 XXXX1234", 10, new PdfPoint(30, 785), font);
        p1.AddText("IFSC: SBIN0001234 Address: 14 Oak Street", 10, new PdfPoint(30, 770), font);
        p1.AddText("Your Opening Balance on 01-11-26 is 41,250.00", 10, new PdfPoint(30, 750), font);

        AddSbiRow(p1, font, 725, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        AddSbiRow(p1, font, 705, "05-11-26", "UPI/DR/987654321012/RAHUL/SBIN/rahul@okaxis/", "CHQ9012", "0.00", "1,250.00", "40,000.00");
        p1.AddText("CoffeeHouse", 9, new PdfPoint(62, 694), font);
        AddSbiRow(p1, font, 675, "06-11-26", "UPI/CR/555666777888/PRIYA/HDFC/priya@okhdfc/Bonus", "REF0001", "5,000.00", "0.00", "45,000.00");

        var p2 = builder.AddPage(PageSize.A4);
        AddSbiRow(p2, font, 725, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        AddSbiRow(p2, font, 705, "10-11-26", "UPI/DR/987654321012/RAHUL/SBIN/rahul@okaxis/Refund", "REF0002", "0.00", "5,750.00", "39,250.00");
        AddSbiRow(p2, font, 685, "15-11-26", "ACHDr MANDATE998811 ACMECORP", "REF0003", "0.00", "750.00", "38,500.00");
        p2.AddText("Closing Balance 38,500.00", 10, new PdfPoint(30, 640), font);

        return builder.Build();
    }

    private static void AddSbiRow(
        PdfPageBuilder page,
        PdfDocumentBuilder.AddedFont font,
        double y,
        string date,
        string reference,
        string chq,
        string credit,
        string debit,
        string balance)
    {
        page.AddText(date, 9, new PdfPoint(19, y), font);
        page.AddText(reference, 9, new PdfPoint(62, y), font);
        page.AddText(chq, 9, new PdfPoint(295, y), font);
        page.AddText(credit, 9, new PdfPoint(405, y), font);
        page.AddText(debit, 9, new PdfPoint(465, y), font);
        page.AddText(balance, 9, new PdfPoint(520, y), font);
    }

    private static byte[] BuildSyntheticAxisPdf()
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);

        p1.AddText("Tran Date", 9, new PdfPoint(25, 750), font);
        p1.AddText("Chq No", 9, new PdfPoint(95, 750), font);
        p1.AddText("Particulars", 9, new PdfPoint(150, 750), font);
        p1.AddText("Debit", 9, new PdfPoint(360, 750), font);
        p1.AddText("Credit", 9, new PdfPoint(420, 750), font);
        p1.AddText("Balance", 9, new PdfPoint(480, 750), font);
        p1.AddText("Init. Br", 9, new PdfPoint(545, 750), font);

        p1.AddText("OPENING BALANCE", 9, new PdfPoint(150, 730), font);
        p1.AddText("10,000.00", 9, new PdfPoint(480, 730), font);

        AddAxisRow(p1, font, 710, "05-11-2026", "CHQ101", "UPI/P2M/777888999000/GrocerMart/arjun@okaxis", "250.00", "", "9,750.00", "001");
        AddAxisRow(p1, font, 690, "08-11-2026", "CHQ102", "UPI/P2A/777888999001/Arjun/Patel", "", "2,000.00", "11,750.00", "001");

        return builder.Build();
    }

    private static void AddAxisRow(
        PdfPageBuilder page,
        PdfDocumentBuilder.AddedFont font,
        double y,
        string date,
        string chq,
        string particulars,
        string debit,
        string credit,
        string balance,
        string br)
    {
        page.AddText(date, 9, new PdfPoint(25, y), font);
        page.AddText(chq, 9, new PdfPoint(95, y), font);
        page.AddText(particulars, 9, new PdfPoint(150, y), font);
        if (!string.IsNullOrEmpty(debit))
        {
            page.AddText(debit, 9, new PdfPoint(360, y), font);
        }
        if (!string.IsNullOrEmpty(credit))
        {
            page.AddText(credit, 9, new PdfPoint(420, y), font);
        }
        page.AddText(balance, 9, new PdfPoint(480, y), font);
        page.AddText(br, 9, new PdfPoint(545, y), font);
    }

    private sealed record ParsedRow(string Description, decimal Credit, decimal Debit, decimal Balance);

    private sealed record ParsedStatementSummary(decimal OpeningBalance, decimal ClosingBalance, List<ParsedRow> Rows);

    private static ParsedStatementSummary ParseScrubbedSbiTable(WordDocument doc)
    {
        decimal opening = 0m;
        decimal closing = 0m;
        var rows = new List<ParsedRow>();

        foreach (var page in doc.Pages)
        {
            var yGroups = page.Words
                .GroupBy(w => Math.Round(w.Y / 4.0) * 4.0)
                .OrderByDescending(g => g.Key);

            foreach (var g in yGroups)
            {
                var lineWords = g.OrderBy(w => w.X).ToList();
                var text = string.Join(" ", lineWords.Select(w => w.Text));
                if (text.Contains("Your Opening Balance", StringComparison.OrdinalIgnoreCase))
                {
                    opening = ParseDecimal(lineWords[^1].Text);
                    continue;
                }

                if (text.Contains("Closing Balance", StringComparison.OrdinalIgnoreCase))
                {
                    closing = ParseDecimal(lineWords[^1].Text);
                    continue;
                }

                var dateWord = lineWords.FirstOrDefault(w => w.X < 60 && w.Text.Contains('-', StringComparison.Ordinal));
                if (dateWord is null)
                {
                    continue;
                }

                var desc = string.Join(" ", lineWords.Where(w => w.X >= 60 && w.X < 290).Select(w => w.Text));
                var creditWord = lineWords.FirstOrDefault(w => w.X >= 390 && w.X < 450);
                var debitWord = lineWords.FirstOrDefault(w => w.X >= 450 && w.X < 510);
                var balanceWord = lineWords.First(w => w.X >= 510);

                rows.Add(new ParsedRow(
                    Description: desc,
                    Credit: creditWord is null ? 0m : ParseDecimal(creditWord.Text),
                    Debit: debitWord is null ? 0m : ParseDecimal(debitWord.Text),
                    Balance: ParseDecimal(balanceWord.Text)));
            }
        }

        return new ParsedStatementSummary(opening, closing, rows);
    }

    private static ParsedStatementSummary ParseScrubbedAxisTable(WordDocument doc)
    {
        decimal opening = 0m;
        var rows = new List<ParsedRow>();

        foreach (var page in doc.Pages)
        {
            var yGroups = page.Words
                .GroupBy(w => Math.Round(w.Y / 4.0) * 4.0)
                .OrderByDescending(g => g.Key);

            foreach (var g in yGroups)
            {
                var lineWords = g.OrderBy(w => w.X).ToList();
                var text = string.Join(" ", lineWords.Select(w => w.Text));
                if (text.Contains("OPENING BALANCE", StringComparison.OrdinalIgnoreCase))
                {
                    opening = ParseDecimal(lineWords.First(w => w.X >= 470 && w.X < 540).Text);
                    continue;
                }

                var dateWord = lineWords.FirstOrDefault(w => w.X < 60 && w.Text.Contains('-', StringComparison.Ordinal));
                if (dateWord is null)
                {
                    continue;
                }

                var desc = string.Join(" ", lineWords.Where(w => w.X >= 140 && w.X < 350).Select(w => w.Text));
                var debitWord = lineWords.FirstOrDefault(w => w.X >= 350 && w.X < 410);
                var creditWord = lineWords.FirstOrDefault(w => w.X >= 410 && w.X < 470);
                var balanceWord = lineWords.First(w => w.X >= 470 && w.X < 540);

                rows.Add(new ParsedRow(
                    Description: desc,
                    Credit: creditWord is null ? 0m : ParseDecimal(creditWord.Text),
                    Debit: debitWord is null ? 0m : ParseDecimal(debitWord.Text),
                    Balance: ParseDecimal(balanceWord.Text)));
            }
        }

        return new ParsedStatementSummary(opening, rows[^1].Balance, rows);
    }

    [Fact]
    public async Task Scrubbing_multi_section_sbi_relationship_summary_reconciles_savings_empty_and_loan_sections_independently()
    {
        var pdfBytes = BuildSyntheticMultiSectionSbiPdf();
        var originalDoc = PdfWordReader.Read(pdfBytes);

        var scrubbed = StatementScrubber.Scrub(originalDoc, ScrubBank.Sbi, seed: 108);
        scrubbed.TransactionRowsReconciled.ShouldBe(5);

        var json = WordDocumentJson.Serialize(scrubbed.Document, indented: false);
        foreach (var secret in new[]
        {
            "ROHAN", "SHARMA", "rohan@oksbi", "112233445566", "SBIN0009999",
            "40,000.00", "40,500.00", "39,500.00", "287,145.00", "275,522.00", "277,640.00",
        })
        {
            json.ShouldNotContain(secret);
        }

        json.ShouldContain("\"SAVING\"");
        json.ShouldContain("\"DL/TL\"");
        json.ShouldContain("\"OVERVIEW\"");

        // Verify page footer ordinals remained intact across pages.
        scrubbed.Document.Pages[0].Words.Select(w => w.Text).TakeLast(3).ShouldBe(["1", "of", "4"]);
        scrubbed.Document.Pages[3].Words.Select(w => w.Text).TakeLast(3).ShouldBe(["4", "of", "4"]);

        // Reconcile Savings Section (Page 2) independently.
        var p2Words = scrubbed.Document.Pages[1].Words;
        var savOpenLine = p2Words.Where(w => Math.Abs(w.Y - 620) < 3).OrderBy(w => w.X).ToList();
        var savOpening = ParseDecimal(savOpenLine.First(w => w.X >= 170 && w.X < 300).Text);
        var savCloseLine = p2Words.Where(w => Math.Abs(w.Y - 540) < 3).OrderBy(w => w.X).ToList();
        var savClosing = ParseDecimal(savCloseLine.Last().Text);

        var savRunning = savOpening;
        foreach (var rowY in new[] { 600.0, 580.0, 560.0 })
        {
            var r = p2Words.Where(w => Math.Abs(w.Y - rowY) < 3).OrderBy(w => w.X).ToList();
            var c = ParseDecimal(r.First(w => w.X >= 390 && w.X < 450).Text);
            var d = ParseDecimal(r.First(w => w.X >= 450 && w.X < 510).Text);
            var b = ParseDecimal(r.First(w => w.X >= 510).Text);
            savRunning = savRunning + c - d;
            b.ShouldBe(savRunning);
        }
        savClosing.ShouldBe(savRunning);

        // Reconcile DL/TL Loan Section (Page 4) independently using debt polarity (prev - credit + debit = bal).
        var p4Words = scrubbed.Document.Pages[3].Words;
        var loanOpenLine = p4Words.Where(w => Math.Abs(w.Y - 620) < 3).OrderBy(w => w.X).ToList();
        var loanOpening = ParseDecimal(loanOpenLine.First(w => w.X >= 130 && w.X < 300).Text);
        var loanCloseLine = p4Words.Where(w => Math.Abs(w.Y - 560) < 3).OrderBy(w => w.X).ToList();
        var loanClosing = ParseDecimal(loanCloseLine.Last().Text);

        var loanRunning = loanOpening;
        foreach (var rowY in new[] { 600.0, 580.0 })
        {
            var r = p4Words.Where(w => Math.Abs(w.Y - rowY) < 3).OrderBy(w => w.X).ToList();
            var c = ParseDecimal(r.First(w => w.X >= 390 && w.X < 450).Text);
            var d = ParseDecimal(r.First(w => w.X >= 450 && w.X < 510).Text);
            var b = ParseDecimal(r.First(w => w.X >= 510).Text);
            loanRunning = loanRunning - c + d;
            b.ShouldBe(loanRunning);
        }
        loanClosing.ShouldBe(loanRunning);
        loanClosing.ShouldNotBe(savClosing);
    }

    [Fact]
    public void Scrubbing_multi_page_sbi_table_with_banner_transaction_and_details_reconciles_across_pages()
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        void AddTopBanner(PdfPageBuilder page, int num, int total)
        {
            page.AddText("Transaction", 8, new PdfPoint(144, 737), font);
            page.AddText("Fixed", 8, new PdfPoint(227, 737), font);
            page.AddText("Deposits", 8, new PdfPoint(246, 737), font);
            page.AddText("Details", 8, new PdfPoint(503, 737), font);
            page.AddText($"Visit https://sbi.co.in {num} of {total}", 8, new PdfPoint(20, 28), font);
        }

        var p1 = builder.AddPage(PageSize.A4);
        AddTopBanner(p1, 1, 2);
        p1.AddText("TRANSACTION DETAILS", 11, new PdfPoint(10, 685), font);
        p1.AddText("SAVING ACCOUNT", 10, new PdfPoint(15, 656), font);
        p1.AddText("XXXXXXX1111", 10, new PdfPoint(15, 639), font);
        p1.AddText("TRANSACTION OVERVIEW", 10, new PdfPoint(10, 231), font);
        AddSbiRow(p1, font, 214, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        p1.AddText("Your Opening Balance on 01-04-26: 5,882.34 null null null null", 8, new PdfPoint(12, 198), font);
        AddSbiRow(p1, font, 73, "27-04-26", "ACHDr MANDATE01", "-", "0", "1,000.00", "4,882.34");
        AddSbiRow(p1, font, 58, "28-04-26", "UPI/CR/885019829646/ALICE/SBIN/alice@oksbi/", "-", "336.34", "0", "5,218.68");

        var p2 = builder.AddPage(PageSize.A4);
        AddTopBanner(p2, 2, 2);
        AddSbiRow(p2, font, 685, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        AddSbiRow(p2, font, 669, "30-04-26", "UPI/CR/110288779621/BOB/SBIN/bob@oksbi/UPI", "-", "365.82", "0", "5,584.50");
        p2.AddText("Your Closing Balance on 30-04-26: 5,584.50", 8, new PdfPoint(12, 654), font);

        var originalDoc = PdfWordReader.Read(builder.Build());
        var scrubbed = StatementScrubber.Scrub(originalDoc, ScrubBank.Sbi, seed: 17);
        scrubbed.TransactionRowsReconciled.ShouldBe(3);

        var parsed = SbiStatementParser.Parse(scrubbed.Document);
        parsed.Sections.Count.ShouldBe(1);
        parsed.Sections[0].Lines.Count.ShouldBe(3);
        parsed.Sections[0].ClosingBalance.ShouldBe(parsed.Sections[0].Lines[^1].RunningBalance);
    }

    private static byte[] BuildSyntheticMultiSectionSbiPdf()
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        void AddBannerAndFooter(PdfPageBuilder page, int num, int total)
        {
            page.AddText("Summary", 8, new PdfPoint(50, 745), font);
            page.AddText("Transaction", 8, new PdfPoint(495, 743), font);
            page.AddText("Details", 8, new PdfPoint(503, 735), font);
            page.AddText($"Visit https://sbi.co.in {num} of {total}", 8, new PdfPoint(20, 28), font);
        }

        // Page 1: Summary overview (no transaction tables)
        var p1 = builder.AddPage(PageSize.A4);
        AddBannerAndFooter(p1, 1, 4);
        p1.AddText("MY ACCOUNTS", 10, new PdfPoint(20, 680), font);
        p1.AddText("DL/TL ACCOUNT INR -277,640.00", 9, new PdfPoint(20, 650), font);

        // Page 2: SAVING ACCOUNT #1 with mangled opening wording + 3 rows
        var p2 = builder.AddPage(PageSize.A4);
        AddBannerAndFooter(p2, 2, 4);
        p2.AddText("TRANSACTION DETAILS", 11, new PdfPoint(10, 690), font);
        p2.AddText("SAVING ACCOUNT", 10, new PdfPoint(15, 670), font);
        p2.AddText("XXXXXXX1111", 10, new PdfPoint(15, 655), font);
        p2.AddText("TRANSACTION OVERVIEW", 10, new PdfPoint(10, 642), font);
        AddSbiRow(p2, font, 632, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        p2.AddText("Xyzab Qrstuvwxyz Abcdefghijk on 01-10-26: 40,000.00 null null null null", 8, new PdfPoint(12, 620), font);
        AddSbiRow(p2, font, 600, "02-10-26", "UPI/CR/112233445566/ROHAN/SBIN/rohan@oksbi/Pay", "-", "500.00", "0", "40,500.00");
        AddSbiRow(p2, font, 580, "03-10-26", "ACHDr MANDATE77 SHARMA", "-", "0", "1,000.00", "39,500.00");
        AddSbiRow(p2, font, 560, "03-10-26", "ACHDr MANDATE77 SHARMA", "-", "0", "1,000.00", "38,500.00");
        p2.AddText("Your Closing Balance on 31-10-26: 38,500.00", 8, new PdfPoint(12, 540), font);

        // Page 3: SAVING ACCOUNT #2 with 0 transactions
        var p3 = builder.AddPage(PageSize.A4);
        AddBannerAndFooter(p3, 3, 4);
        p3.AddText("TRANSACTION DETAILS", 11, new PdfPoint(10, 690), font);
        p3.AddText("SAVING ACCOUNT", 10, new PdfPoint(15, 670), font);
        p3.AddText("XXXXXXX2222", 10, new PdfPoint(15, 655), font);
        p3.AddText("Available Balance 1,212.00", 8, new PdfPoint(15, 620), font);

        // Page 4: DL/TL ACCOUNT (Loan debt polarity)
        var p4 = builder.AddPage(PageSize.A4);
        AddBannerAndFooter(p4, 4, 4);
        p4.AddText("TRANSACTION DETAILS", 11, new PdfPoint(10, 690), font);
        p4.AddText("DL/TL ACCOUNT", 10, new PdfPoint(15, 670), font);
        p4.AddText("XXXXXXX3333", 10, new PdfPoint(15, 655), font);
        p4.AddText("TRANSACTION OVERVIEW", 10, new PdfPoint(10, 642), font);
        AddSbiRow(p4, font, 632, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        p4.AddText("Your Opening Balance on 01-10-26: 287,145.00 null null null null", 8, new PdfPoint(12, 620), font);
        AddSbiRow(p4, font, 600, "05-10-26", "O.S. DEPOSIT TRANSFER", "-", "11,623.00", "0", "275,522.00");
        AddSbiRow(p4, font, 580, "31-10-26", "INTEREST", "-", "0", "2,118.00", "277,640.00");
        p4.AddText("Your Closing Balance on 31-10-26: 277,640.00", 8, new PdfPoint(12, 560), font);

        return builder.Build();
    }

    private static decimal ParseDecimal(string text) =>
        decimal.Parse(text.Replace(",", string.Empty, StringComparison.Ordinal), CultureInfo.InvariantCulture);

    private static string ExtractUpiRef(string description)
    {
        var parts = description.Split('/');
        return parts.Length >= 3 ? parts[2] : string.Empty;
    }
}
