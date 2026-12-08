using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Exceptions;

namespace TrueTally.Importers;

public sealed record ColumnXCluster(
    double MinX,
    double MaxX,
    int CellCount);

public sealed record HeaderWordInfo(
    int PageNumber,
    string Text,
    double Left,
    double Right);

public sealed record PdfProbeReport(
    bool IsEncrypted,
    string EncryptionMethod,
    bool OpenedWithoutPassword,
    int PageCount,
    IReadOnlyList<int> WordsPerPage,
    IReadOnlyList<ColumnXCluster> ColumnXClusters,
    IReadOnlyList<HeaderWordInfo> HeaderWords)
{
    public string FormatReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Encrypted: {(IsEncrypted ? "yes" : "no")}");
        sb.AppendLine($"EncryptionMethod: {EncryptionMethod}");
        sb.AppendLine($"OpenedWithoutPassword: {(OpenedWithoutPassword ? "yes" : "no")}");
        sb.AppendLine($"Pages: {PageCount.ToString(CultureInfo.InvariantCulture)}");

        if (WordsPerPage.Count == 0)
        {
            sb.AppendLine("WordsPerPage: none");
        }
        else
        {
            var perPage = WordsPerPage.Select((count, idx) =>
                $"p{idx + 1}={count.ToString(CultureInfo.InvariantCulture)}");
            sb.AppendLine($"WordsPerPage: {string.Join(", ", perPage)}");
        }

        if (ColumnXClusters.Count == 0)
        {
            sb.AppendLine("ColumnXClusters: none");
        }
        else
        {
            sb.AppendLine("ColumnXClusters:");
            foreach (var cluster in ColumnXClusters)
            {
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "  x=[{0:0.##}..{1:0.##}] ({2} cells)",
                    cluster.MinX,
                    cluster.MaxX,
                    cluster.CellCount));
            }
        }

        if (HeaderWords.Count == 0)
        {
            sb.AppendLine("HeaderWords: none");
        }
        else
        {
            sb.AppendLine("HeaderWords:");
            foreach (var group in HeaderWords.GroupBy(static h => h.PageNumber))
            {
                var items = group.Select(static h => string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} [{1:0.##}..{2:0.##}]",
                    h.Text,
                    h.Left,
                    h.Right));
                sb.AppendLine($"  p{group.Key.ToString(CultureInfo.InvariantCulture)}: {string.Join(" | ", items)}");
            }
        }

        return sb.ToString();
    }
}

