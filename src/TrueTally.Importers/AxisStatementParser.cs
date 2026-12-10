using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Deterministic word-layout parser for Axis Bank savings statements (D-070, architecture §4.2, S3-03).
/// Columns: Tran Date (DD-MM-YYYY), Chq No, Particulars, Debit, Credit, Balance, Init. Br.
/// </summary>
public static partial class AxisStatementParser
{
    public const string ParserName = "axis_statement";
    public const string ParserVersion = "1.0.0";
    private const int MaxDescriptionLength = 400;

    private sealed record VisualWord(int WordIndex, WordBox Box, double YMid);

    private sealed class VisualLine(int pageNumber, double yMid, List<VisualWord> words)
    {
        public int PageNumber { get; } = pageNumber;
        public double YMid { get; } = yMid;
        public List<VisualWord> Words { get; } = words;
        public string Text => string.Join(' ', Words.Select(static w => w.Box.Text));
    }

    private sealed record ColumnLayout(
        (double MinX, double MaxX) Date,
        (double MinX, double MaxX)? ChqNo,
        double NarrationMinX,
        double NarrationMaxX,
        (double MinX, double MaxX) Debit,
        (double MinX, double MaxX) Credit,
        (double MinX, double MaxX) Balance);

    private sealed record RawAxisRow(
        int PageNumber,
        short RowOnPage,
        DateOnly PostingDate,
        string Description,
        string? ChqNumber,
        Money Debit,
        Money Credit,
        Money Balance);

    public static ParsedStatement Parse(WordDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.Pages.Count == 0 || document.Pages.All(static p => p.Words.Count == 0))
        {
            throw new StatementParseException("no_text_layer", location: "document");
        }

        string accountType = "SAVING ACCOUNT";
        string? maskedAccountNumber = null;
        string? maskedLast4 = null;
        DateOnly? periodStart = null;
        DateOnly? periodEnd = null;

        ColumnLayout? activeColumns = null;
        var hasTable = false;
        var tableActive = false;
        var openingFound = false;
        var openingBalance = Money.Zero;
        var closingFound = false;
        var closingBalance = Money.Zero;
        int? closingPage = null;
        var closingRowHint = 0;

        Money? expectedTotalDebit = null;
        Money? expectedTotalCredit = null;
        int? totalPage = null;
        var totalRowHint = 0;

        var rawRows = new List<RawAxisRow>();
        var pendingNarrationLines = new List<string>();

