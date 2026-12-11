using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TrueTally.Importers;

namespace TrueTally.Scrubber;

public enum ScrubBank
{
    Sbi,
    Axis,
    AxisCard,
    SbiCard,
    IciciCard,
}

public sealed record CardScrubDiagnostics(
    int HeadersDetected,
    int DatedRowsFound,
    int AmountMatchedRows);

public sealed record ScrubResult(
    WordDocument Document,
    decimal ScaleFactor,
    int TransactionRowsReconciled,
    int UpiReferencesMapped,
    int CardSummaryFieldsMatched = 0,
    CardScrubDiagnostics? CardDiagnostics = null);

/// <summary>
/// Scrubs a <see cref="WordDocument"/> for fixture creation (D-077, runbooks §13.2):
/// preserves positions and font sizes, fakes values of the same shape, maps 12-digit UPI refs
/// consistently, scales amounts, and recomputes running balances so they reconcile.
/// </summary>
public static partial class StatementScrubber
{
    private static readonly HashSet<string> StructuralKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        // Statement headers & metadata labels
        "account", "amount", "amt", "as", "at", "available", "axis", "bal", "balance", "bank",
        "br", "branch", "by", "channel", "cheque", "chq", "cif", "closing", "cr", "credit",
        "currency", "current", "date", "debit", "deposit", "deposits", "description", "details",
        "dr", "fixed", "for", "from", "hold", "ifsc", "in", "india", "init", "inr", "interest", "is",
        "lien", "loan", "loans", "maturity", "micr", "mod", "mode", "multi", "narration", "no",
        "nominee", "null", "number", "of", "on", "open", "opening", "operation", "option",
        "overview", "page", "particulars", "period", "post", "posting", "recurring", "ref",
        "reference", "registered", "remarks", "roi", "rs", "saving", "savings", "sbi", "statement",
        "summary", "term", "to", "total", "totals", "tran", "transaction", "transactions", "type",
        "value", "withdrawal", "withdrawals", "your",
        // Narration / channel markers & common bank codes
        "ach", "achcr", "achdr", "atm", "available", "barb", "billed", "billing", "card", "cardholder",
        "cash", "cashback", "category", "cgst", "charges", "cnrb", "contribution", "cycle", "db",
        "direct", "draft", "due", "earned", "easy", "emi", "encash", "fee", "fees", "finance", "flexipay",
        "gst", "hdfc", "icic", "icici", "idfb", "igst", "imps", "installments", "international",
        "intl", "kkbk", "limit", "mad", "mastercard", "merchant", "min", "minimum", "month",
        "nach", "neft", "others", "outstation", "outstanding", "overlimit", "p2a", "p2m",
        "payment", "payments", "points", "previous", "punb", "purchase", "purchases", "pytm",
        "rd", "refund", "reversal", "reward", "rewards", "rtgs", "rupay", "salary", "sbin",
        "serno", "sgst", "sr", "surcharge", "tad", "tax", "temporary", "transfer", "txn",
        "unbilled", "upi", "utib", "visa", "waived", "waiver", "wdl", "dep", "year", "yesb",
        // Common month abbreviations inside dates like 01-Nov-2026
        "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "sept", "oct", "nov", "dec",
    };

    private static readonly string[] FakeWordPool =
    [
        "arav", "kavir", "meera", "talen", "zoran", "loria", "verin", "dovan", "sorin", "nelia",
        "boren", "cadel", "falin", "garin", "halon", "joren", "kelin", "maron", "noval", "peron",
        "quorin", "ralen", "soval", "tarin", "valen", "woren", "xeron", "yalen", "brend", "craven",
        "drel", "elmor", "fendel", "grel", "havor", "javel", "kestrel", "lumen", "morin", "nindel",
        "orven", "pavel", "quell", "rivor", "stelan", "torin", "ulver", "vondel", "waver", "zenor",
    ];

    public static ScrubResult Scrub(WordDocument document, ScrubBank bank, int? seed = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        var random = seed is int s ? new Random(s) : new Random(RandomNumberGenerator.GetInt32(int.MaxValue));
        var originalAlphaTokens = CollectOriginalAlphaRuns(document);
        var context = new ScrubContext(random, originalAlphaTokens);

        // Clone mutable text array per page/word while keeping layout coordinates immutable.
        var pageWords = document.Pages
            .Select(p => p.Words.Select(w => w.Text).ToArray())
            .ToArray();

        // 1. Scale transaction amounts and recompute running balances (bank) or summary totals (card).
        var cardDiag = default(CardScrubDiagnostics);
        var (reconciledRows, cardSummaryFieldsMatched) = IsCardKind(bank)
            ? ReconcileCardTransactionsAndSummary(document, pageWords, bank, context, out cardDiag)
            : (ReconcileTableAndSummaryAmounts(document, pageWords, bank, context), 0);

        // 2. Scrub any remaining non-table monetary values so zero original rupee amounts remain.
        ScrubRemainingAmounts(document, pageWords, context);

        // 3. Scrub names, VPAs, emails, PANs, account/card/cheque digits, and 12-digit UPI refs.
        ScrubTextAndIdentifiers(document, pageWords, context);

        var scrubbedPages = new List<WordPage>(document.Pages.Count);
        for (var p = 0; p < document.Pages.Count; p++)
        {
            var srcPage = document.Pages[p];
            var texts = pageWords[p];
            var scrubbedBoxes = new List<WordBox>(srcPage.Words.Count);
            for (var w = 0; w < srcPage.Words.Count; w++)
            {
                var box = srcPage.Words[w];
                scrubbedBoxes.Add(box with { Text = texts[w] });
            }

            scrubbedPages.Add(srcPage with { Words = scrubbedBoxes });
        }

        return new ScrubResult(
            Document: document with { Pages = scrubbedPages },
            ScaleFactor: context.ScaleFactor,
            TransactionRowsReconciled: reconciledRows,
            UpiReferencesMapped: context.UpiRefCount,
            CardSummaryFieldsMatched: cardSummaryFieldsMatched,
            CardDiagnostics: cardDiag);
    }

    private static HashSet<string> CollectOriginalAlphaRuns(WordDocument document)
    {
        var runs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in document.Pages)
        {
            foreach (var word in page.Words)
            {
                var text = word.Text;
                var idx = 0;
                while (idx < text.Length)
                {
                    if (!char.IsAsciiLetter(text[idx]))
                    {
                        idx++;
                        continue;
                    }

                    var start = idx;
                    while (idx < text.Length && char.IsAsciiLetter(text[idx]))
                    {
                        idx++;
                    }

                    runs.Add(text[start..idx]);
                }
            }
        }

        return runs;
    }

    private sealed class ScrubContext
    {
        private readonly Random _random;
        private readonly HashSet<string> _originalAlphaRuns;
        private readonly Dictionary<string, string> _upiRefMap = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _vpaOrEmailMap = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _digitTokenMap = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _alphaWordMap = new(StringComparer.Ordinal);
        private readonly HashSet<(int PageIndex, int WordIndex)> _protectedAmountPositions = [];
        private readonly HashSet<(int PageIndex, int WordIndex)> _protectedDatePositions = [];

        public decimal ScaleFactor { get; }
        public int UpiRefCount => _upiRefMap.Count;

        public ScrubContext(Random random, HashSet<string> originalAlphaRuns)
        {
            _random = random;
            _originalAlphaRuns = originalAlphaRuns;
            // Pick a factor safely away from 1.00 (either [0.58..0.88] or [1.13..1.47]).
            var lowerBand = _random.Next(2) == 0;
            var cents = lowerBand
                ? _random.Next(58, 89)
                : _random.Next(113, 148);
            ScaleFactor = cents / 100m;
        }

        public void MarkProtectedAmount(int pageIndex, int wordIndex) =>
            _protectedAmountPositions.Add((pageIndex, wordIndex));

        public bool IsProtectedAmount(int pageIndex, int wordIndex) =>
            _protectedAmountPositions.Contains((pageIndex, wordIndex));

        public void MarkProtectedDate(int pageIndex, int wordIndex) =>
            _protectedDatePositions.Add((pageIndex, wordIndex));

        public bool IsProtectedDate(int pageIndex, int wordIndex) =>
            _protectedDatePositions.Contains((pageIndex, wordIndex));

        public decimal ScaleNonZeroAmount(decimal original)
        {
            if (original == 0m)
            {
                return 0.00m;
            }

            var sign = original < 0m ? -1m : 1m;
            var abs = Math.Abs(original);
            var scaled = decimal.Round(abs * ScaleFactor, 2, MidpointRounding.AwayFromZero);
            if (scaled < 0.01m)
            {
                scaled = 0.01m;
            }

            if (scaled == abs)
            {
                scaled += 0.01m;
            }

            return sign * scaled;
        }

        public string MapUpiRef(string original)
        {
            if (_upiRefMap.TryGetValue(original, out var existing))
            {
                return existing;
            }

            string candidate;
            do
            {
                var sb = new StringBuilder(original.Length);
                sb.Append((char)('1' + _random.Next(9)));
                for (var i = 1; i < original.Length; i++)
                {
                    sb.Append((char)('0' + _random.Next(10)));
                }
                candidate = sb.ToString();
            } while (candidate == original || _upiRefMap.ContainsValue(candidate));

            _upiRefMap[original] = candidate;
            return candidate;
        }

        public string MapVpaOrEmail(string original)
        {
            if (_vpaOrEmailMap.TryGetValue(original, out var existing))
            {
                return existing;
            }

            var atIndex = original.IndexOf('@', StringComparison.Ordinal);
            var localOrig = original[..atIndex];
            var domainOrig = original[(atIndex + 1)..];

            var fakeLocal = BuildFakeAlphanumericLike(localOrig, ensureLowercaseLetters: true);
            string fakeDomain;
            if (domainOrig.Contains('.', StringComparison.Ordinal))
            {
                var dotIdx = domainOrig.LastIndexOf('.');
                var namePart = domainOrig[..dotIdx];
                var tldPart = domainOrig[(dotIdx + 1)..];
                var fakeName = BuildFakeAlphanumericLike(namePart, ensureLowercaseLetters: true);
                fakeDomain = $"{fakeName}.{tldPart.ToLowerInvariant()}";
            }
            else
            {
                fakeDomain = "ok" + BuildFakeAlphabeticSameLength(Math.Max(3, domainOrig.Length - 2), allUpper: false, titleCase: false, avoid: domainOrig);
                if (fakeDomain.Length != domainOrig.Length)
                {
                    fakeDomain = fakeDomain.Length > domainOrig.Length
                        ? fakeDomain[..domainOrig.Length]
                        : fakeDomain.PadRight(domainOrig.Length, 'x');
                }
            }

            var mapped = $"{fakeLocal}@{fakeDomain}";
            if (string.Equals(mapped, original, StringComparison.OrdinalIgnoreCase))
            {
                mapped = $"u{_random.Next(10, 99)}{fakeLocal}@{fakeDomain}";
            }

            _vpaOrEmailMap[original] = mapped;
            return mapped;
        }

        public string MapDigitOrCodeToken(string original)
        {
            if (_digitTokenMap.TryGetValue(original, out var existing))
            {
                return existing;
            }

            string candidate;
            var attempts = 0;
            do
            {
                attempts++;
                candidate = BuildFakeAlphanumericLike(original, ensureLowercaseLetters: false);
            } while (candidate == original && attempts < 10);

            _digitTokenMap[original] = candidate;
            return candidate;
        }

        public string MapAlphabeticWord(string original)
        {
            if (_alphaWordMap.TryGetValue(original, out var existing))
            {
                return existing;
            }

            if (StructuralKeywords.Contains(TrimEdgePunctuation(original)))
            {
                return original;
            }

            // Scrub each contiguous ASCII-letter run so hyphenated/underscored/dotted names
            // (e.g., "RAHUL-KUMAR", "ACH_VENDOR", "A.B.TRADERS") never leak.
            var sb = new StringBuilder(original.Length);
            var idx = 0;
            while (idx < original.Length)
            {
                if (!char.IsAsciiLetter(original[idx]))
                {
                    sb.Append(original[idx]);
                    idx++;
                    continue;
                }

                var start = idx;
                while (idx < original.Length && char.IsAsciiLetter(original[idx]))
                {
                    idx++;
                }

                var run = original[start..idx];
                if (StructuralKeywords.Contains(run))
                {
                    sb.Append(run);
                    continue;
                }

                var allUpper = run.All(char.IsUpper);
                var titleCase = !allUpper && char.IsUpper(run[0]) && run.Skip(1).All(char.IsLower);
                sb.Append(BuildFakeAlphabeticSameLength(run.Length, allUpper, titleCase, run));
            }

            var mapped = sb.ToString();
            _alphaWordMap[original] = mapped;
            return mapped;
        }

        private string BuildFakeAlphanumericLike(string source, bool ensureLowercaseLetters)
        {
            var sb = new StringBuilder(source.Length);
            for (var i = 0; i < source.Length; i++)
            {
                var ch = source[i];
                if (char.IsAsciiDigit(ch))
                {
                    var d = (char)('0' + _random.Next(10));
                    if (d == ch)
                    {
                        d = (char)('0' + ((ch - '0' + 1 + _random.Next(8)) % 10));
                    }
                    sb.Append(d);
                }
                else if (char.IsAsciiLetter(ch))
                {
                    // Preserve common masking characters like X/x in XXXX1234.
                    if (ch is 'X' or 'x' && IsInsideMaskRun(source, i))
                    {
                        sb.Append(ch);
                        continue;
                    }

                    var isUpper = !ensureLowercaseLetters && char.IsUpper(ch);
                    var baseChar = isUpper ? 'A' : 'a';
                    var next = (char)(baseChar + _random.Next(26));
                    if (next == ch)
                    {
                        next = (char)(baseChar + ((ch - baseChar + 1 + _random.Next(24)) % 26));
                    }
                    sb.Append(next);
                }
                else
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        private static bool IsInsideMaskRun(string text, int index)
        {
            var count = 0;
            for (var i = index; i < text.Length && text[i] is 'X' or 'x'; i++)
            {
                count++;
            }
            for (var i = index - 1; i >= 0 && text[i] is 'X' or 'x'; i--)
            {
                count++;
            }

            return count >= 3;
        }

        private string BuildFakeAlphabeticSameLength(int length, bool allUpper, bool titleCase, string avoid)
        {
            string raw;
            var attempts = 0;
            do
            {
                attempts++;
                var builder = new StringBuilder(length);
                while (builder.Length < length)
                {
                    builder.Append(FakeWordPool[_random.Next(FakeWordPool.Length)]);
                }

                raw = builder.ToString(0, length);
            }
            while ((string.Equals(raw, avoid, StringComparison.OrdinalIgnoreCase)
                    || _originalAlphaRuns.Contains(raw))
                && attempts < 25);

            if (string.Equals(raw, avoid, StringComparison.OrdinalIgnoreCase)
                || _originalAlphaRuns.Contains(raw))
            {
                var chars = raw.ToCharArray();
                chars[0] = chars[0] == 'z' ? 'm' : (char)(chars[0] + 1);
                raw = new string(chars);
            }

            if (allUpper)
            {
                return raw.ToUpperInvariant();
            }

            if (titleCase)
            {
                return char.ToUpperInvariant(raw[0]) + raw[1..].ToLowerInvariant();
            }

            return raw.ToLowerInvariant();
        }
    }

    private sealed record WordRef(int PageIndex, int WordIndex, WordBox Box);

    private sealed class TableColumnBounds
    {
        public (double MinX, double MaxX)? Date { get; init; }
        public (double MinX, double MaxX)? Credit { get; init; }
        public (double MinX, double MaxX)? Debit { get; init; }
        public (double MinX, double MaxX)? Balance { get; init; }
    }

    private sealed record ParsedTableRow(
        int PageIndex,
        List<WordRef> RowWords,
        WordRef? CreditWord,
        decimal OrigCredit,
        WordRef? DebitWord,
        decimal OrigDebit,
        WordRef BalanceWord,
        decimal OrigBalance);

    private sealed class TableSection
    {
        public TableColumnBounds? ActiveColumns { get; set; }
        public bool IsLiabilityAccount { get; set; }
        public bool IsClosed { get; set; }
        public List<ParsedTableRow> Rows { get; } = [];
        public List<(WordRef Word, decimal Original)> OpeningBalanceWords { get; } = [];
        public List<(WordRef Word, decimal Original)> ClosingBalanceWords { get; } = [];
        public List<(WordRef Word, decimal Original)> TotalCreditWords { get; } = [];
        public List<(WordRef Word, decimal Original)> TotalDebitWords { get; } = [];
    }

    private static int ReconcileTableAndSummaryAmounts(
        WordDocument document,
        string[][] pageWords,
        ScrubBank bank,
        ScrubContext context)
    {
        var sections = new List<TableSection>();
        TableSection? current = null;

        TableSection StartNewSection()
        {
            var next = new TableSection();
            sections.Add(next);
            current = next;
            return next;
        }

        TableSection GetOrStartOpenSection()
        {
            if (current is null || current.IsClosed)
            {
                return StartNewSection();
            }

            return current;
        }

        for (var pageIdx = 0; pageIdx < document.Pages.Count; pageIdx++)
        {
            var page = document.Pages[pageIdx];
            var rows = GroupPageRows(pageIdx, page.Words);

            for (var r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                var rowText = string.Join(" ", row.Select(static w => w.Box.Text));

                if (bank == ScrubBank.Sbi && IsSbiTransactionDetailsHeading(row))
                {
                    StartNewSection();
                    continue;
                }

                if (bank == ScrubBank.Sbi && current is not null && current.ActiveColumns is null
                    && TryDetectSbiAccountTypeHeading(row, out var isLiability))
                {
                    current.IsLiabilityAccount = isLiability;
                    continue;
                }

                if (bank == ScrubBank.Sbi && IsSbiTransactionOverviewHeading(row))
                {
                    if (current is null || current.IsClosed || current.Rows.Count > 0 || current.ActiveColumns is not null)
                    {
                        StartNewSection();
                    }
                    continue;
                }

                if (TryDetectTransactionHeader(row, bank, out var detectedColumns))
                {
                    var target = GetOrStartOpenSection();
                    target.ActiveColumns = detectedColumns;
                    continue;
                }

                if (IsClosingBalanceLine(rowText))
                {
                    var target = current ?? StartNewSection();
                    var moneyWord = FindPrimaryMoneyWord(row, target.ActiveColumns?.Balance);
                    if (moneyWord is not null && TryParseMoney(moneyWord.Box.Text, out var closeVal))
                    {
                        target.ClosingBalanceWords.Add((moneyWord, closeVal));
                        target.IsClosed = true;
                    }
                    continue;
                }

                // Detect opening/summary lines outside or at top/bottom of table.
                if (IsOpeningBalanceLine(rowText))
                {
                    var target = GetOrStartOpenSection();
                    var moneyWord = FindPrimaryMoneyWord(row, target.ActiveColumns?.Balance);
                    if (moneyWord is not null && TryParseMoney(moneyWord.Box.Text, out var openVal))
                    {
                        target.OpeningBalanceWords.Add((moneyWord, openVal));
                    }
                    continue;
                }

                if (bank == ScrubBank.Sbi
                    && current is { IsClosed: false, ActiveColumns: { } openCols }
                    && current.Rows.Count == 0
                    && current.OpeningBalanceWords.Count == 0
                    && TryFindSbiOpeningPhraseMoneyWord(row, openCols, out var sbiOpenWord)
                    && sbiOpenWord is not null
                    && TryParseMoney(sbiOpenWord.Box.Text, out var sbiOpenVal))
                {
                    current.OpeningBalanceWords.Add((sbiOpenWord, sbiOpenVal));
                    continue;
                }

                if (IsTransactionTotalLine(rowText))
                {
                    var target = current ?? StartNewSection();
                    if (target.ActiveColumns is { } cols)
                    {
                        if (cols.Debit is { } dTotalBounds)
                        {
                            var debitTotalWord = FindWordInColumn(row, dTotalBounds, requireMoney: true);
                            if (debitTotalWord is not null && TryParseMoney(debitTotalWord.Box.Text, out var debitTotalVal))
                            {
                                target.TotalDebitWords.Add((debitTotalWord, debitTotalVal));
                            }
                        }

                        if (cols.Credit is { } cTotalBounds)
                        {
                            var creditTotalWord = FindWordInColumn(row, cTotalBounds, requireMoney: true);
                            if (creditTotalWord is not null && TryParseMoney(creditTotalWord.Box.Text, out var creditTotalVal))
                            {
                                target.TotalCreditWords.Add((creditTotalWord, creditTotalVal));
                            }
                        }
                    }
                    continue;
                }

                if (IsSummaryTotalLine(rowText, out var isCreditSummary, out var isDebitSummary))
                {
                    var target = current ?? StartNewSection();
                    var moneyWord = FindLastMoneyWord(row);
                    if (moneyWord is not null && TryParseMoney(moneyWord.Box.Text, out var totalVal))
                    {
                        if (isCreditSummary)
                        {
                            target.TotalCreditWords.Add((moneyWord, totalVal));
                        }
                        else if (isDebitSummary)
                        {
                            target.TotalDebitWords.Add((moneyWord, totalVal));
                        }
                    }
                    continue;
                }

                if (current is not { IsClosed: false, ActiveColumns: { } activeColumns }
                    || activeColumns.Balance is null)
                {
                    continue;
                }

                var balWord = FindWordInColumn(row, activeColumns.Balance.Value, requireMoney: true);
                if (balWord is null || !TryParseMoney(balWord.Box.Text, out var origBal))
                {
                    continue;
                }

                var creditWord = activeColumns.Credit is { } cBounds
                    ? FindWordInColumn(row, cBounds, requireMoney: true)
                    : null;
                var debitWord = activeColumns.Debit is { } dBounds
                    ? FindWordInColumn(row, dBounds, requireMoney: true)
                    : null;

                if (creditWord is not null && debitWord is not null
                    && ReferenceEquals(creditWord, debitWord)
                    && activeColumns.Credit is { } cb
                    && activeColumns.Debit is { } db)
                {
                    var wMid = creditWord.Box.X + creditWord.Box.Width / 2.0;
                    var cMid = (cb.MinX + cb.MaxX) / 2.0;
                    var dMid = (db.MinX + db.MaxX) / 2.0;
                    if (Math.Abs(wMid - dMid) <= Math.Abs(wMid - cMid))
                    {
                        creditWord = null;
                    }
                    else
                    {
                        debitWord = null;
                    }
                }

                var origCredit = creditWord is not null && TryParseMoney(creditWord.Box.Text, out var cv) ? cv : 0m;
                var origDebit = debitWord is not null && TryParseMoney(debitWord.Box.Text, out var dv) ? dv : 0m;

                // Only include rows that have a date or at least one movement amount.
                var hasDate = activeColumns.Date is { } dateBounds
                    && row.Any(w => OverlapsColumn(w.Box, dateBounds) && IsDateLike(w.Box.Text));

                if (!hasDate && creditWord is null && debitWord is null)
                {
                    continue;
                }

                current.Rows.Add(new ParsedTableRow(
                    PageIndex: pageIdx,
                    RowWords: row,
                    CreditWord: creditWord,
                    OrigCredit: origCredit,
                    DebitWord: debitWord,
                    OrigDebit: origDebit,
                    BalanceWord: balWord,
                    OrigBalance: origBal));
            }
        }

        var totalRowsReconciled = 0;
        foreach (var section in sections)
        {
            totalRowsReconciled += ReconcileSection(section, pageWords, context);
        }

        return totalRowsReconciled;
    }

    private static int ReconcileSection(
        TableSection section,
        string[][] pageWords,
        ScrubContext context)
    {
        var tableRows = section.Rows;
        if (tableRows.Count == 0)
        {
            return 0;
        }

        decimal? knownOpening = section.OpeningBalanceWords.Count > 0
            ? section.OpeningBalanceWords[0].Original
            : null;

        var (reverseOrder, useDebtPolarity) = ResolveOrderAndPolarity(
            tableRows,
            knownOpening,
            section.IsLiabilityAccount);

        var deltaSign = useDebtPolarity ? -1m : 1m;

        decimal origOpening;
        if (knownOpening is decimal explicitOpening)
        {
            origOpening = explicitOpening;
        }
        else if (!reverseOrder)
        {
            origOpening = tableRows[0].OrigBalance - deltaSign * (tableRows[0].OrigCredit - tableRows[0].OrigDebit);
        }
        else
        {
            var earliest = tableRows[^1];
            origOpening = earliest.OrigBalance - deltaSign * (earliest.OrigCredit - earliest.OrigDebit);
        }

        var scaledOpening = context.ScaleNonZeroAmount(origOpening);

        var running = scaledOpening;
        var scaledCredits = new decimal[tableRows.Count];
        var scaledDebits = new decimal[tableRows.Count];
        var newBalances = new decimal[tableRows.Count];

        if (!reverseOrder)
        {
            for (var i = 0; i < tableRows.Count; i++)
            {
                var row = tableRows[i];
                scaledCredits[i] = context.ScaleNonZeroAmount(row.OrigCredit);
                scaledDebits[i] = context.ScaleNonZeroAmount(row.OrigDebit);
                running = running + deltaSign * (scaledCredits[i] - scaledDebits[i]);
                newBalances[i] = running;
            }
        }
        else
        {
            for (var i = tableRows.Count - 1; i >= 0; i--)
            {
                var row = tableRows[i];
                scaledCredits[i] = context.ScaleNonZeroAmount(row.OrigCredit);
                scaledDebits[i] = context.ScaleNonZeroAmount(row.OrigDebit);
                running = running + deltaSign * (scaledCredits[i] - scaledDebits[i]);
                newBalances[i] = running;
            }
        }

        var totalCredit = 0m;
        var totalDebit = 0m;

        for (var i = 0; i < tableRows.Count; i++)
        {
            var row = tableRows[i];
            totalCredit += scaledCredits[i];
            totalDebit += scaledDebits[i];

            if (row.CreditWord is { } cw)
            {
                pageWords[cw.PageIndex][cw.WordIndex] = FormatMoneyLikeOriginal(scaledCredits[i], cw.Box.Text);
                context.MarkProtectedAmount(cw.PageIndex, cw.WordIndex);
            }

            if (row.DebitWord is { } dw)
            {
                pageWords[dw.PageIndex][dw.WordIndex] = FormatMoneyLikeOriginal(scaledDebits[i], dw.Box.Text);
                context.MarkProtectedAmount(dw.PageIndex, dw.WordIndex);
            }

            pageWords[row.BalanceWord.PageIndex][row.BalanceWord.WordIndex] =
                FormatMoneyLikeOriginal(newBalances[i], row.BalanceWord.Box.Text);
            context.MarkProtectedAmount(row.BalanceWord.PageIndex, row.BalanceWord.WordIndex);
        }

        var scaledClosing = reverseOrder ? newBalances[0] : newBalances[^1];

        foreach (var (word, _) in section.OpeningBalanceWords)
        {
            pageWords[word.PageIndex][word.WordIndex] = FormatMoneyLikeOriginal(scaledOpening, word.Box.Text);
            context.MarkProtectedAmount(word.PageIndex, word.WordIndex);
        }

        foreach (var (word, _) in section.ClosingBalanceWords)
        {
            pageWords[word.PageIndex][word.WordIndex] = FormatMoneyLikeOriginal(scaledClosing, word.Box.Text);
            context.MarkProtectedAmount(word.PageIndex, word.WordIndex);
        }

        foreach (var (word, _) in section.TotalCreditWords)
        {
            pageWords[word.PageIndex][word.WordIndex] = FormatMoneyLikeOriginal(totalCredit, word.Box.Text);
            context.MarkProtectedAmount(word.PageIndex, word.WordIndex);
        }

        foreach (var (word, _) in section.TotalDebitWords)
        {
            pageWords[word.PageIndex][word.WordIndex] = FormatMoneyLikeOriginal(totalDebit, word.Box.Text);
            context.MarkProtectedAmount(word.PageIndex, word.WordIndex);
        }

        return tableRows.Count;
    }

    private static (bool ReverseOrder, bool UseDebtPolarity) ResolveOrderAndPolarity(
        IReadOnlyList<ParsedTableRow> rows,
        decimal? knownOpening,
        bool liabilityHint)
    {
        var candidates = new (bool ReverseOrder, bool UseDebtPolarity)[]
        {
            (false, false),
            (true, false),
            (false, true),
            (true, true),
        };

        var bestCandidate = (ReverseOrder: false, UseDebtPolarity: liabilityHint);
        var bestScore = -1;

        foreach (var candidate in candidates)
        {
            var score = ScoreOrderAndPolarity(rows, knownOpening, candidate.ReverseOrder, candidate.UseDebtPolarity);
            if (score > bestScore
                || (score == bestScore
                    && !candidate.ReverseOrder
                    && candidate.UseDebtPolarity == liabilityHint))
            {
                bestScore = score;
                bestCandidate = candidate;
            }
        }

        return bestCandidate;
    }

    private static int ScoreOrderAndPolarity(
        IReadOnlyList<ParsedTableRow> rows,
        decimal? knownOpening,
        bool reverseOrder,
        bool useDebtPolarity)
    {
        var deltaSign = useDebtPolarity ? -1m : 1m;
        var score = 0;

        if (!reverseOrder)
        {
            if (knownOpening is decimal openVal
                && openVal + deltaSign * (rows[0].OrigCredit - rows[0].OrigDebit) == rows[0].OrigBalance)
            {
                score++;
            }

            for (var i = 1; i < rows.Count; i++)
            {
                if (rows[i - 1].OrigBalance + deltaSign * (rows[i].OrigCredit - rows[i].OrigDebit) == rows[i].OrigBalance)
                {
                    score++;
                }
            }
        }
        else
        {
            var earliest = rows[^1];
            if (knownOpening is decimal openVal
                && openVal + deltaSign * (earliest.OrigCredit - earliest.OrigDebit) == earliest.OrigBalance)
            {
                score++;
            }

            for (var i = rows.Count - 2; i >= 0; i--)
            {
                if (rows[i + 1].OrigBalance + deltaSign * (rows[i].OrigCredit - rows[i].OrigDebit) == rows[i].OrigBalance)
                {
                    score++;
                }
            }
        }

        return score;
    }

    private static bool IsSbiTransactionDetailsHeading(IReadOnlyList<WordRef> row) =>
        ContainsAdjacentTokens(row, "TRANSACTION", "DETAILS", maxOriginX: 250.0);

    private static bool IsSbiTransactionOverviewHeading(IReadOnlyList<WordRef> row) =>
        ContainsAdjacentTokens(row, "TRANSACTION", "OVERVIEW", maxOriginX: 250.0);

    private static bool ContainsAdjacentTokens(
        IReadOnlyList<WordRef> row,
        string firstToken,
        string secondToken,
        double maxOriginX)
    {
        for (var i = 0; i < row.Count - 1; i++)
        {
            var first = row[i];
            var second = row[i + 1];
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

    private static bool TryDetectSbiAccountTypeHeading(IReadOnlyList<WordRef> row, out bool isLiability)
    {
        isLiability = false;
        if (row.Count == 0 || row[0].Box.X >= 250)
        {
            return false;
        }

        var joined = string.Join(" ", row.Select(static w => w.Box.Text));
        if (!joined.Contains("ACCOUNT", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        isLiability = joined.Contains("DL/TL", StringComparison.OrdinalIgnoreCase)
            || joined.Contains("LOAN", StringComparison.OrdinalIgnoreCase)
            || joined.Contains("OVERDRAFT", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    private static bool TryFindSbiOpeningPhraseMoneyWord(
        IReadOnlyList<WordRef> row,
        TableColumnBounds columns,
        out WordRef? moneyWord)
    {
        moneyWord = null;
        if (columns.Date is { } dateBounds
            && row.Any(w => OverlapsColumn(w.Box, dateBounds) && IsDateLike(w.Box.Text)))
        {
            return false;
        }

        var hasOnDateColon = false;
        for (var i = 0; i < row.Count - 1; i++)
        {
            if (row[i].Box.Text.Equals("on", StringComparison.OrdinalIgnoreCase)
                && IsDateLike(row[i + 1].Box.Text))
            {
                hasOnDateColon = true;
                break;
            }
        }

        if (!hasOnDateColon)
        {
            return false;
        }

        var maxMoneyX = columns.Credit?.MinX ?? double.MaxValue;
        for (var i = row.Count - 1; i >= 0; i--)
        {
            var candidate = row[i];
            if (candidate.Box.X < maxMoneyX && IsMoneyWithDecimal(candidate.Box.Text))
            {
                moneyWord = candidate;
                return true;
            }
        }

        return false;
    }

    private static void ScrubRemainingAmounts(
        WordDocument document,
        string[][] pageWords,
        ScrubContext context)
    {
        for (var pageIdx = 0; pageIdx < document.Pages.Count; pageIdx++)
        {
            var words = document.Pages[pageIdx].Words;
            for (var w = 0; w < words.Count; w++)
            {
                if (context.IsProtectedAmount(pageIdx, w))
                {
                    continue;
                }

                var raw = words[w].Text;
                if (TryParseMoneyWithAffixes(raw, out var val, out var prefix, out var suffix))
                {
                    var scaled = context.ScaleNonZeroAmount(val);
                    pageWords[pageIdx][w] = FormatMoneyWithAffixes(scaled, raw, prefix, suffix);
                    context.MarkProtectedAmount(pageIdx, w);
                }
            }
        }
    }

    private static void ScrubTextAndIdentifiers(
        WordDocument document,
        string[][] pageWords,
        ScrubContext context)
    {
        for (var pageIdx = 0; pageIdx < document.Pages.Count; pageIdx++)
        {
            var page = document.Pages[pageIdx];
            var rows = GroupPageRows(pageIdx, page.Words);

            foreach (var row in rows)
            {
                var rowText = string.Join(" ", row.Select(static r => r.Box.Text));
                var isPageNumberLine = rowText.Contains("Page", StringComparison.OrdinalIgnoreCase)
                    && row.Count <= 5;
                var preserveTrailingFooterOrdinals = row.Count >= 3
                    && row[0].Box.Y < 80
                    && row[^2].Box.Text.Equals("of", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(row[^3].Box.Text, out var curPage)
                    && int.TryParse(row[^1].Box.Text, out var totalPages)
                    && curPage >= 1
                    && curPage <= totalPages
                    && totalPages <= 500;

                for (var rIdx = 0; rIdx < row.Count; rIdx++)
                {
                    var wRef = row[rIdx];
                    if (context.IsProtectedAmount(wRef.PageIndex, wRef.WordIndex)
                        || context.IsProtectedDate(wRef.PageIndex, wRef.WordIndex))
                    {
                        continue;
                    }

                    if (preserveTrailingFooterOrdinals && (rIdx == row.Count - 3 || rIdx == row.Count - 1))
                    {
                        continue;
                    }

                    var original = wRef.Box.Text;
                    if (IsAdjacentPolarityToken(row, rIdx, context))
                    {
                        continue;
                    }

                    pageWords[wRef.PageIndex][wRef.WordIndex] = ScrubWordToken(original, isPageNumberLine, context);
                }
            }
        }
    }

    private static string ScrubWordToken(string token, bool isPageNumberLine, ScrubContext context)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return token;
        }

        if (IsDateLike(token))
        {
            return token;
        }

        if (isPageNumberLine && ShortPageOrdinalRegex().IsMatch(token))
        {
            return token;
        }

        if (token.Equals("DL/TL", StringComparison.OrdinalIgnoreCase)
            || IsKnownLegendToken(token))
        {
            return token;
        }

        if (token.Contains('/', StringComparison.Ordinal))
        {
            var parts = token.Split('/');
            var scrubbedParts = new string[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                scrubbedParts[i] = ScrubSingleSegment(parts[i], context);
            }

            return string.Join('/', scrubbedParts);
        }

        return ScrubSingleSegment(token, context);
    }

    private static string ScrubSingleSegment(string segment, ScrubContext context)
    {
        if (string.IsNullOrEmpty(segment))
        {
            return segment;
        }

        if (IsDateLike(segment))
        {
            return segment;
        }

        // Preserve pure punctuation tokens
        if (!segment.Any(char.IsLetterOrDigit))
        {
            return segment;
        }

        if (StructuralKeywords.Contains(TrimEdgePunctuation(segment)))
        {
            return segment;
        }

        if (segment.Contains('@', StringComparison.Ordinal))
        {
            return context.MapVpaOrEmail(segment);
        }

        var trimmed = TrimEdgePunctuation(segment);
        if (UpiRef12DigitsRegex().IsMatch(trimmed))
        {
            var fake = context.MapUpiRef(trimmed);
            return segment.Replace(trimmed, fake, StringComparison.Ordinal);
        }

        if (PanRegex().IsMatch(trimmed))
        {
            var fakePan = context.MapDigitOrCodeToken(trimmed);
            return segment.Replace(trimmed, fakePan, StringComparison.Ordinal);
        }

        if (segment.Any(char.IsAsciiDigit))
        {
            // Keep single/double-digit zero markers such as "0" if not mixed with letters.
            if (segment is "0" or "0.00")
            {
                return segment;
            }

            return context.MapDigitOrCodeToken(segment);
        }

        return context.MapAlphabeticWord(segment);
    }

    private static List<List<WordRef>> GroupPageRows(int pageIndex, IReadOnlyList<WordBox> words)
    {
        var refs = words
            .Select((box, idx) => new WordRef(pageIndex, idx, box))
            .OrderByDescending(static w => w.Box.Y)
            .ThenBy(static w => w.Box.X)
            .ToList();

        var rows = new List<List<WordRef>>();
        var rowBaselines = new List<double>();

        foreach (var wordRef in refs)
        {
            var yMid = wordRef.Box.Y + wordRef.Box.Height / 2.0;
            var tolerance = Math.Max(3.0, wordRef.Box.Height * 0.55);

            var placed = false;
            for (var i = 0; i < rows.Count; i++)
            {
                if (Math.Abs(yMid - rowBaselines[i]) <= tolerance)
                {
                    rows[i].Add(wordRef);
                    placed = true;
                    break;
                }
            }

            if (!placed)
            {
                rows.Add([wordRef]);
                rowBaselines.Add(yMid);
            }
        }

        foreach (var row in rows)
        {
            row.Sort(static (a, b) => a.Box.X.CompareTo(b.Box.X));
        }

        return rows;
    }

    private static bool TryDetectTransactionHeader(
        IReadOnlyList<WordRef> row,
        ScrubBank bank,
        out TableColumnBounds bounds)
    {
        bounds = new TableColumnBounds();
        if (row.Count < 4)
        {
            return false;
        }

        WordRef? dateWord = null;
        WordRef? creditWord = null;
        WordRef? debitWord = null;
        WordRef? balanceWord = null;
        WordRef? initWord = null;

        foreach (var w in row)
        {
            var text = TrimEdgePunctuation(w.Box.Text);
            if (text.Equals("Date", StringComparison.OrdinalIgnoreCase) && dateWord is null)
            {
                dateWord = w;
            }
            else if (text.Equals("Credit", StringComparison.OrdinalIgnoreCase)
                || text.Equals("Deposit", StringComparison.OrdinalIgnoreCase))
            {
                creditWord = w;
            }
            else if (text.Equals("Debit", StringComparison.OrdinalIgnoreCase)
                || text.Equals("Withdrawal", StringComparison.OrdinalIgnoreCase))
            {
                debitWord = w;
            }
            else if (text.Equals("Balance", StringComparison.OrdinalIgnoreCase))
            {
                balanceWord = w;
            }
            else if (text.Equals("Init", StringComparison.OrdinalIgnoreCase))
            {
                initWord = w;
            }
        }

        if (dateWord is null || creditWord is null || debitWord is null || balanceWord is null)
        {
            return false;
        }

        // For Axis, header contains "Tran" + "Date" or "Particulars"; for SBI, "Transaction" + "Reference" or "Ref.No./Chq.No.".
        var joined = string.Join(" ", row.Select(static r => r.Box.Text));
        var looksLikeStatementTable = bank switch
        {
            ScrubBank.Sbi => joined.Contains("Balance", StringComparison.OrdinalIgnoreCase)
                && (joined.Contains("Transaction", StringComparison.OrdinalIgnoreCase)
                    || joined.Contains("Ref", StringComparison.OrdinalIgnoreCase)),
            ScrubBank.Axis => joined.Contains("Particulars", StringComparison.OrdinalIgnoreCase)
                || joined.Contains("Tran", StringComparison.OrdinalIgnoreCase),
            _ => true,
        };

        if (!looksLikeStatementTable)
        {
            return false;
        }

        // Build strictly disjoint bounds between adjacent numeric columns so right-aligned Debit
        // values (e.g. Axis x2 ~= 379) are never captured by Credit padding (header x ~= 400).
        var ordered = new (string Kind, WordRef Word)[]
        {
            ("credit", creditWord),
            ("debit", debitWord),
            ("balance", balanceWord),
        }
        .OrderBy(static item => item.Word.Box.X)
        .ToArray();

        const double outerLeftPadding = 24.0;
        const double outerRightPadding = 36.0;
        var computed = new Dictionary<string, (double MinX, double MaxX)>(3, StringComparer.Ordinal);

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

            computed[ordered[i].Kind] = (minX, maxX);
        }

        bounds = new TableColumnBounds
        {
            Date = (dateWord.Box.X - 10.0, dateWord.Box.X + dateWord.Box.Width + 30.0),
            Credit = computed["credit"],
            Debit = computed["debit"],
            Balance = computed["balance"],
        };
        return true;
    }

    private static bool IsTransactionTotalLine(string rowText) =>
        rowText.Contains("TRANSACTION", StringComparison.OrdinalIgnoreCase)
        && rowText.Contains("TOTAL", StringComparison.OrdinalIgnoreCase);

    private static bool IsOpeningBalanceLine(string rowText) =>
        rowText.Contains("Opening", StringComparison.OrdinalIgnoreCase)
        && rowText.Contains("Balance", StringComparison.OrdinalIgnoreCase);

    private static bool IsClosingBalanceLine(string rowText) =>
        rowText.Contains("Closing", StringComparison.OrdinalIgnoreCase)
        && rowText.Contains("Balance", StringComparison.OrdinalIgnoreCase);

    private static bool IsSummaryTotalLine(string rowText, out bool isCredit, out bool isDebit)
    {
        isCredit = false;
        isDebit = false;
        if (!rowText.Contains("Total", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (rowText.Contains("Credit", StringComparison.OrdinalIgnoreCase))
        {
            isCredit = true;
            return true;
        }

        if (rowText.Contains("Debit", StringComparison.OrdinalIgnoreCase))
        {
            isDebit = true;
            return true;
        }

        return false;
    }

    private static WordRef? FindPrimaryMoneyWord(
        IReadOnlyList<WordRef> row,
        (double MinX, double MaxX)? preferredColumn)
    {
        if (preferredColumn is { } bounds)
        {
            var inCol = FindWordInColumn(row, bounds, requireMoney: true);
            if (inCol is not null)
            {
                return inCol;
            }
        }

        return FindLastMoneyWord(row);
    }

    private static WordRef? FindLastMoneyWord(IReadOnlyList<WordRef> row)
    {
        for (var i = row.Count - 1; i >= 0; i--)
        {
            if (IsMoneyWithDecimal(row[i].Box.Text))
            {
                return row[i];
            }
        }

        return null;
    }

    private static WordRef? FindWordInColumn(
        IReadOnlyList<WordRef> row,
        (double MinX, double MaxX) bounds,
        bool requireMoney)
    {
        WordRef? best = null;
        var colMid = (bounds.MinX + bounds.MaxX) / 2.0;
        var bestDistance = double.MaxValue;

        foreach (var w in row)
        {
            if (requireMoney)
            {
                var wMidCheck = w.Box.X + w.Box.Width / 2.0;
                if (wMidCheck < bounds.MinX || wMidCheck > bounds.MaxX)
                {
                    continue;
                }

                if (!IsMoneyToken(w.Box.Text))
                {
                    continue;
                }
            }
            else if (!OverlapsColumn(w.Box, bounds))
            {
                continue;
            }

            var wMid = w.Box.X + w.Box.Width / 2.0;
            var dist = Math.Abs(wMid - colMid);
            if (dist < bestDistance)
            {
                bestDistance = dist;
                best = w;
            }
        }

        return best;
    }

    private static bool OverlapsColumn(WordBox box, (double MinX, double MaxX) bounds)
    {
        var boxRight = box.X + box.Width;
        return box.X <= bounds.MaxX && boxRight >= bounds.MinX;
    }

    private static bool IsMoneyToken(string text) =>
        MoneyTokenRegex().IsMatch(text.Trim());

    private static bool IsMoneyWithDecimal(string text) =>
        MoneyDecimalTokenRegex().IsMatch(text.Trim());

    private static bool TryParseMoney(string text, out decimal amount)
    {
        var trimmed = text.Trim();
        if (!MoneyTokenRegex().IsMatch(trimmed))
        {
            amount = 0m;
            return false;
        }

        var normalized = trimmed.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(
            normalized,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out amount);
    }

    private static string FormatMoneyLikeOriginal(decimal amount, string original)
    {
        var trimmed = original.Trim();
        if (amount == 0m && trimmed == "0")
        {
            return "0";
        }

        if (!trimmed.Contains(',', StringComparison.Ordinal))
        {
            return amount.ToString("0.00", CultureInfo.InvariantCulture);
        }

        // Preserve comma grouping style: detect Indian (2,3) vs standard (3,3) grouping.
        var sign = amount < 0m ? "-" : string.Empty;
        var abs = Math.Abs(amount).ToString("0.00", CultureInfo.InvariantCulture);
        var parts = abs.Split('.');
        var intPart = parts[0];
        var fracPart = parts[1];

        if (intPart.Length <= 3)
        {
            return $"{sign}{intPart}.{fracPart}";
        }

        var isIndian = IsIndianCommaStyle(trimmed);
        if (!isIndian)
        {
            var grouped = string.Create(CultureInfo.InvariantCulture, $"{decimal.Truncate(Math.Abs(amount)):N0}");
            return $"{sign}{grouped}.{fracPart}";
        }

        var lastThree = intPart[^3..];
        var rest = intPart[..^3];
        var sb = new StringBuilder();
        for (var i = 0; i < rest.Length; i++)
        {
            if (i > 0 && (rest.Length - i) % 2 == 0)
            {
                sb.Append(',');
            }
            sb.Append(rest[i]);
        }

        return $"{sign}{sb},{lastThree}.{fracPart}";
    }

    private static bool IsIndianCommaStyle(string original)
    {
        var intPart = original.Split('.')[0].TrimStart('-');
        var groups = intPart.Split(',');
        return groups.Length >= 3 && groups[1].Length == 2;
    }

    private static bool IsDateLike(string token)
    {
        var trimmed = TrimEdgePunctuation(token);
        return DateDdMmYyRegex().IsMatch(trimmed) || DateIsoRegex().IsMatch(trimmed);
    }

    private static string TrimEdgePunctuation(string text) =>
        text.Trim(',', '.', ':', ';', '(', ')', '[', ']');

    [GeneratedRegex(@"^-?(?:\d{1,3}(?:,\d{2,3})*|\d+)(?:\.\d{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex MoneyTokenRegex();

    [GeneratedRegex(@"^-?(?:\d{1,3}(?:,\d{2,3})*|\d+)\.\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex MoneyDecimalTokenRegex();

    [GeneratedRegex(@"^(?:0?[1-9]|[12]\d|3[01])[-/](?:0?[1-9]|1[0-2]|[A-Za-z]{3})[-/](?:\d{2}|\d{4})$", RegexOptions.CultureInvariant)]
    private static partial Regex DateDdMmYyRegex();

    [GeneratedRegex(@"^\d{4}[-/](?:0?[1-9]|1[0-2])[-/](?:0?[1-9]|[12]\d|3[01])$", RegexOptions.CultureInvariant)]
    private static partial Regex DateIsoRegex();

    [GeneratedRegex(@"^\d{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex UpiRef12DigitsRegex();

    [GeneratedRegex(@"^[A-Z]{5}[0-9]{4}[A-Z]$", RegexOptions.CultureInvariant)]
    private static partial Regex PanRegex();

    [GeneratedRegex(@"^\d{1,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortPageOrdinalRegex();
}
