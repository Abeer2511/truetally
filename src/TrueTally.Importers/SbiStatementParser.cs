using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TrueTally.Core;

namespace TrueTally.Importers;

/// <summary>
/// Deterministic word-layout parser for SBI bank statements (D-070, architecture §4.2, S2-05).
/// Supports multi-section Relationship Summary PDFs (SAVING ACCOUNT, empty sections, DL/TL loan accounts)
/// as well as standalone single-account SBI statements.
/// </summary>
public static partial class SbiStatementParser
{
    public const string ParserName = "sbi_statement";
    public const string ParserVersion = "1.0.0";
    private const int MaxDescriptionLength = 400;

    private sealed record VisualWord(int WordIndex, WordBox Box, double YMid);

    private sealed class VisualLine
    {
        public int PageNumber { get; }
        public double YMid { get; }
        public List<VisualWord> Words { get; }

        public VisualLine(int pageNumber, double yMid, List<VisualWord> words)
        {
            PageNumber = pageNumber;
            YMid = yMid;
            Words = words;
        }

        public string Text => string.Join(' ', Words.Select(static w => w.Box.Text));
    }

    private sealed record ColumnLayout(
        (double MinX, double MaxX) Date,
        double NarrationMinX,
        double NarrationMaxX,
        (double MinX, double MaxX)? RefNo,
        (double MinX, double MaxX) Credit,
        (double MinX, double MaxX) Debit,
        (double MinX, double MaxX) Balance);

    private sealed class SectionBuilder
    {
        public int SectionIndex { get; }
        public string AccountType { get; set; } = "SAVING ACCOUNT";
        public bool AccountTypeFound { get; set; }
        public bool IsLiabilityAccount { get; set; }
        public string? MaskedAccountNumber { get; set; }
        public string? MaskedLast4 { get; set; }
        public bool HasTransactionTable { get; set; }
        public bool OpeningFound { get; set; }
        public DateOnly? PeriodStart { get; set; }
        public Money OpeningBalance { get; set; }
        public bool ClosingFound { get; set; }
        public DateOnly? PeriodEnd { get; set; }
        public Money ClosingBalance { get; set; }
        public int? ClosingPage { get; set; }
        public int ClosingRowHint { get; set; }
        public List<RawAnchorRow> AnchorRows { get; } = [];
        public List<RawNarrationFragment> Fragments { get; } = [];

        public SectionBuilder(int sectionIndex)
        {
            SectionIndex = sectionIndex;
        }
    }

    private sealed record RawAnchorRow(
        int PageNumber,
        short RowOnPage,
        double YMid,
        DateOnly PostingDate,
        string OwnNarrationText,
        string? TableReference,
        Money Credit,
        Money Debit,
        Money Balance);

    private sealed record RawNarrationFragment(
        int PageNumber,
        double YMid,
        string Text);

    public static ParsedStatement Parse(WordDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.Pages.Count == 0 || document.Pages.All(static p => p.Words.Count == 0))
        {
            throw new StatementParseException("no_text_layer", location: "document");
        }

        var builders = new List<SectionBuilder>();
        SectionBuilder? current = null;
        ColumnLayout? activeColumns = null;
        var tableActive = false;

        SectionBuilder StartNewSection()
        {
            var next = new SectionBuilder(builders.Count);
            builders.Add(next);
            current = next;
            activeColumns = null;
            tableActive = false;
            return next;
        }

        SectionBuilder EnsureOpenSection()
        {
            if (current is null || current.ClosingFound)
            {
                return StartNewSection();
            }

            return current;
        }

