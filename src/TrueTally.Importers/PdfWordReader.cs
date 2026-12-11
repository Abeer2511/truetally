using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Exceptions;

namespace TrueTally.Importers;

/// <summary>
/// Exception thrown when reading a PDF or word layout fails. Carries only a stable error code and optional location (D-063).
/// </summary>
public sealed class PdfWordReadException : Exception
{
    public string Code { get; }
    public string? Location { get; }

    public PdfWordReadException(string code, string? location)
        : base(location is null ? code : $"{code} ({location})")
    {
        Code = code;
        Location = location;
    }
}

/// <summary>
/// Reads PDF words with their coordinates using PdfPig without any password (D-017, D-042).
/// </summary>
public static class PdfWordReader
{
    public static WordDocument ReadFile(string path, bool allowEmptyPages = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes = File.ReadAllBytes(path);
        return Read(bytes, allowEmptyPages);
    }

    public static WordDocument Read(byte[] pdfBytes, bool allowEmptyPages = false)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);

        PdfDocument document;
        try
        {
            document = PdfDocument.Open(pdfBytes, new ParsingOptions { UseLenientParsing = true });
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new PdfWordReadException("password_protected", null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new PdfWordReadException("invalid_pdf", null);
        }

        using (document)
        {
            if (document.NumberOfPages == 0)
            {
                throw new PdfWordReadException("no_text_layer", "document");
            }

            var pages = new List<WordPage>(document.NumberOfPages);
            var totalWords = 0;
            foreach (var page in document.GetPages())
            {
                var pdfWords = page.GetWords().ToList();
                if (pdfWords.Count == 0 && !allowEmptyPages)
                {
                    throw new PdfWordReadException("no_text_layer", $"page {page.Number}");
                }

                totalWords += pdfWords.Count;

                var words = new List<WordBox>(pdfWords.Count);
                foreach (var w in pdfWords)
                {
                    var fontSize = ResolveFontSize(w);
                    words.Add(new WordBox(
                        Text: w.Text,
                        X: Math.Round(w.BoundingBox.Left, 2),
                        Y: Math.Round(w.BoundingBox.Bottom, 2),
                        Width: Math.Round(w.BoundingBox.Width, 2),
                        Height: Math.Round(w.BoundingBox.Height, 2),
                        FontSize: Math.Round(fontSize, 2)));
                }

                pages.Add(new WordPage(
                    PageNumber: page.Number,
                    Width: Math.Round(page.Width, 2),
                    Height: Math.Round(page.Height, 2),
                    Words: words));
            }

            if (totalWords == 0)
            {
                throw new PdfWordReadException("no_text_layer", "document");
            }

            return new WordDocument(WordDocument.CurrentFormatVersion, pages);
        }
    }

    private static double ResolveFontSize(Word word)
    {
        if (word.Letters.Count > 0)
        {
            var pointSize = word.Letters[0].PointSize;
            if (pointSize > 0)
            {
                return pointSize;
            }

            var fontSize = word.Letters[0].FontSize;
            if (fontSize > 0)
            {
                return fontSize;
            }
        }

        return word.BoundingBox.Height;
    }
}
