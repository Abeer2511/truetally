using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace TrueTally.Importers;

internal static partial class IndmoneyWorkbookHelpers
{
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd",
        "dd-MM-yyyy",
        "dd/MM/yyyy",
        "MM/dd/yyyy",
        "dd MMM yyyy",
        "d MMM yyyy",
        "dd-MMM-yyyy",
        "d-MMM-yyyy",
        "MMM dd, yyyy",
    ];

    public static XLWorkbook OpenWorkbook(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
        {
            throw new StatementParseException("invalid_xlsx", "invalid_xlsx", "workbook");
        }

        // Encrypted Office documents are CFB/OLE2 containers rather than ZIP packages (D-042).
        if (bytes.Length >= 8
            && bytes[0] == 0xD0 && bytes[1] == 0xCF && bytes[2] == 0x11 && bytes[3] == 0xE0
            && bytes[4] == 0xA1 && bytes[5] == 0xB1 && bytes[6] == 0x1A && bytes[7] == 0xE1)
        {
            throw new StatementParseException("password_protected", "password_protected", "workbook");
        }

        try
        {
            var ms = new MemoryStream(bytes, writable: false);
            return new XLWorkbook(ms);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase))
            {
                throw new StatementParseException("password_protected", "password_protected", "workbook");
            }

            throw new StatementParseException("invalid_xlsx", "invalid_xlsx", "workbook");
        }
    }

    public static string ReadTrimmedText(IXLCell cell)
    {
        var raw = cell.GetFormattedString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            raw = cell.Value.ToString();
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var replaced = raw.Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\n', ' ')
            .Replace('\r', ' ');
        return WhitespaceRegex().Replace(replaced, " ").Trim();
    }

    public static bool TryReadDate(IXLCell cell, out DateOnly date)
    {
        date = default;
        if (cell.IsEmpty())
        {
            return false;
        }

        if (cell.Value.IsDateTime)
        {
            date = DateOnly.FromDateTime(cell.Value.GetDateTime());
            return true;
        }

        if (cell.Value.IsNumber)
        {
            var serial = cell.Value.GetNumber();
            if (serial is > 20000 and < 100000)
            {
                date = DateOnly.FromDateTime(DateTime.FromOADate(serial));
                return true;
            }
        }

        var text = ReadTrimmedText(cell);
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (DateOnly.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }

        return DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    public static bool TryReadDecimal(IXLCell cell, out decimal? value)
    {
        value = null;
        if (cell.IsEmpty())
        {
            return true;
        }

        if (cell.Value.IsNumber)
        {
            var number = cell.Value.GetNumber();
            if (double.IsNaN(number) || double.IsInfinity(number))
            {
                return false;
            }

            // Format via G15 first so IEEE-754 artefacts like 534.44999999999902 collapse cleanly.
            var formatted = number.ToString("G15", CultureInfo.InvariantCulture);
            if (decimal.TryParse(formatted, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsedFromDouble))
            {
                value = parsedFromDouble;
                return true;
            }

            value = Convert.ToDecimal(number, CultureInfo.InvariantCulture);
            return true;
        }

        var text = ReadTrimmedText(cell);
        if (string.IsNullOrEmpty(text) || text == "-" || text == "—")
        {
            return true;
        }

        text = text.Replace("$", string.Empty, StringComparison.Ordinal)
            .Replace("₹", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal)
            .Trim();

        if (decimal.TryParse(text, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    public static int? FindHeaderRow(IXLWorksheet sheet, string firstColumnHeader, int maxScanRows = 40)
    {
        var lastRow = Math.Min(sheet.LastRowUsed()?.RowNumber() ?? 0, maxScanRows);
        for (var r = 1; r <= lastRow; r++)
        {
            var firstCell = ReadTrimmedText(sheet.Cell(r, 1));
            if (string.Equals(firstCell, firstColumnHeader, StringComparison.OrdinalIgnoreCase))
            {
                return r;
            }
        }

        return null;
    }

    public static Dictionary<string, int> ReadHeaderColumnMap(IXLWorksheet sheet, int headerRow)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lastCol = sheet.Row(headerRow).LastCellUsed()?.Address.ColumnNumber ?? 0;
        for (var c = 1; c <= lastCol; c++)
        {
            var header = ReadTrimmedText(sheet.Cell(headerRow, c));
            if (!string.IsNullOrEmpty(header))
            {
                map.TryAdd(header, c);
            }
        }

        return map;
    }

    public static int FindRequiredColumn(Dictionary<string, int> map, string exactOrPrefix, bool prefixMatch = false)
    {
        if (TryFindColumn(map, exactOrPrefix, prefixMatch, out var col))
        {
            return col;
        }

        throw new StatementParseException("unknown_layout", "missing_column", $"header:{exactOrPrefix}");
    }

    public static bool TryFindColumn(
        Dictionary<string, int> map,
        string exactOrPrefix,
        bool prefixMatch,
        out int col)
    {
        if (map.TryGetValue(exactOrPrefix, out col))
        {
            return true;
        }

        if (prefixMatch)
        {
            foreach (var kvp in map)
            {
                if (kvp.Key.StartsWith(exactOrPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    col = kvp.Value;
                    return true;
                }
            }
        }

        col = 0;
        return false;
    }

    public static bool IsRowBlankOrDisclaimer(IXLWorksheet sheet, int rowNumber, int maxCol)
    {
        var first = ReadTrimmedText(sheet.Cell(rowNumber, 1));
        if (first.StartsWith("Disclaimer", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        for (var c = 1; c <= maxCol; c++)
        {
            if (!string.IsNullOrEmpty(ReadTrimmedText(sheet.Cell(rowNumber, c))))
            {
                return false;
            }
        }

        return true;
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();
}
