using System.Text;
using TrueTally.Importers;

namespace TrueTally.Llm;

public sealed record VisualPageText(int PageNumber, IReadOnlyList<string> Lines);

/// <summary>
/// Converts a PdfPig <see cref="WordDocument"/> into reading-order visual rows for text-only LLM extraction (D-038).
/// </summary>
public static class PdfVisualTextExtractor
{
    public static IReadOnlyList<VisualPageText> ExtractPages(
        WordDocument document,
        string? columnSeparator = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        var result = new List<VisualPageText>(document.Pages.Count);
        foreach (var page in document.Pages.OrderBy(static p => p.PageNumber))
        {
            var sorted = page.Words
                .Where(static w => !string.IsNullOrWhiteSpace(w.Text))
                .Select((box, idx) => (Idx: idx, Box: box, YMid: box.Y + box.Height / 2.0))
                .OrderByDescending(static w => w.YMid)
                .ThenBy(static w => w.Box.X)
                .ToList();

            var groups = new List<(double YSum, int Count, List<(WordBox Box, double YMid)> Words)>();
            foreach (var word in sorted)
            {
                var tolerance = Math.Max(2.5, word.Box.Height * 0.45);
                var placed = false;
                for (var i = groups.Count - 1; i >= 0; i--)
                {
                    var groupMean = groups[i].YSum / groups[i].Count;
                    if (Math.Abs(word.YMid - groupMean) <= tolerance)
                    {
                        groups[i].Words.Add((word.Box, word.YMid));
                        groups[i] = (groups[i].YSum + word.YMid, groups[i].Count + 1, groups[i].Words);
                        placed = true;
                        break;
                    }
                }

                if (!placed)
                {
                    groups.Add((word.YMid, 1, [(word.Box, word.YMid)]));
                }
            }

            var lines = new List<string>(groups.Count);
            foreach (var group in groups)
            {
                var ordered = group.Words
                    .OrderBy(static w => w.Box.X)
                    .Select(static w => (Word: w.Box, Text: w.Box.Text.Trim()))
                    .Where(static item => item.Text.Length > 0)
                    .ToList();
                if (ordered.Count == 0)
                {
                    continue;
                }

                var sb = new StringBuilder();
                for (var i = 0; i < ordered.Count; i++)
                {
                    if (i > 0)
                    {
                        var prev = ordered[i - 1].Word;
                        var curr = ordered[i].Word;
                        var gap = curr.X - (prev.X + prev.Width);
                        var maxHeight = Math.Max(prev.Height, curr.Height);
                        var separator = columnSeparator is not null && gap > Math.Max(10.0, maxHeight * 2.0)
                            ? columnSeparator
                            : " ";
                        sb.Append(separator);
                    }

                    sb.Append(ordered[i].Text);
                }

                var text = sb.ToString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    lines.Add(text);
                }
            }

            result.Add(new VisualPageText(page.PageNumber, lines));
        }

        return result;
    }

    public static string FormatDocumentPromptText(IReadOnlyList<VisualPageText> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var sb = new StringBuilder();
        foreach (var page in pages)
        {
            if (sb.Length > 0)
            {
                sb.AppendLine();
            }

            sb.Append("=== PAGE ").Append(page.PageNumber).AppendLine(" ===");
            foreach (var line in page.Lines)
            {
                sb.AppendLine(line);
            }
        }

        return sb.ToString();
    }

    public static int EstimateTokens(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        // Conservative 4-characters-per-token upper estimate for pre-flight budget enforcement (D-085).
        return (text.Length + 3) / 4;
    }
}