        foreach (var page in document.Pages.OrderBy(static p => p.PageNumber))
        {
            if (page.Words.Count == 0)
            {
                continue;
            }

            var lines = GroupPageLines(page);

            foreach (var line in lines)
            {
                if (!hasTable)
                {
                    if (line.Text.Contains("SALARY", StringComparison.OrdinalIgnoreCase))
                    {
                        accountType = "SALARY ACCOUNT";
                    }

                    if (maskedAccountNumber is null
                        && TryExtractAccountNumber(line, out var maskedFull, out var last4))
                    {
                        maskedAccountNumber = maskedFull;
                        maskedLast4 = last4;
                    }

                    if (periodStart is null
                        && TryExtractStatementPeriod(line.Text, out var pStart, out var pEnd))
                    {
                        periodStart = pStart;
                        periodEnd = pEnd;
                    }
                }

                if (TryDetectHeader(line, out var detectedColumns))
                {
                    hasTable = true;
                    activeColumns = detectedColumns;
                    tableActive = true;
                    pendingNarrationLines.Clear();
                    continue;
                }

                if (!tableActive || activeColumns is null || closingFound)
                {
                    continue;
                }

                if (TryParseOpeningBalance(line, activeColumns, out var openBal))
                {
                    openingFound = true;
                    openingBalance = openBal;
                    pendingNarrationLines.Clear();
                    continue;
                }

                if (TryParseTransactionTotal(line, activeColumns, out var totDebit, out var totCredit))
                {
                    expectedTotalDebit = totDebit;
                    expectedTotalCredit = totCredit;
                    totalPage = page.PageNumber;
                    totalRowHint = rawRows.Count(r => r.PageNumber == page.PageNumber) + 1;
                    pendingNarrationLines.Clear();
                    continue;
                }

                if (TryParseClosingBalance(line, activeColumns, out var closeBal))
                {
                    closingFound = true;
                    closingBalance = closeBal;
                    closingPage = page.PageNumber;
                    closingRowHint = rawRows.Count(r => r.PageNumber == page.PageNumber) + 1;
                    tableActive = false;
                    pendingNarrationLines.Clear();
                    continue;
                }

                if (TryFindDateInColumn(line, activeColumns.Date, out var rowDate, out var dateWord))
                {
                    var rowOnPage = (short)(rawRows.Count(r => r.PageNumber == page.PageNumber) + 1);
                    var location = $"page {page.PageNumber}, row {rowOnPage}";

                    var balanceWord = FindWordInColumn(line.Words, activeColumns.Balance, requireMoney: true);
                    if (balanceWord is null || !TryParseMoney(balanceWord.Box.Text, out var rowBalance))
                    {
                        throw new StatementParseException("invalid_amount", check: "row_balance", location: location);
                    }

                    var debitWord = FindWordInColumn(line.Words, activeColumns.Debit, requireMoney: true);
                    var creditWord = FindWordInColumn(line.Words, activeColumns.Credit, requireMoney: true);

                    var debit = debitWord is not null && TryParseMoney(debitWord.Box.Text, out var dVal) ? dVal : Money.Zero;
                    var credit = creditWord is not null && TryParseMoney(creditWord.Box.Text, out var cVal) ? cVal : Money.Zero;

                    var validCredit = credit.IsPositive && debit.IsZero;
                    var validDebit = debit.IsPositive && credit.IsZero;
                    if (!validCredit && !validDebit)
                    {
                        throw new StatementParseException("invalid_row", check: "row_amount", location: location);
                    }

                    var ownNarrationWords = line.Words
                        .Where(w => w != dateWord && IsInsideNarrationBand(w.Box, activeColumns))
                        .OrderBy(static w => w.Box.X)
                        .Select(static w => w.Box.Text)
                        .ToList();

                    if (ownNarrationWords.Count > 0)
                    {
                        pendingNarrationLines.Add(string.Join(' ', ownNarrationWords));
                    }

                    var chqWord = activeColumns.ChqNo is { } chqBounds
                        ? FindWordInColumn(line.Words, chqBounds, requireMoney: false)
                        : null;

                    var description = JoinAndNormalizeDescription(pendingNarrationLines);
                    pendingNarrationLines.Clear();

                    rawRows.Add(new RawAxisRow(
                        PageNumber: page.PageNumber,
                        RowOnPage: rowOnPage,
                        PostingDate: rowDate,
                        Description: description,
                        ChqNumber: chqWord?.Box.Text,
                        Debit: debit,
                        Credit: credit,
                        Balance: rowBalance));
                    continue;
                }

                // Continuation lines in Axis Particulars appear above the Tran Date row.
                // Skip wrapped header words (e.g. "Br" under "Init.") before OPENING BALANCE.
                if (!openingFound && IsWrappedHeaderFragment(line))
                {
                    continue;
                }

                if (!HasAnyMoneyInAmountColumns(line.Words, activeColumns))
                {
                    var fragWords = line.Words
                        .Where(w => IsInsideNarrationBand(w.Box, activeColumns))
                        .OrderBy(static w => w.Box.X)
                        .Select(static w => w.Box.Text)
                        .ToList();

                    if (fragWords.Count > 0)
                    {
                        pendingNarrationLines.Add(string.Join(' ', fragWords));
                    }
                }
            }
        }

        if (!hasTable)
        {
            throw new StatementParseException("no_statement_table", location: "document");
        }