/// <summary>
/// Inspects PDF structure (encryption, text layer, column clusters, header words) without asking for passwords
/// or emitting transaction row values (runbooks §13.1).
/// </summary>
public static partial class PdfProbeAnalyzer
{
    private static readonly HashSet<string> KnownHeaderKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "date",
        "tran",
        "txn",
        "value",
        "post",
        "posting",
        "transaction",
        "reference",
        "ref",
        "chq",
        "cheque",
        "particulars",
        "description",
        "narration",
        "details",
        "debit",
        "withdrawal",
        "withdrawals",
        "dr",
        "credit",
        "deposit",
        "deposits",
        "cr",
        "balance",
        "bal",
        "init",
        "br",
        "branch",
        "remarks",
        "amount",
        "amt",
        "mode",
        "channel",
        "no",
    };

    public static PdfProbeReport AnalyzeFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var bytes = File.ReadAllBytes(filePath);
        return Analyze(bytes);
    }

    public static PdfProbeReport Analyze(byte[] pdfBytes)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);

        var rawEncryption = DetectRawEncryptionMethod(pdfBytes);

        try
        {
            using var document = PdfDocument.Open(pdfBytes, new ParsingOptions { UseLenientParsing = true });

            var isEncrypted = document.IsEncrypted || rawEncryption is not null;
            var encryptionMethod = !isEncrypted
                ? "none"
                : rawEncryption ?? "encrypted (unknown algorithm)";
            var wordsPerPage = new List<int>(document.NumberOfPages);
            var allTableCells = new List<(double Left, double Right, double PageWidth)>();
            var headerWords = new List<HeaderWordInfo>();
            var seenHeaderSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var page in document.GetPages())
            {
                var words = page.GetWords().ToList();
                wordsPerPage.Add(words.Count);

                if (words.Count == 0)
                {
                    continue;
                }

                var rows = GroupIntoRows(words);
                var pageCells = new List<(double Left, double Right, double PageWidth)>();
                int? firstHeaderRowIndex = null;

                for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
                {
                    var row = rows[rowIndex];
                    if (TryExtractSafeHeaderWords(page.Number, row, out var rowHeaders))
                    {
                        firstHeaderRowIndex ??= rowIndex;
                        var signature = string.Join("|", rowHeaders.Select(static h => h.Text));
                        if (seenHeaderSignatures.Add(signature))
                        {
                            headerWords.AddRange(rowHeaders);
                        }
                    }

                    if (firstHeaderRowIndex is null || rowIndex >= firstHeaderRowIndex.Value)
                    {
                        var cells = MergeRowIntoCells(row);
                        foreach (var cell in cells)
                        {
                            pageCells.Add((cell.Left, cell.Right, page.Width));
                        }
                    }
                }

                // If a header row appeared partway down the page, discard cells collected above it.
                if (firstHeaderRowIndex is { } headerIdx && headerIdx > 0)
                {
                    pageCells.Clear();
                    for (var rowIndex = headerIdx; rowIndex < rows.Count; rowIndex++)
                    {
                        foreach (var cell in MergeRowIntoCells(rows[rowIndex]))
                        {
                            pageCells.Add((cell.Left, cell.Right, page.Width));
                        }
                    }
                }

                allTableCells.AddRange(pageCells);
            }

            var clusters = BuildColumnXClusters(allTableCells);

            return new PdfProbeReport(
                IsEncrypted: isEncrypted,
                EncryptionMethod: encryptionMethod,
                OpenedWithoutPassword: true,
                PageCount: document.NumberOfPages,
                WordsPerPage: wordsPerPage,
                ColumnXClusters: clusters,
                HeaderWords: headerWords);
        }
        catch (PdfDocumentEncryptedException)
        {
            return new PdfProbeReport(
                IsEncrypted: true,
                EncryptionMethod: rawEncryption ?? "encrypted (unknown algorithm)",
                OpenedWithoutPassword: false,
                PageCount: 0,
                WordsPerPage: [],
                ColumnXClusters: [],
                HeaderWords: []);
        }
    }

    private static string? DetectRawEncryptionMethod(byte[] pdfBytes)
    {
        // PDF encryption dictionaries are unencrypted per ISO 32000-1; inspect the /Encrypt object safely.
        var ascii = Encoding.Latin1.GetString(pdfBytes);
        if (!ascii.Contains("/Encrypt", StringComparison.Ordinal))
        {
            return null;
        }

        var scope = ascii;
        var encryptRefMatch = Regex.Match(ascii, @"/Encrypt\s+(\d+)\s+(\d+)\s+R\b", RegexOptions.CultureInvariant);
        if (encryptRefMatch.Success)
        {
            var objHeaderPattern = $@"\b{encryptRefMatch.Groups[1].Value}\s+{encryptRefMatch.Groups[2].Value}\s+obj\b([\s\S]*?)\bendobj\b";
            var objMatch = Regex.Match(ascii, objHeaderPattern, RegexOptions.CultureInvariant);
            if (objMatch.Success)
            {
                scope = objMatch.Groups[1].Value;
            }
        }

        if (scope.Contains("/AESV3", StringComparison.Ordinal)
            || Regex.IsMatch(scope, @"/V\s+5\b", RegexOptions.CultureInvariant))
        {
            return "AES-256";
        }

        if (scope.Contains("/AESV2", StringComparison.Ordinal))
        {
            return "AES-128";
        }

        var lengthMatch = Regex.Match(scope, @"/Length\s+(\d+)", RegexOptions.CultureInvariant);
        var keyBits = lengthMatch.Success ? lengthMatch.Groups[1].Value : null;

        if (Regex.IsMatch(scope, @"/V\s+4\b", RegexOptions.CultureInvariant))
        {
            return keyBits is not null ? $"RC4-{keyBits}" : "RC4-128";
        }

        if (Regex.IsMatch(scope, @"/V\s+[23]\b", RegexOptions.CultureInvariant))
        {
            return keyBits is not null ? $"RC4-{keyBits}" : "RC4-128";
        }

        if (Regex.IsMatch(scope, @"/V\s+1\b", RegexOptions.CultureInvariant))
        {
            return "RC4-40";
        }

        return "encrypted (unknown algorithm)";
    }

    private static List<List<Word>> GroupIntoRows(IReadOnlyList<Word> words)
    {
        var ordered = words
            .OrderByDescending(static w => w.BoundingBox.Bottom)
            .ThenBy(static w => w.BoundingBox.Left)
            .ToList();

        var rows = new List<List<Word>>();
        var rowBaselines = new List<double>();

        foreach (var word in ordered)
        {
            var y = (word.BoundingBox.Bottom + word.BoundingBox.Top) / 2.0;
            var height = Math.Max(4.0, word.BoundingBox.Height);
            var tolerance = Math.Max(3.0, height * 0.5);

            var placed = false;
            for (var i = 0; i < rows.Count; i++)
            {
                if (Math.Abs(y - rowBaselines[i]) <= tolerance)
                {
                    rows[i].Add(word);
                    placed = true;
                    break;
                }
            }

            if (!placed)
            {
                rows.Add([word]);
                rowBaselines.Add(y);
            }
        }

        foreach (var row in rows)
        {
            row.Sort(static (a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
        }

        return rows;
    }

    private sealed record CellSpan(double Left, double Right);

    private static List<CellSpan> MergeRowIntoCells(IReadOnlyList<Word> row)
    {
        var cells = new List<CellSpan>();
        if (row.Count == 0)
        {
            return cells;
        }

        var currentLeft = row[0].BoundingBox.Left;
        var currentRight = row[0].BoundingBox.Right;
        var currentHeight = Math.Max(4.0, row[0].BoundingBox.Height);

        for (var i = 1; i < row.Count; i++)
        {
            var word = row[i];
            var gap = word.BoundingBox.Left - currentRight;
            var maxIntraCellGap = Math.Max(3.5, currentHeight * 0.55);

            if (gap <= maxIntraCellGap)
            {
                currentRight = Math.Max(currentRight, word.BoundingBox.Right);
                currentHeight = Math.Max(currentHeight, word.BoundingBox.Height);
            }
            else
            {
                cells.Add(new CellSpan(currentLeft, currentRight));
                currentLeft = word.BoundingBox.Left;
                currentRight = word.BoundingBox.Right;
                currentHeight = Math.Max(4.0, word.BoundingBox.Height);
            }
        }

        cells.Add(new CellSpan(currentLeft, currentRight));
        return cells;
    }

    private static List<ColumnXCluster> BuildColumnXClusters(
        IReadOnlyList<(double Left, double Right, double PageWidth)> cells)
    {
        // Exclude full-width banner lines (>55% of page width) so they don't bridge all table columns together.
        var narrowCells = cells
            .Where(static c => c.PageWidth <= 0 || (c.Right - c.Left) <= c.PageWidth * 0.55)
            .OrderBy(static c => c.Left)
            .ThenBy(static c => c.Right)
            .ToList();

        if (narrowCells.Count == 0)
        {
            return [];
        }

        var clusters = new List<(double MinX, double MaxX, int Count)>();

        foreach (var cell in narrowCells)
        {
            var merged = false;
            for (var i = 0; i < clusters.Count; i++)
            {
                var c = clusters[i];
                var overlaps = cell.Left <= c.MaxX && cell.Right >= c.MinX;
                if (overlaps)
                {
                    clusters[i] = (
                        Math.Min(c.MinX, cell.Left),
                        Math.Max(c.MaxX, cell.Right),
                        c.Count + 1);
                    merged = true;
                    break;
                }
            }

            if (!merged)
            {
                clusters.Add((cell.Left, cell.Right, 1));
            }
        }

        // Keep clusters supported by at least 2 rows when multi-row cells exist, so one-off page labels are ignored.
        var multiRowClusters = clusters.Where(static c => c.Count >= 2).ToList();
        var selected = multiRowClusters.Count > 0 ? multiRowClusters : clusters;

        return selected
            .OrderBy(static c => c.MinX)
            .Select(static c => new ColumnXCluster(Math.Round(c.MinX, 1), Math.Round(c.MaxX, 1), c.Count))
            .ToList();
    }

    private static bool TryExtractSafeHeaderWords(
        int pageNumber,
        IReadOnlyList<Word> row,
        out List<HeaderWordInfo> headerWords)
    {
        headerWords = [];
        if (row.Count < 3)
        {
            return false;
        }

        // Reject any row containing numeric values or '@' (typical of transaction rows or account-holder lines).
        foreach (var word in row)
        {
            if (ContainsDigitOrAt(word.Text))
            {
                return false;
            }
        }

        var matchedKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var word in row)
        {
            foreach (var part in SplitHeaderSubtokens(word.Text))
            {
                if (KnownHeaderKeywords.Contains(part))
                {
                    matchedKeywords.Add(part);
                }
            }
        }

        if (matchedKeywords.Count < 3)
        {
            return false;
        }

        foreach (var word in row)
        {
            var cleaned = word.Text.Trim();
            if (!string.IsNullOrEmpty(cleaned) && !ContainsDigitOrAt(cleaned))
            {
                headerWords.Add(new HeaderWordInfo(
                    PageNumber: pageNumber,
                    Text: cleaned,
                    Left: Math.Round(word.BoundingBox.Left, 1),
                    Right: Math.Round(word.BoundingBox.Right, 1)));
            }
        }

        return headerWords.Count >= 3;
    }

    private static bool ContainsDigitOrAt(string text)
    {
        foreach (var ch in text)
        {
            if (char.IsAsciiDigit(ch) || ch == '@')
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> SplitHeaderSubtokens(string raw)
    {
        return HeaderTokenSplitRegex()
            .Split(raw)
            .Where(static s => !string.IsNullOrEmpty(s));
    }

    [GeneratedRegex(@"[^A-Za-z]+", RegexOptions.CultureInvariant)]
    private static partial Regex HeaderTokenSplitRegex();
}
