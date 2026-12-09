using Shouldly;
using TrueTally.Importers;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace TrueTally.Importers.Tests;

public sealed class PdfWordReaderTests
{
    [Fact]
    public void Reads_words_with_coordinates_and_round_trips_json()
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText("Date Credit Debit Balance", 10, new PdfPoint(40, 740), font);
        var p2 = builder.AddPage(PageSize.A4);
        p2.AddText("Closing 100.00", 9, new PdfPoint(40, 700), font);

        var wordDoc = PdfWordReader.Read(builder.Build());

        wordDoc.FormatVersion.ShouldBe(WordDocument.CurrentFormatVersion);
        wordDoc.Pages.Count.ShouldBe(2);
        wordDoc.Pages[0].PageNumber.ShouldBe(1);
        wordDoc.Pages[0].Words.Count.ShouldBe(4);
        wordDoc.Pages[0].Words[0].Text.ShouldBe("Date");
        wordDoc.Pages[0].Words[0].FontSize.ShouldBe(10);
        wordDoc.Pages[1].Words.Select(static w => w.Text).ShouldBe(["Closing", "100.00"]);

        var json = WordDocumentJson.Serialize(wordDoc);
        var roundTripped = WordDocumentJson.Deserialize(json);
        roundTripped.Pages.Count.ShouldBe(2);
        roundTripped.Pages[0].Words.ShouldBe(wordDoc.Pages[0].Words);
        roundTripped.Pages[1].Words.ShouldBe(wordDoc.Pages[1].Words);
    }

    [Fact]
    public void Encrypted_pdf_throws_password_protected_without_asking_for_password()
    {
        var bytes = PdfProbeTests.BuildMinimalEncryptedAes256Pdf();

        var ex = Should.Throw<PdfWordReadException>(() => PdfWordReader.Read(bytes));
        ex.Code.ShouldBe("password_protected");
    }

    [Fact]
    public void Blank_page_throws_no_text_layer_with_page_location()
    {
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = builder.AddPage(PageSize.A4);
        p1.AddText("Header", 10, new PdfPoint(40, 740), font);
        builder.AddPage(PageSize.A4);

        var ex = Should.Throw<PdfWordReadException>(() => PdfWordReader.Read(builder.Build()));
        ex.Code.ShouldBe("no_text_layer");
        ex.Location.ShouldBe("page 2");
    }

    [Fact]
    public void Invalid_pdf_or_json_throws_coded_exception_without_leaking_input()
    {
        var invalidPdf = "NOT_A_PDF secret.name@okaxis 99887766554"u8.ToArray();
        var pdfEx = Should.Throw<PdfWordReadException>(() => PdfWordReader.Read(invalidPdf));
        pdfEx.Code.ShouldBe("invalid_pdf");
        pdfEx.Message.ShouldNotContain("secret.name");

        var jsonEx = Should.Throw<PdfWordReadException>(() => WordDocumentJson.Deserialize("{not valid json secret@vpa"));
        jsonEx.Code.ShouldBe("invalid_word_document");
        jsonEx.Message.ShouldNotContain("secret@vpa");
    }
}