        foreach (var page in document.Pages.OrderBy(static p => p.PageNumber))
        {
            if (page.Words.Count == 0)
            {
                continue;
            }

            var lines = GroupPageLines(page);
            var seenTableHeaderOnThisPage = false;

            foreach (var line in lines)
            {
                var lineText = line.Text;

                if (IsTransactionDetailsHeading(line))
                {
                    StartNewSection();
                    continue;
                }

                if (current is not null && !current.HasTransactionTable)
                {
                    if (!current.AccountTypeFound
                        && TryDetectAccountTypeHeading(line, out var accountType, out var isLiability))
                    {
                        current.AccountType = accountType;
                        current.AccountTypeFound = true;
                        current.IsLiabilityAccount = isLiability;
                        continue;
                    }

                    if (current.MaskedAccountNumber is null
                        && TryExtractMaskedAccountNumber(line, out var maskedFull, out var last4))
                    {
                        current.MaskedAccountNumber = maskedFull;
                        current.MaskedLast4 = last4;
                        continue;
                    }
                }

                if (IsTransactionOverviewHeading(line))
                {
                    if (current is null || current.ClosingFound || current.HasTransactionTable)
                    {
                        StartNewSection();
                    }

                    continue;
                }

                if (TryDetectHeader(line, out var detectedColumns))
                {
                    var target = EnsureOpenSection();
                    target.HasTransactionTable = true;
                    activeColumns = detectedColumns;
                    tableActive = true;
                    seenTableHeaderOnThisPage = true;
                    continue;
                }

                if (TryParseClosingBalance(line, activeColumns, out var closingDate, out var closingAmount))
                {
                    var target = current ?? EnsureOpenSection();
                    target.ClosingFound = true;
                    target.PeriodEnd = closingDate;
                    target.ClosingBalance = closingAmount;
                    target.ClosingPage = page.PageNumber;
                    target.ClosingRowHint = target.AnchorRows.Count(r => r.PageNumber == page.PageNumber) + 1;
                    tableActive = false;
                    continue;
                }

                if (TryParseOpeningBalance(
                    line,
                    activeColumns,
                    tableActive && current is { OpeningFound: false, AnchorRows.Count: 0 },
                    out var openingDate,
                    out var openingAmount))
                {
                    var target = EnsureOpenSection();
                    target.OpeningFound = true;
                    target.PeriodStart = openingDate;
                    target.OpeningBalance = openingAmount;
                    continue;
                }

                if (!tableActive || activeColumns is null || current is null || current.ClosingFound)
                {
                    continue;
                }

                if (IsBannerOrFooterLine(line, page, seenTableHeaderOnThisPage))
                {
                    continue;
                }

                if (TryFindDateInColumn(line, activeColumns.Date, out var rowDate, out var dateWord))
                {
                    var rowsOnThisPage = (short)(current.AnchorRows.Count(r => r.PageNumber == page.PageNumber) + 1);
                    var location = $"page {page.PageNumber}, row {rowsOnThisPage}";

                    var balanceWord = FindWordInColumn(line.Words, activeColumns.Balance, requireMoney: true);
                    if (balanceWord is null || !TryParseMoney(balanceWord.Box.Text, out var rowBalance))
                    {
                        throw new StatementParseException("invalid_amount", check: "row_balance", location: location);
                    }

                    var creditWord = FindWordInColumn(line.Words, activeColumns.Credit, requireMoney: true);
                    var debitWord = FindWordInColumn(line.Words, activeColumns.Debit, requireMoney: true);

                    var credit = creditWord is not null && TryParseMoney(creditWord.Box.Text, out var cVal) ? cVal : Money.Zero;
                    var debit = debitWord is not null && TryParseMoney(debitWord.Box.Text, out var dVal) ? dVal : Money.Zero;

                    var validCredit = credit.IsPositive && debit.IsZero;
                    var validDebit = debit.IsPositive && credit.IsZero;
                    if (!validCredit && !validDebit)
                    {
                        throw new StatementParseException("invalid_row", check: "row_amount", location: location);
                    }

                    var ownNarrationWords = line.Words
                        .Where(w => w != dateWord && IsInsideNarrationBand(w.Box, activeColumns))
                        .OrderBy(static w => w.Box.X)
                        .Select(static w => w.Box.Text);

                    var refWord = activeColumns.RefNo is { } refBounds
                        ? FindWordInColumn(line.Words, refBounds, requireMoney: false)
                        : null;

                    current.AnchorRows.Add(new RawAnchorRow(
                        PageNumber: page.PageNumber,
                        RowOnPage: rowsOnThisPage,
                        YMid: line.YMid,
                        PostingDate: rowDate,
                        OwnNarrationText: string.Join(' ', ownNarrationWords),
                        TableReference: refWord?.Box.Text,
                        Credit: credit,
                        Debit: debit,
                        Balance: rowBalance));
                    continue;
                }

                // Continuation / offset narration line belonging to a row on the same page.
                var fragmentWords = line.Words
                    .Where(w => IsInsideNarrationBand(w.Box, activeColumns))
                    .OrderBy(static w => w.Box.X)
                    .Select(static w => w.Box.Text)
                    .ToList();

                if (fragmentWords.Count > 0 && !HasAnyMoneyInAmountColumns(line.Words, activeColumns))
                {
                    current.Fragments.Add(new RawNarrationFragment(
                        PageNumber: page.PageNumber,
                        YMid: line.YMid,
                        Text: string.Join(' ', fragmentWords)));
                }
            }
        }

