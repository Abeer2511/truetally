using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrueTally.Importers;

public sealed record WordBox(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("x")] double X,
    [property: JsonPropertyName("y")] double Y,
    [property: JsonPropertyName("width")] double Width,
    [property: JsonPropertyName("height")] double Height,
    [property: JsonPropertyName("fontSize")] double FontSize);

public sealed record WordPage(
    [property: JsonPropertyName("pageNumber")] int PageNumber,
    [property: JsonPropertyName("width")] double Width,
    [property: JsonPropertyName("height")] double Height,
    [property: JsonPropertyName("words")] IReadOnlyList<WordBox> Words);

public sealed record WordDocument(
    [property: JsonPropertyName("formatVersion")] int FormatVersion,
    [property: JsonPropertyName("pages")] IReadOnlyList<WordPage> Pages)
{
    public const int CurrentFormatVersion = 1;
}

public static class WordDocumentJson
{
    private static readonly JsonSerializerOptions IndentedOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly JsonSerializerOptions CompactOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string Serialize(WordDocument document, bool indented = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, indented ? IndentedOptions : CompactOptions);
    }

    public static WordDocument Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        WordDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<WordDocument>(json, IndentedOptions);
        }
        catch (JsonException)
        {
            throw new PdfWordReadException("invalid_word_document", null);
        }

        if (document is null || document.Pages is null)
        {
            throw new PdfWordReadException("invalid_word_document", null);
        }

        foreach (var page in document.Pages)
        {
            if (page is null || page.PageNumber < 1 || page.Words is null)
            {
                throw new PdfWordReadException("invalid_word_document", page is null ? null : $"page {page.PageNumber}");
            }

            foreach (var word in page.Words)
            {
                if (word is null || word.Text is null)
                {
                    throw new PdfWordReadException("invalid_word_document", $"page {page.PageNumber}");
                }
            }
        }

        return document;
    }

    public static void WriteToFile(string path, WordDocument document, bool indented = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(document);

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = Serialize(document, indented);
        File.WriteAllText(path, json);
    }

    public static WordDocument ReadFromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var json = File.ReadAllText(path);
        return Deserialize(json);
    }
}
