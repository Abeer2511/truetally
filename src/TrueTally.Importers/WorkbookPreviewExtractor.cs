using ClosedXML.Excel;

namespace TrueTally.Importers;

public sealed record WorkbookSheetPreview(int SheetNumber, string SheetName, IReadOnlyList<string> Lines);

/// <summary>
/// Renders bounded plain-text row previews from XLSX workbooks when an import fails verification.
/// </summary>
public static class WorkbookPreviewExtractor
{
    public static IReadOnlyList<WorkbookSheetPreview> ExtractPages(byte[] bytes, int maxRowsPerSheet = 200)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length < 4 || bytes[0] != (byte)'P' || bytes[1] != (byte)'K')
        {
            return [];
        }

        try
        {
            using var workbook = IndmoneyWorkbookHelpers.OpenWorkbook(bytes);
            var sheets = new List<WorkbookSheetPreview>(workbook.Worksheets.Count);
            var index = 1;
            foreach (var sheet in workbook.Worksheets)
            {
                var lines = ExtractSheetLines(sheet, maxRowsPerSheet);
                sheets.Add(new WorkbookSheetPreview(index++, sheet.Name, lines));
            }
            return sheets;
        }
        catch (StatementParseException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> ExtractSheetLines(IXLWorksheet sheet, int maxRows)
    {
        var used = sheet.RangeUsed();
        if (used is null)
        {
            return ["(Empty worksheet)"];
        }

        var firstRow = used.RangeAddress.FirstAddress.RowNumber;
        var lastRow = Math.Min(used.RangeAddress.LastAddress.RowNumber, firstRow + maxRows - 1);
        var firstCol = used.RangeAddress.FirstAddress.ColumnNumber;
        var lastCol = Math.Min(used.RangeAddress.LastAddress.ColumnNumber, firstCol + 24);

        var lines = new List<string> { $"[Sheet: {sheet.Name}]" };
        for (var row = firstRow; row <= lastRow; row++)
        {
            var cells = new List<string>();
            for (var col = firstCol; col <= lastCol; col++)
            {
                var text = IndmoneyWorkbookHelpers.ReadTrimmedText(sheet.Cell(row, col));
                if (!string.IsNullOrEmpty(text))
                {
                    cells.Add(text);
                }
            }

            if (cells.Count > 0)
            {
                lines.Add(string.Join(" | ", cells));
            }
        }

        if (used.RangeAddress.LastAddress.RowNumber > lastRow)
        {
            lines.Add($"... ({used.RangeAddress.LastAddress.RowNumber - lastRow} more rows omitted)");
        }

        return lines;
    }
}