        if (builders.Count == 0 || builders.All(static b => !b.HasTransactionTable))
        {
            throw new StatementParseException("no_statement_table", location: "document");
        }

        var parsedSections = new List<ParsedStatementSection>(builders.Count);
        foreach (var builder in builders)
        {
            parsedSections.Add(FinalizeSection(builder));
        }

        return new ParsedStatement(
            DocType: DocTypes.SbiStatement,
            ParserName: ParserName,
            ParserVersion: ParserVersion,
            PageCount: document.Pages.Count,
            Sections: parsedSections);
    }

    private static ParsedStatementSection FinalizeSection(SectionBuilder builder)
    {
        if (!builder.HasTransactionTable)
        {
            return new ParsedStatementSection(
                SectionIndex: builder.SectionIndex,
                AccountType: builder.AccountType,
                IsLiabilityAccount: builder.IsLiabilityAccount,
                MaskedAccountNumber: builder.MaskedAccountNumber,
                MaskedLast4: builder.MaskedLast4,
                PeriodStart: builder.PeriodStart ?? DateOnly.MinValue,
                PeriodEnd: builder.PeriodEnd ?? DateOnly.MinValue,
                OpeningBalance: Money.Zero,
                ClosingBalance: Money.Zero,
                HasTransactionTable: false,
                Lines: []);
        }

        if (!builder.OpeningFound)
        {
            var firstLoc = builder.AnchorRows.Count > 0
                ? $"page {builder.AnchorRows[0].PageNumber}, row 1"
                : "document";
            throw new StatementParseException("missing_opening_balance", check: "opening_balance", location: firstLoc);
        }

        if (!builder.ClosingFound)
        {
            var lastRow = builder.AnchorRows.LastOrDefault();
            var lastLoc = lastRow is not null
                ? $"page {lastRow.PageNumber}, row {lastRow.RowOnPage}"
                : "document";
            throw new StatementParseException("missing_closing_balance", check: "closing_balance", location: lastLoc);
        }

        var descriptions = AttachNarrations(builder.AnchorRows, builder.Fragments);
        var running = builder.OpeningBalance;
        var occurrenceCounts = new Dictionary<(DateOnly Date, decimal Amount, string Direction, string Reference), byte>();
        var parsedLines = new List<ParsedStatementLine>(builder.AnchorRows.Count);

        for (var i = 0; i < builder.AnchorRows.Count; i++)
        {
            var raw = builder.AnchorRows[i];
            var location = $"page {raw.PageNumber}, row {raw.RowOnPage}";

            var delta = raw.Credit - raw.Debit;
            var expected = builder.IsLiabilityAccount
                ? running - delta
                : running + delta;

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

            var description = NormalizeDescription(descriptions[i]);
            var split = SbiNarrationSplitter.Split(description, raw.TableReference);
            var direction = raw.Credit.IsPositive ? LineDirections.Credit : LineDirections.Debit;
            var amount = raw.Credit.IsPositive ? raw.Credit : raw.Debit;

            var normalizedRef = (split.Reference ?? string.Empty).Trim().ToUpperInvariant();
            var occKey = (raw.PostingDate, amount.Amount, direction, normalizedRef);
            var nextOcc = occurrenceCounts.TryGetValue(occKey, out var prevOcc)
                ? (byte)Math.Min(byte.MaxValue, prevOcc + 1)
                : (byte)1;
            occurrenceCounts[occKey] = nextOcc;

            parsedLines.Add(new ParsedStatementLine(
                SectionIndex: builder.SectionIndex,
                LineIndex: i,
                PostingDate: raw.PostingDate,
                ValueDate: null,
                Amount: amount,
                Direction: direction,
                RunningBalance: raw.Balance,
                Reference: split.Reference,
                Occurrence: nextOcc,
                Description: description,
                Channel: split.Channel,
                UpiKind: split.UpiKind,
                CounterpartyName: split.CounterpartyName,
                CounterpartyVpa: split.CounterpartyVpa,
                CounterpartyBank: split.CounterpartyBank,
                Page: (short)raw.PageNumber,
                RowOnPage: raw.RowOnPage));
        }

        if (running != builder.ClosingBalance)
        {
            var closeLoc = builder.ClosingPage is int cp
                ? $"page {cp}, row {Math.Max(1, builder.ClosingRowHint)}"
                : "document";

            throw new StatementParseException(
                "balance_check_failed",
                check: "opening_closing",
                location: closeLoc,
                expected: running.ToApiString(),
                found: builder.ClosingBalance.ToApiString());
        }

        var periodStart = builder.PeriodStart
            ?? (parsedLines.Count > 0 ? parsedLines[0].PostingDate : DateOnly.MinValue);
        var periodEnd = builder.PeriodEnd
            ?? (parsedLines.Count > 0 ? parsedLines[^1].PostingDate : periodStart);

        return new ParsedStatementSection(
            SectionIndex: builder.SectionIndex,
            AccountType: builder.AccountType,
            IsLiabilityAccount: builder.IsLiabilityAccount,
            MaskedAccountNumber: builder.MaskedAccountNumber,
            MaskedLast4: builder.MaskedLast4,
            PeriodStart: periodStart,
            PeriodEnd: periodEnd,
            OpeningBalance: builder.OpeningBalance,
            ClosingBalance: builder.ClosingBalance,
            HasTransactionTable: true,
            Lines: parsedLines);
    }

    private static string[] AttachNarrations(
        IReadOnlyList<RawAnchorRow> anchors,
        IReadOnlyList<RawNarrationFragment> fragments)
    {
        var result = new string[anchors.Count];
        if (anchors.Count == 0)
        {
            return result;
        }

        var buckets = new List<(double YMid, string Text)>[anchors.Count];
        for (var i = 0; i < anchors.Count; i++)
        {
            buckets[i] = [];
            if (!string.IsNullOrWhiteSpace(anchors[i].OwnNarrationText))
            {
                buckets[i].Add((anchors[i].YMid, anchors[i].OwnNarrationText));
            }
        }

        var anchorsByPage = new Dictionary<int, List<(int Index, RawAnchorRow Row)>>();
        for (var i = 0; i < anchors.Count; i++)
        {
            var pageNum = anchors[i].PageNumber;
            if (!anchorsByPage.TryGetValue(pageNum, out var list))
            {
                list = [];
                anchorsByPage[pageNum] = list;
            }
            list.Add((i, anchors[i]));
        }

        foreach (var frag in fragments)
        {
            if (!anchorsByPage.TryGetValue(frag.PageNumber, out var pageAnchors) || pageAnchors.Count == 0)
            {
                continue;
            }

            int targetIndex;
            if (frag.YMid > pageAnchors[0].Row.YMid)
            {
                // Top-aligned first row narration (SBI places line 1 ~3.2pt above the row baseline).
                if (frag.YMid - pageAnchors[0].Row.YMid <= 7.0)
                {
                    targetIndex = pageAnchors[0].Index;
                }
                else
                {
                    continue;
                }
            }
            else
            {
                var prev = pageAnchors[0];
                (int Index, RawAnchorRow Row)? next = null;

                for (var j = 1; j < pageAnchors.Count; j++)
                {
                    if (pageAnchors[j].Row.YMid >= frag.YMid)
                    {
                        prev = pageAnchors[j];
                    }
                    else
                    {
                        next = pageAnchors[j];
                        break;
                    }
                }

                if (next is { } n
                    && (n.Row.YMid + 6.5 >= frag.YMid && (n.Row.YMid - frag.YMid) is <= 0 and >= -4.5)
                    && (prev.Row.YMid - frag.YMid) > 7.5)
                {
                    targetIndex = n.Index;
                }
                else
                {
                    targetIndex = prev.Index;
                }
            }

            buckets[targetIndex].Add((frag.YMid, frag.Text));
        }

        for (var i = 0; i < anchors.Count; i++)
        {
            var parts = buckets[i]
                .OrderByDescending(static b => b.YMid)
                .Select(static b => b.Text.Trim())
                .Where(static s => !string.IsNullOrEmpty(s))
                .ToList();

            if (parts.Count == 0)
            {
                result[i] = string.Empty;
                continue;
            }

            var sb = new StringBuilder(parts[0]);
            for (var p = 1; p < parts.Count; p++)
            {
                var prevEndsSlash = sb.Length > 0 && sb[^1] == '/';
                var nextStartsSlash = parts[p].StartsWith('/');
                if (prevEndsSlash && !nextStartsSlash)
                {
                    sb.Append(parts[p]);
                }
                else
                {
                    sb.Append(' ').Append(parts[p]);
                }
            }

            result[i] = sb.ToString();
        }

        return result;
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
            var tolerance = Math.Max(2.0, word.Box.Height * 0.42);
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

    private static bool IsTransactionDetailsHeading(VisualLine line) =>
        ContainsAdjacentTokens(line, "TRANSACTION", "DETAILS", maxOriginX: 250.0);

    private static bool IsTransactionOverviewHeading(VisualLine line) =>
        ContainsAdjacentTokens(line, "TRANSACTION", "OVERVIEW", maxOriginX: 250.0);

    private static bool ContainsAdjacentTokens(
        VisualLine line,
        string firstToken,
        string secondToken,
        double maxOriginX)
    {
        for (var i = 0; i < line.Words.Count - 1; i++)
        {
            var first = line.Words[i];
            var second = line.Words[i + 1];
            if (first.Box.X >= maxOriginX)
            {
                continue;
            }

            if (TrimEdgePunctuation(first.Box.Text).Equals(firstToken, StringComparison.OrdinalIgnoreCase)
                && TrimEdgePunctuation(second.Box.Text).Equals(secondToken, StringComparison.OrdinalIgnoreCase)
                && Math.Abs(second.Box.X - (first.Box.X + first.Box.Width)) <= 25.0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryDetectAccountTypeHeading(
        VisualLine line,
        out string accountType,
        out bool isLiability)
    {
        accountType = string.Empty;
        isLiability = false;
        if (line.Words.Count == 0 || line.Words[0].Box.X >= 250)
        {
            return false;
        }

        var joined = line.Text.Trim();
        if (!joined.Contains("ACCOUNT", StringComparison.OrdinalIgnoreCase)
            || joined.Contains("Name", StringComparison.OrdinalIgnoreCase)
            || joined.Contains("Holder", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        accountType = joined;
        isLiability = joined.Contains("DL/TL", StringComparison.OrdinalIgnoreCase)
            || joined.Contains("LOAN", StringComparison.OrdinalIgnoreCase)
            || joined.Contains("OVERDRAFT", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    private static bool TryExtractMaskedAccountNumber(
        VisualLine line,
        out string maskedFull,
        out string last4)
    {
        maskedFull = string.Empty;
        last4 = string.Empty;

        foreach (var word in line.Words)
        {
            if (word.Box.X >= 250)
            {
                continue;
            }

            var match = MaskedAccountRegex().Match(word.Box.Text.Trim());
            if (match.Success)
            {
                maskedFull = word.Box.Text.Trim();
                last4 = match.Groups[1].Value;
                return true;
            }
        }

        return false;
    }

    private static bool TryDetectHeader(VisualLine line, out ColumnLayout columns)
    {
        columns = null!;
        if (line.Words.Count < 5)
        {
            return false;
        }

        VisualWord? dateWord = null;
        VisualWord? refWord = null;
        VisualWord? creditWord = null;
        VisualWord? debitWord = null;
        VisualWord? balanceWord = null;

        foreach (var w in line.Words)
        {
            var token = TrimEdgePunctuation(w.Box.Text);
            if (token.Equals("Date", StringComparison.OrdinalIgnoreCase) && dateWord is null)
            {
                dateWord = w;
            }
            else if (refWord is null && token.StartsWith("Ref", StringComparison.OrdinalIgnoreCase)
                && !token.Equals("Reference", StringComparison.OrdinalIgnoreCase))
            {
                refWord = w;
            }
            else if (token.Equals("Credit", StringComparison.OrdinalIgnoreCase) && creditWord is null)
            {
                creditWord = w;
            }
            else if (token.Equals("Debit", StringComparison.OrdinalIgnoreCase) && debitWord is null)
            {
                debitWord = w;
            }
            else if (token.Equals("Balance", StringComparison.OrdinalIgnoreCase) && balanceWord is null)
            {
                balanceWord = w;
            }
        }

        if (dateWord is null || creditWord is null || debitWord is null || balanceWord is null)
        {
            return false;
        }

        var joined = line.Text;
        if (!joined.Contains("Transaction", StringComparison.OrdinalIgnoreCase)
            && !joined.Contains("Ref", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        const double padding = 24.0;
        var dateRight = Math.Max(dateWord.Box.X + 35.0, dateWord.Box.X + dateWord.Box.Width + 16.0);
        var dateBounds = (dateWord.Box.X - 10.0, dateRight);
        var creditBounds = (creditWord.Box.X - padding, creditWord.Box.X + creditWord.Box.Width + padding);
        var debitBounds = (debitWord.Box.X - padding, debitWord.Box.X + debitWord.Box.Width + padding);
        var balanceBounds = (balanceWord.Box.X - padding, balanceWord.Box.X + balanceWord.Box.Width + 40.0);

        (double MinX, double MaxX)? refBounds = refWord is not null
            ? (refWord.Box.X - 8.0, creditBounds.Item1 - 2.0)
            : null;

        var narrationMinX = dateBounds.Item2 - 2.0;
        var narrationMaxX = refWord is not null ? refWord.Box.X - 4.0 : creditBounds.Item1 - 2.0;

        columns = new ColumnLayout(
            Date: dateBounds,
            NarrationMinX: narrationMinX,
            NarrationMaxX: narrationMaxX,
            RefNo: refBounds,
            Credit: creditBounds,
            Debit: debitBounds,
            Balance: balanceBounds);
        return true;
    }

    private static bool TryParseOpeningBalance(
        VisualLine line,
        ColumnLayout? columns,
        bool allowMangledSbiOpeningPhrase,
        out DateOnly? periodStart,
        out Money amount)
    {
        periodStart = null;
        amount = Money.Zero;
        var text = line.Text;

        var isExplicitOpening = text.Contains("Opening", StringComparison.OrdinalIgnoreCase)
            && text.Contains("Balance", StringComparison.OrdinalIgnoreCase);

        if (!isExplicitOpening && !allowMangledSbiOpeningPhrase)
        {
            return false;
        }

        if (!isExplicitOpening && columns is not null)
        {
            if (TryFindDateInColumn(line, columns.Date, out _, out _))
            {
                return false;
            }

            if (!HasOnDatePhrase(line))
            {
                return false;
            }
        }

        periodStart = ExtractDateFromOnPhrase(line);
        var maxX = columns?.Credit.MinX ?? double.MaxValue;

        for (var i = line.Words.Count - 1; i >= 0; i--)
        {
            var word = line.Words[i];
            if (!isExplicitOpening && word.Box.X >= maxX)
            {
                continue;
            }

            if (IsMoneyWithDecimal(word.Box.Text) && TryParseMoney(word.Box.Text, out var parsed))
            {
                amount = parsed;
                return true;
            }
        }

        return false;
    }

    private static bool TryParseClosingBalance(
        VisualLine line,
        ColumnLayout? columns,
        out DateOnly? periodEnd,
        out Money amount)
    {
        periodEnd = null;
        amount = Money.Zero;
        var text = line.Text;

        if (!text.Contains("Closing", StringComparison.OrdinalIgnoreCase)
            || !text.Contains("Balance", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        periodEnd = ExtractDateFromOnPhrase(line);

        if (columns is not null)
        {
            var inBal = FindWordInColumn(line.Words, columns.Balance, requireMoney: true);
            if (inBal is not null && TryParseMoney(inBal.Box.Text, out amount))
            {
                return true;
            }
        }

        for (var i = line.Words.Count - 1; i >= 0; i--)
        {
            var word = line.Words[i];
            if (IsMoneyWithDecimal(word.Box.Text) && TryParseMoney(word.Box.Text, out amount))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBannerOrFooterLine(VisualLine line, WordPage page, bool seenHeaderOnPage)
    {
        if (line.YMid < 40.0 || (line.YMid < 65.0 && IsTrailingPageOfTotalFooter(line)))
        {
            return true;
        }

        var text = line.Text;
        if (text.Contains("Contents of this statement", StringComparison.OrdinalIgnoreCase)
            || text.Contains("All dates are", StringComparison.OrdinalIgnoreCase)
            || text.Contains("http://", StringComparison.OrdinalIgnoreCase)
            || text.Contains("https://", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!seenHeaderOnPage && page.Height >= 800 && line.YMid >= 720.0)
        {
            return true;
        }

        return false;
    }

    private static bool IsTrailingPageOfTotalFooter(VisualLine line)
    {
        if (line.Words.Count < 3)
        {
            return false;
        }

        var cur = line.Words[^3];
        var ofWord = line.Words[^2];
        var total = line.Words[^1];
        return cur.Box.X >= 480.0
            && ofWord.Box.Text.Equals("of", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(cur.Box.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var pageNum)
            && int.TryParse(total.Box.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var totalPages)
            && pageNum >= 1
            && pageNum <= totalPages
            && totalPages <= 500;
    }

    private static bool IsInsideNarrationBand(WordBox box, ColumnLayout columns) =>
        box.X >= columns.NarrationMinX && box.X < columns.NarrationMaxX;

    private static bool HasAnyMoneyInAmountColumns(IReadOnlyList<VisualWord> words, ColumnLayout columns) =>
        FindWordInColumn(words, columns.Credit, requireMoney: true) is not null
        || FindWordInColumn(words, columns.Debit, requireMoney: true) is not null
        || FindWordInColumn(words, columns.Balance, requireMoney: true) is not null;

    private static bool TryFindDateInColumn(
        VisualLine line,
        (double MinX, double MaxX) dateBounds,
        out DateOnly date,
        out VisualWord? dateWord)
    {
        foreach (var w in line.Words)
        {
            if (OverlapsColumn(w.Box, dateBounds) && TryParseSbiDate(w.Box.Text, out date))
            {
                dateWord = w;
                return true;
            }
        }

        date = default;
        dateWord = null;
        return false;
    }

    private static VisualWord? FindWordInColumn(
        IReadOnlyList<VisualWord> words,
        (double MinX, double MaxX) bounds,
        bool requireMoney)
    {
        VisualWord? best = null;
        var mid = (bounds.MinX + bounds.MaxX) / 2.0;
        var bestDist = double.MaxValue;

        foreach (var w in words)
        {
            if (!OverlapsColumn(w.Box, bounds))
            {
                continue;
            }

            if (requireMoney && !MoneyTokenRegex().IsMatch(w.Box.Text.Trim()))
            {
                continue;
            }

            var dist = Math.Abs((w.Box.X + w.Box.Width / 2.0) - mid);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = w;
            }
        }

        return best;
    }

    private static bool OverlapsColumn(WordBox box, (double MinX, double MaxX) bounds)
    {
        var right = box.X + box.Width;
        return box.X <= bounds.MaxX && right >= bounds.MinX;
    }

    private static bool HasOnDatePhrase(VisualLine line)
    {
        for (var i = 0; i < line.Words.Count - 1; i++)
        {
            if (line.Words[i].Box.Text.Equals("on", StringComparison.OrdinalIgnoreCase)
                && TryParseSbiDate(line.Words[i + 1].Box.Text, out _))
            {
                return true;
            }
        }

        return false;
    }

    private static DateOnly? ExtractDateFromOnPhrase(VisualLine line)
    {
        for (var i = 0; i < line.Words.Count - 1; i++)
        {
            if (line.Words[i].Box.Text.Equals("on", StringComparison.OrdinalIgnoreCase)
                && TryParseSbiDate(line.Words[i + 1].Box.Text, out var dt))
            {
                return dt;
            }
        }

        return null;
    }

    private static bool TryParseSbiDate(string raw, out DateOnly date)
    {
        var trimmed = TrimEdgePunctuation(raw);
        if (DateOnly.TryParseExact(trimmed, "dd-MM-yy", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
        {
            return true;
        }

        return DateOnly.TryParseExact(trimmed, "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static bool IsMoneyWithDecimal(string text) =>
        MoneyDecimalTokenRegex().IsMatch(text.Trim());

    private static bool TryParseMoney(string text, out Money money)
    {
        var trimmed = text.Trim();
        if (!MoneyTokenRegex().IsMatch(trimmed))
        {
            money = Money.Zero;
            return false;
        }

        var normalized = trimmed.Replace(",", string.Empty, StringComparison.Ordinal);
        return Money.TryParse(normalized, out money);
    }

    private static string NormalizeDescription(string raw)
    {
        var collapsed = MultiSpaceRegex().Replace(raw.Trim(), " ");
        return collapsed.Length <= MaxDescriptionLength
            ? collapsed
            : collapsed[..MaxDescriptionLength].TrimEnd();
    }

    private static string TrimEdgePunctuation(string text) =>
        text.Trim(',', '.', ':', ';', '(', ')', '[', ']');

    [GeneratedRegex(@"^[Xx\*]{3,}(\d{4})$", RegexOptions.CultureInvariant)]
    private static partial Regex MaskedAccountRegex();

    [GeneratedRegex(@"^-?(?:\d{1,3}(?:,\d{2,3})*|\d+)(?:\.\d{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex MoneyTokenRegex();

    [GeneratedRegex(@"^-?(?:\d{1,3}(?:,\d{2,3})*|\d+)\.\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex MoneyDecimalTokenRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();
}
