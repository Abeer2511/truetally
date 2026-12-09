using System.Globalization;
using System.Text;
using Shouldly;
using TrueTally.Importers;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace TrueTally.Importers.Tests;

public sealed class PdfProbeTests
{
    [Fact]
    public async Task Probe_on_synthetic_statement_prints_shape_only_and_no_row_content()
    {
        var pdfBytes = BuildSyntheticStatementPdf();
        var tempPath = Path.Combine(Path.GetTempPath(), $"tt-probe-{Guid.NewGuid():N}.pdf");
        await File.WriteAllBytesAsync(tempPath, pdfBytes);

        try
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            var exitCode = await PdfProbeCli.RunAsync([tempPath], stdout, stderr);

            exitCode.ShouldBe(0);
            stderr.ToString().ShouldBeEmpty();

            var output = stdout.ToString();
            output.ShouldContain("Encrypted: no");
            output.ShouldContain("EncryptionMethod: none");
            output.ShouldContain("OpenedWithoutPassword: yes");
            output.ShouldContain("Pages: 2");
            output.ShouldContain("WordsPerPage: p1=");
            output.ShouldContain("p2=");
            output.ShouldContain("ColumnXClusters:");
            output.ShouldContain("HeaderWords:");

            // Header words must be detected
            output.ShouldContain("Date");
            output.ShouldContain("Transaction");
            output.ShouldContain("Reference");
            output.ShouldContain("Credit");
            output.ShouldContain("Debit");
            output.ShouldContain("Balance");

            var report = PdfProbeAnalyzer.Analyze(pdfBytes);
            report.ColumnXClusters.Count.ShouldBeGreaterThanOrEqualTo(5);
            report.PageCount.ShouldBe(2);
            report.WordsPerPage[0].ShouldBeGreaterThan(0);
            report.WordsPerPage[1].ShouldBeGreaterThan(0);

            // Must print NO row content and NO account-holder info
            string[] forbiddenRowTokens =
            [
                "Synthetic",
                "Owner",
                "99887766554",
                "17-11-26",
                "18-11-26",
                "ROW_SENTINEL_MERCHANT",
                "ACH_DUPLICATE_VENDOR",
                "synthetic.payee@okbank",
                "987654321012",
                "41250.00",
                "195.00",
                "41055.00",
                "5000.00",
                "46055.00",
                "CHQ9012",
            ];

            foreach (var forbidden in forbiddenRowTokens)
            {
                output.ShouldNotContain(forbidden);
            }
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task Probe_on_encrypted_pdf_reports_encryption_without_asking_for_password()
    {
        var encryptedPdfBytes = BuildMinimalEncryptedAes256Pdf();
        var tempPath = Path.Combine(Path.GetTempPath(), $"tt-probe-enc-{Guid.NewGuid():N}.pdf");
        await File.WriteAllBytesAsync(tempPath, encryptedPdfBytes);

        try
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            var exitCode = await PdfProbeCli.RunAsync([tempPath], stdout, stderr);

            exitCode.ShouldBe(0);
            stderr.ToString().ShouldBeEmpty();

            var output = stdout.ToString();
            output.ShouldContain("Encrypted: yes");
            output.ShouldContain("EncryptionMethod: AES-256");
            output.ShouldContain("OpenedWithoutPassword: no");
            output.ShouldContain("WordsPerPage: none");
            output.ShouldContain("ColumnXClusters: none");
            output.ShouldContain("HeaderWords: none");
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    [Fact]
    public void Probe_on_blank_pdf_reports_zero_words_and_no_clusters()
    {
        using var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4);
        var bytes = builder.Build();

        var report = PdfProbeAnalyzer.Analyze(bytes);

        report.IsEncrypted.ShouldBeFalse();
        report.OpenedWithoutPassword.ShouldBeTrue();
        report.PageCount.ShouldBe(1);
        report.WordsPerPage.ShouldBe([0]);
        report.ColumnXClusters.ShouldBeEmpty();
        report.HeaderWords.ShouldBeEmpty();
    }

    [Fact]
    public async Task Probe_returns_nonzero_when_arguments_or_file_are_invalid()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        (await PdfProbeCli.RunAsync([], stdout, stderr)).ShouldBe(1);
        stderr.ToString().ShouldContain("Usage:");

        using var stderrMissing = new StringWriter();
        var missingPath = Path.Combine(Path.GetTempPath(), $"does-not-exist-{Guid.NewGuid():N}.pdf");
        (await PdfProbeCli.RunAsync([missingPath], stdout, stderrMissing)).ShouldBe(1);
        stderrMissing.ToString().ShouldContain("not found");
    }