        if (!openingFound)
        {
            var firstLoc = rawRows.Count > 0
                ? $"page {rawRows[0].PageNumber}, row 1"
                : "document";
            throw new StatementParseException("missing_opening_balance", check: "opening_balance", location: firstLoc);
        }

        if (!closingFound)
        {
            var lastRow = rawRows.LastOrDefault();
            var lastLoc = lastRow is not null
                ? $"page {lastRow.PageNumber}, row {lastRow.RowOnPage}"
                : "document";
            throw new StatementParseException("missing_closing_balance", check: "closing_balance", location: lastLoc);
        }

        var running = openingBalance;
        var totalDebit = Money.Zero;
        var totalCredit = Money.Zero;
        var occurrenceCounts = new Dictionary<(DateOnly Date, decimal Amount, string Direction, string Reference), byte>();
        var parsedLines = new List<ParsedStatementLine>(rawRows.Count);

        for (var i = 0; i < rawRows.Count; i++)
        {
            var raw = rawRows[i];
            var location = $"page {raw.PageNumber}, row {raw.RowOnPage}";

            var expected = running + raw.Credit - raw.Debit;
            if (raw.Balance != expected)
            {
                throw new StatementParseException(
                    "balance_check_failed",
                    check: "running_balance",
                    location: location,
                    expected: expected.ToApiString(),
                    found: raw.Balance.ToApiString());
            }

            running = expected;
            totalDebit += raw.Debit;
            totalCredit += raw.Credit;

            var split = AxisNarrationSplitter.Split(raw.Description, raw.ChqNumber);
            var direction = raw.Credit.IsPositive ? LineDirections.Credit : LineDirections.Debit;
            var amount = raw.Credit.IsPositive ? raw.Credit : raw.Debit;

            var normalizedRef = (split.Reference ?? string.Empty).Trim().ToUpperInvariant();
            var occKey = (raw.PostingDate, amount.Amount, direction, normalizedRef);
            var nextOcc = occurrenceCounts.TryGetValue(occKey, out var prevOcc)
                ? (byte)Math.Min(byte.MaxValue, prevOcc + 1)
                : (byte)1;
            occurrenceCounts[occKey] = nextOcc;

            parsedLines.Add(new ParsedStatementLine(
                SectionIndex: 0,
                LineIndex: i,
                PostingDate: raw.PostingDate,
                ValueDate: null,
                Amount: amount,
                Direction: direction,
                RunningBalance: raw.Balance,
                Reference: split.Reference,
                Occurrence: nextOcc,
                Description: raw.Description,
                Channel: split.Channel,
                UpiKind: split.UpiKind,
                CounterpartyName: split.CounterpartyName,
                CounterpartyVpa: split.CounterpartyVpa,
                CounterpartyBank: split.CounterpartyBank,
                Page: (short)raw.PageNumber,
                RowOnPage: raw.RowOnPage));
        }

        var totalLoc = totalPage is int tp
            ? $"page {tp}, row {Math.Max(1, totalRowHint)}"
            : "document";

        if (expectedTotalDebit is { } expDebit && totalDebit != expDebit)
        {
            throw new StatementParseException(
                "balance_check_failed",
                check: "transaction_totals",
                location: totalLoc,
                expected: totalDebit.ToApiString(),
                found: expDebit.ToApiString());
        }

        if (expectedTotalCredit is { } expCredit && totalCredit != expCredit)
        {
            throw new StatementParseException(
                "balance_check_failed",
                check: "transaction_totals",
                location: totalLoc,
                expected: totalCredit.ToApiString(),
                found: expCredit.ToApiString());
        }

        if (running != closingBalance)
        {
            var closeLoc = closingPage is int cp
                ? $"page {cp}, row {Math.Max(1, closingRowHint)}"
                : "document";

            throw new StatementParseException(
                "balance_check_failed",
                check: "opening_closing",
                location: closeLoc,
                expected: running.ToApiString(),
                found: closingBalance.ToApiString());
        }

