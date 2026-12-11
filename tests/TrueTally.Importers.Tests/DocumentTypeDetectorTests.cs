using Shouldly;
using TrueTally.Core;
using TrueTally.Importers;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace TrueTally.Importers.Tests;

public sealed class DocumentTypeDetectorTests
{
    [Fact]
    public void Detects_axis_myzone_and_axis_flipkart_card_fixtures_distinct_from_axis_savings()
    {
        var myzone = WordDocumentJson.ReadFromFile(LocateFixturePath("cards", "axis", "axis-myzone-1026.words.json"));
        var flipkart = WordDocumentJson.ReadFromFile(LocateFixturePath("cards", "axis", "axis-flipkart-0726.words.json"));
        var savings = WordDocumentJson.ReadFromFile(LocateFixturePath("axis", "axis-01.words.json"));

        DocumentTypeDetector.DetectPdfDocType(myzone).ShouldBe(DocTypes.AxisCard);
        DocumentTypeDetector.DetectPdfDocType(flipkart).ShouldBe(DocTypes.AxisCard);
        DocumentTypeDetector.DetectPdfDocType(savings).ShouldBe(DocTypes.AxisStatement);
    }

    [Fact]
    public void Detects_all_sbi_pulse_card_fixtures_distinct_from_sbi_bank_statements()
    {
        foreach (var file in new[]
        {
            "sbi-pulse-0826.words.json",
            "sbi-pulse-0926.words.json",
            "sbi-pulse-1026.words.json",
            "sbi-pulse-1126.words.json",
            "sbi-pulse-1226.words.json",
        })
        {
            var card = WordDocumentJson.ReadFromFile(LocateFixturePath("cards", "sbi", file));
            DocumentTypeDetector.DetectPdfDocType(card).ShouldBe(DocTypes.SbiCard, file);
        }

        var sbiBank1 = WordDocumentJson.ReadFromFile(LocateFixturePath("sbi", "sbi-01.words.json"));
        var sbiBank2 = WordDocumentJson.ReadFromFile(LocateFixturePath("sbi", "sbi-02.words.json"));
        DocumentTypeDetector.DetectPdfDocType(sbiBank1).ShouldBe(DocTypes.SbiStatement);
        DocumentTypeDetector.DetectPdfDocType(sbiBank2).ShouldBe(DocTypes.SbiStatement);
    }

    [Fact]
    public void Detects_all_icici_amazon_card_fixtures_as_icici_card()
    {
        foreach (var file in new[]
        {
            "icici-amazon-0826.words.json",
            "icici-amazon-0926.words.json",
            "icici-amazon-1026.words.json",
            "icici-amazon-1126.words.json",
        })
        {
            var card = WordDocumentJson.ReadFromFile(LocateFixturePath("cards", "icici", file));
            DocumentTypeDetector.DetectPdfDocType(card).ShouldBe(DocTypes.IciciCard, file);
        }
    }

    [Fact]
    public void Inspect_for_upload_accepts_pdf_with_blank_promo_page_while_rejecting_all_blank_pdf()
    {
        using var cardWithPromo = new PdfDocumentBuilder();
        var font = cardWithPromo.AddStandard14Font(Standard14Font.Helvetica);
        var p1 = cardWithPromo.AddPage(PageSize.A4);
        p1.AddText("Axis Bank CREDIT CARD STATEMENT", 10, new PdfPoint(40, 760), font);
        p1.AddText("Date Transaction Details Amount (Rs.)", 9, new PdfPoint(40, 700), font);
        cardWithPromo.AddPage(PageSize.A4); // blank promo page

        var inspection = DocumentTypeDetector.InspectForUpload("axis-card.pdf", cardWithPromo.Build());
        inspection.Outcome.ShouldBe(UploadInspectionOutcome.Queued);
        inspection.DocType.ShouldBe(DocTypes.AxisCard);

        using var allBlank = new PdfDocumentBuilder();
        allBlank.AddPage(PageSize.A4);
        allBlank.AddPage(PageSize.A4);

        var blankInspection = DocumentTypeDetector.InspectForUpload("empty.pdf", allBlank.Build());
        blankInspection.Outcome.ShouldBe(UploadInspectionOutcome.Queued);
        blankInspection.DocType.ShouldBe(DocTypes.Unknown);
        blankInspection.WordDocument.ShouldBeNull();
    }

    private static string LocateFixturePath(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(
                [dir.FullName, "tests", "TrueTally.Importers.Tests", "Fixtures", .. relativeParts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate fixture '{Path.Combine(relativeParts)}'.");
    }
}