    private static byte[] BuildSyntheticStatementPdf()
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        var page1 = builder.AddPage(PageSize.A4);
        // Synthetic account-holder block (must never appear in PdfProbe output)
        page1.AddText("Account Holder: Synthetic Owner", 10, new PdfPoint(40, 790), font);
        page1.AddText("Account Number: 99887766554", 10, new PdfPoint(40, 774), font);

        // Table header row
        AddRow(page1, font, 730, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");

        // Table data rows (realistic column widths with multi-line narration wrap)
        AddRow(page1, font, 710, "17-11-26", "UPI/DR/987654321012/", "CHQ9012", "0.00", "195.00", "41055.00");
        page1.AddText("ROW_SENTINEL_MERCHANT synthetic.payee@okbank", 9, new PdfPoint(100, 698), font);
        AddRow(page1, font, 680, "18-11-26", "ACHCr ACH_DUPLICATE_VENDOR", "REF0001", "5000.00", "0.00", "46055.00");

        var page2 = builder.AddPage(PageSize.A4);
        AddRow(page2, font, 730, "Date", "Transaction Reference", "Ref.No./Chq.No.", "Credit", "Debit", "Balance");
        AddRow(page2, font, 710, "19-11-26", "UPI/CR/987654321013/", "REF0002", "100.00", "0.00", "46155.00");
        page2.AddText("ROW_SENTINEL_MERCHANT synthetic.payee@okbank", 9, new PdfPoint(100, 698), font);

        return builder.Build();
    }

    private static void AddRow(
        PdfPageBuilder page,
        PdfDocumentBuilder.AddedFont font,
        double y,
        string colDate,
        string colRefText,
        string colChq,
        string colCredit,
        string colDebit,
        string colBalance)
    {
        page.AddText(colDate, 9, new PdfPoint(40, y), font);
        page.AddText(colRefText, 9, new PdfPoint(100, y), font);
        page.AddText(colChq, 9, new PdfPoint(310, y), font);
        page.AddText(colCredit, 9, new PdfPoint(395, y), font);
        page.AddText(colDebit, 9, new PdfPoint(455, y), font);
        page.AddText(colBalance, 9, new PdfPoint(515, y), font);
    }

    internal static byte[] BuildMinimalEncryptedAes256Pdf()
    {
        var objects = new List<string>
        {
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>\nendobj\n",
            "4 0 obj\n<< /Filter /Standard /V 5 /R 6 /Length 256 /P -1028 /O <" + new string('A', 96) + "> /U <" + new string('B', 96) + "> /OE <" + new string('C', 64) + "> /UE <" + new string('D', 64) + "> /Perms <" + new string('E', 32) + "> /CF << /StdCF << /AuthEvent /DocOpen /CFM /AESV3 /Length 32 >> >> /StmF /StdCF /StrF /StdCF >>\nendobj\n",
        };

        var sb = new StringBuilder();
        sb.Append("%PDF-1.7\n");
        var offsets = new List<int> { 0 };

        foreach (var obj in objects)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(obj);
        }

        var xrefOffset = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append(string.Format(CultureInfo.InvariantCulture, "xref\n0 {0}\n", offsets.Count));
        sb.Append("0000000000 65535 f \n");
        for (var i = 1; i < offsets.Count; i++)
        {
            sb.Append(string.Format(CultureInfo.InvariantCulture, "{0:D10} 00000 n \n", offsets[i]));
        }

        sb.Append(string.Format(
            CultureInfo.InvariantCulture,
            "trailer\n<< /Size {0} /Root 1 0 R /Encrypt 4 0 R /ID [<0123456789ABCDEF0123456789ABCDEF> <0123456789ABCDEF0123456789ABCDEF>] >>\nstartxref\n{1}\n%%EOF\n",
            offsets.Count,
            xrefOffset));

        return Encoding.ASCII.GetBytes(sb.ToString());
    }
}