        var effectiveStart = periodStart
            ?? (parsedLines.Count > 0 ? parsedLines[0].PostingDate : DateOnly.MinValue);
        var effectiveEnd = periodEnd
            ?? (parsedLines.Count > 0 ? parsedLines[^1].PostingDate : effectiveStart);

        var section = new ParsedStatementSection(
            SectionIndex: 0,
            AccountType: accountType,
            IsLiabilityAccount: false,
            MaskedAccountNumber: maskedAccountNumber,
            MaskedLast4: maskedLast4,
            PeriodStart: effectiveStart,
            PeriodEnd: effectiveEnd,
            OpeningBalance: openingBalance,
            ClosingBalance: closingBalance,
            HasTransactionTable: true,
            Lines: parsedLines);

        return new ParsedStatement(
            DocType: DocTypes.AxisStatement,
            ParserName: ParserName,
            ParserVersion: ParserVersion,
            PageCount: document.Pages.Count,
            Sections: [section]);
    }

    private static List<VisualLine> GroupPageLines(WordPage page)
    {
        var sorted = page.Words
            .Select((box, idx) => new VisualWord(idx, box, box.Y + box.Height / 2.0))
            .OrderByDescending(static w => w.YMid)
            .ThenBy(static w => w.Box.X)
            .ToList();

        var groups = new List<(double YSum, int Count, List<VisualWord> Words)>();
        foreach (var word in sorted)
        {
            var tolerance = Math.Max(2.5, word.Box.Height * 0.45);
            var placed = false;

            for (var i = groups.Count - 1; i >= 0; i--)
            {
                var baseline = groups[i].YSum / groups[i].Count;
                if (Math.Abs(word.YMid - baseline) <= tolerance)
                {
                    groups[i].Words.Add(word);
                    groups[i] = (groups[i].YSum + word.YMid, groups[i].Count + 1, groups[i].Words);
                    placed = true;
                    break;
                }

                if (baseline - word.YMid > 12.0)
                {
                    break;
                }
            }

            if (!placed)
            {
                groups.Add((word.YMid, 1, [word]));
            }
        }

        var lines = new List<VisualLine>(groups.Count);
        foreach (var g in groups)
        {
            g.Words.Sort(static (a, b) => a.Box.X.CompareTo(b.Box.X));
            lines.Add(new VisualLine(page.PageNumber, g.YSum / g.Count, g.Words));
        }

        return lines;
    }

    private static bool TryDetectHeader(VisualLine line, out ColumnLayout columns)
    {
        columns = null!;
        if (line.Words.Count < 5)
        {
            return false;
        }

        VisualWord? tranWord = null;
        VisualWord? dateWord = null;
        VisualWord? chqWord = null;
        VisualWord? noWord = null;
        VisualWord? particularsWord = null;
        VisualWord? debitWord = null;
        VisualWord? creditWord = null;
        VisualWord? balanceWord = null;
        VisualWord? initWord = null;

        foreach (var w in line.Words)
        {
            var token = TrimEdgePunctuation(w.Box.Text);
            if (token.Equals("Tran", StringComparison.OrdinalIgnoreCase) && tranWord is null)
            {
                tranWord = w;
            }
            else if (token.Equals("Date", StringComparison.OrdinalIgnoreCase) && dateWord is null)
            {
                dateWord = w;
            }
            else if (token.Equals("Chq", StringComparison.OrdinalIgnoreCase) && chqWord is null)
            {
                chqWord = w;
            }
            else if (token.Equals("No", StringComparison.OrdinalIgnoreCase) && noWord is null)
            {
                noWord = w;
            }
            else if (token.Equals("Particulars", StringComparison.OrdinalIgnoreCase) && particularsWord is null)
            {
                particularsWord = w;
            }
            else if (token.Equals("Debit", StringComparison.OrdinalIgnoreCase) && debitWord is null)
            {
                debitWord = w;
            }
            else if (token.Equals("Credit", StringComparison.OrdinalIgnoreCase) && creditWord is null)
            {
                creditWord = w;
            }
            else if (token.Equals("Balance", StringComparison.OrdinalIgnoreCase) && balanceWord is null)
            {
                balanceWord = w;
            }
            else if (token.Equals("Init", StringComparison.OrdinalIgnoreCase) && initWord is null)
            {
                initWord = w;
            }
        }

        if (dateWord is null || particularsWord is null || debitWord is null || creditWord is null || balanceWord is null)
        {
            return false;
        }

        var dateStart = tranWord?.Box.X ?? dateWord.Box.X;
        var dateEnd = Math.Max(dateWord.Box.X + dateWord.Box.Width + 10.0, dateStart + 48.0);
        if (chqWord is not null)
        {
            dateEnd = Math.Min(dateEnd, chqWord.Box.X - 2.0);
        }

        var dateBounds = (dateStart - 10.0, dateEnd);

        (double MinX, double MaxX)? chqBounds = null;
        double narrationMinX;
        if (chqWord is not null)
        {
            var chqEnd = (noWord is not null ? noWord.Box.X + noWord.Box.Width : chqWord.Box.X + chqWord.Box.Width) + 2.0;
            chqBounds = (chqWord.Box.X - 6.0, chqEnd);
            narrationMinX = chqEnd + 1.0;
        }
        else
        {
            narrationMinX = dateBounds.Item2 + 1.0;
        }

        // Disjoint numeric column bounds computed from header midpoints (Debit -> Credit -> Balance).
        var ordered = new (string Kind, VisualWord Word)[]
        {
            ("debit", debitWord),
            ("credit", creditWord),
            ("balance", balanceWord),
        }
        .OrderBy(static item => item.Word.Box.X)
        .ToArray();

        const double outerLeftPadding = 24.0;
        const double outerRightPadding = 36.0;
        var numericBounds = new Dictionary<string, (double MinX, double MaxX)>(3, StringComparer.Ordinal);

        for (var i = 0; i < ordered.Length; i++)
        {
            var currentWord = ordered[i].Word;
            var minX = i == 0
                ? currentWord.Box.X - outerLeftPadding
                : ((ordered[i - 1].Word.Box.X + ordered[i - 1].Word.Box.Width + currentWord.Box.X) / 2.0) + 0.01;

            double maxX;
            if (i < ordered.Length - 1)
            {
                var nextWord = ordered[i + 1].Word;
                maxX = ((currentWord.Box.X + currentWord.Box.Width + nextWord.Box.X) / 2.0) - 0.01;
            }
            else
            {
                maxX = currentWord.Box.X + currentWord.Box.Width + outerRightPadding;
                if (initWord is not null)
                {
                    maxX = Math.Min(maxX, initWord.Box.X - 2.0);
                }
            }

            numericBounds[ordered[i].Kind] = (minX, maxX);
        }

        var narrationMaxX = numericBounds["debit"].MinX - 0.01;

        columns = new ColumnLayout(
            Date: dateBounds,
            ChqNo: chqBounds,
            NarrationMinX: narrationMinX,
            NarrationMaxX: narrationMaxX,
            Debit: numericBounds["debit"],
            Credit: numericBounds["credit"],
            Balance: numericBounds["balance"]);
        return true;
    }

    private static bool TryExtractAccountNumber(
        VisualLine line,
        out string maskedFull,
        out string last4)
    {
        maskedFull = string.Empty;
        last4 = string.Empty;

        var text = line.Text;
        if (!text.Contains("Account", StringComparison.OrdinalIgnoreCase)
            || !text.Contains("No", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var match = AccountNumberRegex().Match(text);
        if (!match.Success)
        {
            return false;
        }

        var raw = match.Groups[1].Value.Trim();
        if (raw.Length < 4 || !raw[^4..].All(char.IsAsciiDigit))
        {
            return false;
        }

        last4 = raw[^4..];
        maskedFull = new string('X', Math.Max(0, raw.Length - 4)) + last4;
        return true;
    }

    private static bool TryExtractStatementPeriod(
        string text,
        out DateOnly start,
        out DateOnly end)
    {
        start = default;
        end = default;

        var match = PeriodRangeRegex().Match(text);
        if (!match.Success)
        {
            return false;
        }

        return TryParseDate(match.Groups[1].Value, out start)
            && TryParseDate(match.Groups[2].Value, out end);
    }

    private static bool TryParseOpeningBalance(
        VisualLine line,
        ColumnLayout columns,
        out Money amount)
    {
        amount = Money.Zero;
        var text = line.Text;
        if (!text.Contains("OPENING", StringComparison.OrdinalIgnoreCase)
            || !text.Contains("BALANCE", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var inBal = FindWordInColumn(line.Words, columns.Balance, requireMoney: true);
        if (inBal is not null && TryParseMoney(inBal.Box.Text, out amount))
        {
            return true;
        }

        return TryFindLastDecimalMoney(line.Words, out amount);
    }

    private static bool TryParseTransactionTotal(
        VisualLine line,
        ColumnLayout columns,
        out Money? totalDebit,
        out Money? totalCredit)
    {
        totalDebit = null;
        totalCredit = null;
        var text = line.Text;
        if (!text.Contains("TRANSACTION", StringComparison.OrdinalIgnoreCase)
            || !text.Contains("TOTAL", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var debitWord = FindWordInColumn(line.Words, columns.Debit, requireMoney: true);
        if (debitWord is not null && TryParseMoney(debitWord.Box.Text, out var dVal))
        {
            totalDebit = dVal;
        }

        var creditWord = FindWordInColumn(line.Words, columns.Credit, requireMoney: true);
        if (creditWord is not null && TryParseMoney(creditWord.Box.Text, out var cVal))
        {
            totalCredit = cVal;
        }

        return true;
    }

    private static bool TryParseClosingBalance(
        VisualLine line,
        ColumnLayout columns,
        out Money amount)
    {
        amount = Money.Zero;
        var text = line.Text;
        if (!text.Contains("CLOSING", StringComparison.OrdinalIgnoreCase)
            || !text.Contains("BALANCE", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var inBal = FindWordInColumn(line.Words, columns.Balance, requireMoney: true);
        if (inBal is not null && TryParseMoney(inBal.Box.Text, out amount))
        {
            return true;
        }

        return TryFindLastDecimalMoney(line.Words, out amount);
    }

    private static bool IsWrappedHeaderFragment(VisualLine line) =>
        line.Words.Count == 1
        && TrimEdgePunctuation(line.Words[0].Box.Text).Equals("Br", StringComparison.OrdinalIgnoreCase);

    private static bool TryFindDateInColumn(
        VisualLine line,
        (double MinX, double MaxX) dateBounds,
        out DateOnly date,
        out VisualWord dateWord)
    {
        foreach (var word in line.Words)
        {
            if (!OverlapsColumn(word.Box, dateBounds))
            {
                continue;
            }

            if (TryParseDate(word.Box.Text, out date))
            {
                dateWord = word;
                return true;
            }
        }

        date = default;
        dateWord = null!;
        return false;
    }

    private static VisualWord? FindWordInColumn(
        IReadOnlyList<VisualWord> words,
        (double MinX, double MaxX) bounds,
        bool requireMoney)
    {
        VisualWord? best = null;
        var colMid = (bounds.MinX + bounds.MaxX) / 2.0;
        var bestDist = double.MaxValue;

        foreach (var word in words)
        {
            if (requireMoney)
            {
                var wMidCheck = word.Box.X + word.Box.Width / 2.0;
                if (wMidCheck < bounds.MinX || wMidCheck > bounds.MaxX)
                {
                    continue;
                }

                if (!IsMoneyToken(word.Box.Text))
                {
                    continue;
                }
            }
            else if (!OverlapsColumn(word.Box, bounds))
            {
                continue;
            }

            var wMid = word.Box.X + word.Box.Width / 2.0;
            var dist = Math.Abs(wMid - colMid);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = word;
            }
        }

        return best;
    }

    private static bool IsInsideNarrationBand(WordBox box, ColumnLayout columns)
    {
        var mid = box.X + box.Width / 2.0;
        return mid >= columns.NarrationMinX && mid <= columns.NarrationMaxX;
    }

    private static bool HasAnyMoneyInAmountColumns(IReadOnlyList<VisualWord> words, ColumnLayout columns) =>
        FindWordInColumn(words, columns.Debit, requireMoney: true) is not null
        || FindWordInColumn(words, columns.Credit, requireMoney: true) is not null
        || FindWordInColumn(words, columns.Balance, requireMoney: true) is not null;

    private static bool OverlapsColumn(WordBox box, (double MinX, double MaxX) bounds)
    {
        var boxRight = box.X + box.Width;
        return box.X <= bounds.MaxX && boxRight >= bounds.MinX;
    }

    private static string JoinAndNormalizeDescription(IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(lines[0].Trim());
        for (var i = 1; i < lines.Count; i++)
        {
            var next = lines[i].Trim();
            if (string.IsNullOrEmpty(next))
            {
                continue;
            }

            var prevEndsSlash = sb.Length > 0 && sb[^1] == '/';
            var nextStartsSlash = next.StartsWith('/');
            if (prevEndsSlash && !nextStartsSlash)
            {
                sb.Append(next);
            }
            else
            {
                sb.Append(' ').Append(next);
            }
        }

        var normalized = MultiSpaceRegex().Replace(sb.ToString().Trim(), " ");
        return normalized.Length <= MaxDescriptionLength
            ? normalized
            : normalized[..MaxDescriptionLength].TrimEnd();
    }

    private static bool TryParseDate(string text, out DateOnly date)
    {
        var trimmed = TrimEdgePunctuation(text);
        return DateOnly.TryParseExact(
            trimmed,
            ["dd-MM-yyyy", "dd/MM/yyyy", "dd-MM-yy", "dd/MM/yy"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    private static bool TryFindLastDecimalMoney(IReadOnlyList<VisualWord> words, out Money amount)
    {
        for (var i = words.Count - 1; i >= 0; i--)
        {
            if (MoneyDecimalTokenRegex().IsMatch(words[i].Box.Text.Trim())
                && TryParseMoney(words[i].Box.Text, out amount))
            {
                return true;
            }
        }

        amount = Money.Zero;
        return false;
    }

    private static bool IsMoneyToken(string text) =>
        MoneyTokenRegex().IsMatch(text.Trim());

    private static bool TryParseMoney(string text, out Money money)
    {
        var trimmed = text.Trim();
        if (!MoneyTokenRegex().IsMatch(trimmed))
        {
            money = Money.Zero;
            return false;
        }

        var normalized = trimmed.Replace(",", string.Empty, StringComparison.Ordinal);
        if (decimal.TryParse(
            normalized,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out var value))
        {
            money = Money.FromDecimal(value);
            return true;
        }

        money = Money.Zero;
        return false;
    }

    private static string TrimEdgePunctuation(string text) =>
        text.Trim(',', '.', ':', ';', '(', ')', '[', ']');

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"^-?(?:\d{1,3}(?:,\d{2,3})*|\d+)(?:\.\d{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex MoneyTokenRegex();

    [GeneratedRegex(@"^-?(?:\d{1,3}(?:,\d{2,3})*|\d+)\.\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex MoneyDecimalTokenRegex();

    [GeneratedRegex(@"Account\s+No\.?:?\s*([X\d]{4,24})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AccountNumberRegex();

    [GeneratedRegex(@"From:\s*(\d{2}[-/]\d{2}[-/]\d{4})\s+To:\s*(\d{2}[-/]\d{2}[-/]\d{4})", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PeriodRangeRegex();
}
