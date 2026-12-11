using System.Globalization;
using System.Text.RegularExpressions;
using TrueTally.Importers;

namespace TrueTally.Scrubber;

public static partial class StatementScrubber
{
    private enum SummaryFieldKind
    {
        Opening,
        PaymentsCredits,
        PurchasesDebits,
        ClosingTotalDue,
    }

    private sealed record CardTableBounds(
        (double MinX, double MaxX) Date,
        (double MinX, double MaxX) Amount,
        double PolarityMaxX);

    private sealed record CardParsedRow(
        int PageIndex,
        WordRef AmountWord,
        decimal OrigAmount,
        string Prefix,
        string Suffix,
        bool IsCredit);

    private sealed record CardSummaryCandidate(
        SummaryFieldKind Kind,
        WordRef Word,
        decimal OriginalValue,
        string Prefix,
        string Suffix);

    private static bool IsCardKind(ScrubBank bank) =>
        bank is ScrubBank.AxisCard or ScrubBank.SbiCard or ScrubBank.IciciCard;

    private static bool IsKnownLegendToken(string token)
    {
        var eq = token.IndexOf('=', StringComparison.Ordinal);
        if (eq <= 0 || eq >= token.Length - 1)
        {
            return false;
        }

        var code = token[..eq];
        if (code.Length > 4 || !code.All(char.IsAsciiLetterUpper))
        {
            return false;
        }

        var rhs = TrimEdgePunctuation(token[(eq + 1)..]);
        return StructuralKeywords.Contains(rhs);
    }

    private static bool IsAdjacentPolarityToken(
        IReadOnlyList<WordRef> row,
        int index,
        ScrubContext context)
    {
        var trimmed = TrimEdgePunctuation(row[index].Box.Text);
        if (!trimmed.Equals("C", StringComparison.OrdinalIgnoreCase)
            && !trimmed.Equals("D", StringComparison.OrdinalIgnoreCase)
            && !trimmed.Equals("CR", StringComparison.OrdinalIgnoreCase)
            && !trimmed.Equals("DR", StringComparison.OrdinalIgnoreCase)
            && !trimmed.Equals("DB", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (index > 0)
        {
            var prev = row[index - 1];
            if (context.IsProtectedAmount(prev.PageIndex, prev.WordIndex))
            {
                return true;
            }
        }

        if (index + 1 < row.Count)
        {
            var next = row[index + 1];
            if (context.IsProtectedAmount(next.PageIndex, next.WordIndex))
            {
                return true;
            }
        }

        return false;
    }

    private static (int RowsReconciled, int SummaryFieldsMatched) ReconcileCardTransactionsAndSummary(
        WordDocument document,
        string[][] pageWords,
        ScrubBank bank,
        ScrubContext context,
        out CardScrubDiagnostics diagnostics)
    {
        CardTableBounds? activeBounds = null;
        var txRows = new List<CardParsedRow>();
        var summaryCandidates = new Dictionary<SummaryFieldKind, CardSummaryCandidate>();
        var headersDetected = 0;
        var datedRowsFound = 0;

        for (var pageIdx = 0; pageIdx < document.Pages.Count; pageIdx++)
        {
            var page = document.Pages[pageIdx];
            if (page.Words.Count == 0)
            {
                continue;
            }

            var rows = GroupPageRows(pageIdx, page.Words);
            for (var r = 0; r < rows.Count; r++)
            {
                var row = rows[r];

                if (TryDetectCardHeader(row, bank, out var detectedBounds))
                {
                    activeBounds = detectedBounds;
                    headersDetected++;
                    continue;
                }

                // Collect summary candidates on early pages (p1/p2) from vertical or horizontal summary boxes.
                if (pageIdx <= 1)
                {
                    if (r + 1 < rows.Count)
                    {
                        TryCollectHorizontalCardSummary(row, rows[r + 1], summaryCandidates);
                    }

                    if (r + 2 < rows.Count)
                    {
                        TryCollectWrappedHorizontalCardSummary(row, rows[r + 1], rows[r + 2], summaryCandidates);
                    }

                    TryCollectVerticalCardSummary(row, summaryCandidates);
                }

                if (activeBounds is null)
                {
                    continue;
                }

                if (!TryFindRowCardDateTokens(row, activeBounds.Date, out var dateTokens))
                {
                    continue;
                }

                datedRowsFound++;
                foreach (var dateToken in dateTokens)
                {
                    context.MarkProtectedDate(dateToken.PageIndex, dateToken.WordIndex);
                }

                if (!TryFindCardRowAmount(row, activeBounds, out var amountWord, out var origAmount, out var prefix, out var suffix, out var isCredit)
                    || amountWord is null)
                {
                    continue;
                }

                txRows.Add(new CardParsedRow(
                    PageIndex: pageIdx,
                    AmountWord: amountWord,
                    OrigAmount: origAmount,
                    Prefix: prefix,
                    Suffix: suffix,
                    IsCredit: isCredit));
            }
        }

        diagnostics = new CardScrubDiagnostics(headersDetected, datedRowsFound, txRows.Count);
        if (txRows.Count == 0)
        {
            return (0, 0);
        }

        var origTxDebits = 0m;
        var origTxCredits = 0m;
        var scaledTxDebits = 0m;
        var scaledTxCredits = 0m;

        foreach (var tx in txRows)
        {
            var absOrig = Math.Abs(tx.OrigAmount);
            var scaled = context.ScaleNonZeroAmount(absOrig);
            var formatted = FormatMoneyWithAffixes(
                tx.OrigAmount < 0m ? -scaled : scaled,
                tx.AmountWord.Box.Text,
                tx.Prefix,
                tx.Suffix);

            pageWords[tx.AmountWord.PageIndex][tx.AmountWord.WordIndex] = formatted;
            context.MarkProtectedAmount(tx.AmountWord.PageIndex, tx.AmountWord.WordIndex);

            if (tx.IsCredit)
            {
                origTxCredits += absOrig;
                scaledTxCredits += scaled;
            }
            else
            {
                origTxDebits += absOrig;
                scaledTxDebits += scaled;
            }
        }

        var summaryFieldsMatched = 0;
        if (summaryCandidates.TryGetValue(SummaryFieldKind.Opening, out var openCand)
            && summaryCandidates.TryGetValue(SummaryFieldKind.ClosingTotalDue, out var closeCand))
        {
            var origOpen = SignedSummaryValue(openCand);
            var origClose = SignedSummaryValue(closeCand);

            var expectedCloseFromRows = origOpen + origTxDebits - origTxCredits;
            var diff = Math.Abs(expectedCloseFromRows - origClose);

            // Only rewrite summary numbers if they demonstrably satisfy the original card balance equation.
            if (diff <= 0.10m)
            {
                var scaledOpen = origOpen == 0m
                    ? 0m
                    : (origOpen < 0m ? -context.ScaleNonZeroAmount(Math.Abs(origOpen)) : context.ScaleNonZeroAmount(origOpen));
                var scaledClose = scaledOpen + scaledTxDebits - scaledTxCredits;

                WriteSummaryValue(openCand, scaledOpen, pageWords, context);
                WriteSummaryValue(closeCand, scaledClose, pageWords, context);
                summaryFieldsMatched += 2;

                if (summaryCandidates.TryGetValue(SummaryFieldKind.PurchasesDebits, out var debCand)
                    && Math.Abs(Math.Abs(debCand.OriginalValue) - origTxDebits) <= 0.10m)
                {
                    WriteSummaryValue(debCand, scaledTxDebits, pageWords, context);
                    summaryFieldsMatched++;
                }

                if (summaryCandidates.TryGetValue(SummaryFieldKind.PaymentsCredits, out var credCand)
                    && Math.Abs(Math.Abs(credCand.OriginalValue) - origTxCredits) <= 0.10m)
                {
                    WriteSummaryValue(credCand, scaledTxCredits, pageWords, context);
                    summaryFieldsMatched++;
                }
            }
        }

        return (txRows.Count, summaryFieldsMatched);
    }

    private static decimal SignedSummaryValue(CardSummaryCandidate candidate)
    {
        var raw = candidate.OriginalValue;
        if (candidate.Suffix.StartsWith("cr", StringComparison.OrdinalIgnoreCase)
            || candidate.Suffix.StartsWith("c", StringComparison.OrdinalIgnoreCase))
        {
            return -Math.Abs(raw);
        }

        return raw;
    }

    private static void WriteSummaryValue(
        CardSummaryCandidate candidate,
        decimal newValue,
        string[][] pageWords,
        ScrubContext context)
    {
        var displayAmount = candidate.Suffix.Length > 0 && newValue < 0m
            ? Math.Abs(newValue)
            : newValue;
        var formatted = FormatMoneyWithAffixes(
            displayAmount,
            candidate.Word.Box.Text,
            candidate.Prefix,
            candidate.Suffix);
        pageWords[candidate.Word.PageIndex][candidate.Word.WordIndex] = formatted;
        context.MarkProtectedAmount(candidate.Word.PageIndex, candidate.Word.WordIndex);
    }

    private static bool TryDetectCardHeader(
        IReadOnlyList<WordRef> row,
        ScrubBank bank,
        out CardTableBounds bounds)
    {
        bounds = new CardTableBounds((0, 0), (0, 0), 0);
        if (row.Count < 3)
        {
            return false;
        }

        var joined = string.Join(" ", row.Select(static w => w.Box.Text));
        if (joined.Contains("MAD", StringComparison.OrdinalIgnoreCase)
            && joined.Contains("Contribution", StringComparison.OrdinalIgnoreCase))
        {
            // Ignore Axis p2 MAD contribution breakdown mini-table.
            return false;
        }

        WordRef? dateWord = null;
        WordRef? amountWord = null;
        var hasTransactionOrDetails = false;
        var hasSerNo = false;

        foreach (var w in row)
        {
            var token = TrimEdgePunctuation(w.Box.Text);
            if (token.Equals("Date", StringComparison.OrdinalIgnoreCase) && dateWord is null)
            {
                dateWord = w;
            }
            else if (token.Equals("Amount", StringComparison.OrdinalIgnoreCase) && amountWord is null)
            {
                amountWord = w;
            }
            else if (token.Equals("Transaction", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Details", StringComparison.OrdinalIgnoreCase)
                || token.Equals("Particulars", StringComparison.OrdinalIgnoreCase))
            {
                hasTransactionOrDetails = true;
            }
            else if (token.StartsWith("SerNo", StringComparison.OrdinalIgnoreCase))
            {
                hasSerNo = true;
            }
        }

        if (dateWord is null || amountWord is null || !hasTransactionOrDetails)
        {
            return false;
        }

        if (bank == ScrubBank.IciciCard && !hasSerNo)
        {
            return false;
        }

        // Prevent capturing a column left of Amount (e.g., Merchant Category / Intl.# / Reward points)
        // or right of Amount (e.g., Cashback Earned on Axis Flipkart).
        WordRef? prevLeft = null;
        WordRef? nextRight = null;
        foreach (var w in row)
        {
            if (w.Box.X + w.Box.Width < amountWord.Box.X - 4.0)
            {
                if (prevLeft is null || w.Box.X > prevLeft.Box.X)
                {
                    prevLeft = w;
                }
            }
            else if (w.Box.X > amountWord.Box.X + amountWord.Box.Width + 24.0)
            {
                var tok = TrimEdgePunctuation(w.Box.Text);
                if (tok.StartsWith("Cashback", StringComparison.OrdinalIgnoreCase)
                    || tok.StartsWith("Earned", StringComparison.OrdinalIgnoreCase))
                {
                    if (nextRight is null || w.Box.X < nextRight.Box.X)
                    {
                        nextRight = w;
                    }
                }
            }
        }

        var minX = prevLeft is not null
            ? ((prevLeft.Box.X + prevLeft.Box.Width + amountWord.Box.X) / 2.0) + 0.01
            : amountWord.Box.X - 36.0;

        var defaultRight = amountWord.Box.X + amountWord.Box.Width + 75.0;
        var maxX = nextRight is not null
            ? Math.Min(defaultRight, ((amountWord.Box.X + amountWord.Box.Width + nextRight.Box.X) / 2.0) - 0.01)
            : defaultRight;

        var dateRight = dateWord.Box.X + dateWord.Box.Width + 62.0;
        var txOrDescWord = row.FirstOrDefault(w =>
        {
            var tok = TrimEdgePunctuation(w.Box.Text);
            return tok.Equals("Transaction", StringComparison.OrdinalIgnoreCase)
                || tok.Equals("Details", StringComparison.OrdinalIgnoreCase)
                || tok.Equals("SerNo", StringComparison.OrdinalIgnoreCase);
        });
        if (txOrDescWord is not null)
        {
            dateRight = Math.Min(dateRight, txOrDescWord.Box.X - 4.0);
        }

        bounds = new CardTableBounds(
            Date: (Math.Max(0, dateWord.Box.X - 24.0), dateRight),
            Amount: (minX, maxX),
            PolarityMaxX: nextRight is not null ? maxX : Math.Max(maxX + 35.0, 595.0));
        return true;
    }

    private static bool TryFindCardRowAmount(
        IReadOnlyList<WordRef> row,
        CardTableBounds bounds,
        out WordRef? amountWord,
        out decimal amount,
        out string prefix,
        out string suffix,
        out bool isCredit)
    {
        amountWord = null;
        amount = 0m;
        prefix = string.Empty;
        suffix = string.Empty;
        isCredit = false;

        var targetMid = (bounds.Amount.MinX + bounds.Amount.MaxX) / 2.0;
        var bestDist = double.MaxValue;
        var bestIdx = -1;

        for (var i = 0; i < row.Count; i++)
        {
            var w = row[i];
            var wMid = w.Box.X + w.Box.Width / 2.0;
            if (wMid < bounds.Amount.MinX || wMid > bounds.Amount.MaxX)
            {
                continue;
            }

            if (TryParseMoneyWithAffixes(w.Box.Text, out var val, out var pfx, out var sfx))
            {
                var dist = Math.Abs(wMid - targetMid);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestIdx = i;
                    amountWord = w;
                    amount = val;
                    prefix = pfx;
                    suffix = sfx;
                }
            }
        }

        if (amountWord is null || bestIdx < 0)
        {
            return false;
        }

        if (amount < 0m
            || suffix.StartsWith("cr", StringComparison.OrdinalIgnoreCase)
            || suffix.Equals("c", StringComparison.OrdinalIgnoreCase))
        {
            isCredit = true;
            return true;
        }

        if (suffix.StartsWith("dr", StringComparison.OrdinalIgnoreCase)
            || suffix.Equals("d", StringComparison.OrdinalIgnoreCase))
        {
            isCredit = false;
            return true;
        }

        // Check an adjacent trailing polarity token (e.g., "C" / "D" / "CR" / "DR") right of amount.
        for (var j = bestIdx + 1; j < row.Count; j++)
        {
            var next = row[j];
            if (next.Box.X > bounds.PolarityMaxX)
            {
                break;
            }

            var tok = TrimEdgePunctuation(next.Box.Text);
            if (tok.Equals("Cr", StringComparison.OrdinalIgnoreCase)
                || tok.Equals("C", StringComparison.OrdinalIgnoreCase))
            {
                isCredit = true;
                break;
            }

            if (tok.Equals("Dr", StringComparison.OrdinalIgnoreCase)
                || tok.Equals("D", StringComparison.OrdinalIgnoreCase))
            {
                isCredit = false;
                break;
            }
        }

        return true;
    }

    private static void TryCollectHorizontalCardSummary(
        IReadOnlyList<WordRef> headerRow,
        IReadOnlyList<WordRef> valueRow,
        Dictionary<SummaryFieldKind, CardSummaryCandidate> candidates)
    {
        if (headerRow.Count < 3 || valueRow.Count == 0)
        {
            return;
        }

        // Only consider rows that look like a card summary block header (at least 2 known summary labels).
        var slots = new List<(SummaryFieldKind Kind, double MidX)>();
        for (var i = 0; i < headerRow.Count; i++)
        {
            var current = TrimEdgePunctuation(headerRow[i].Box.Text);
            var next = i + 1 < headerRow.Count ? TrimEdgePunctuation(headerRow[i + 1].Box.Text) : string.Empty;
            var next2 = i + 2 < headerRow.Count ? TrimEdgePunctuation(headerRow[i + 2].Box.Text) : string.Empty;

            if ((current.Equals("Previous", StringComparison.OrdinalIgnoreCase)
                    || current.Equals("Opening", StringComparison.OrdinalIgnoreCase))
                && (next.Equals("Balance", StringComparison.OrdinalIgnoreCase)
                    || next.Equals("Dues", StringComparison.OrdinalIgnoreCase)))
            {
                slots.Add((SummaryFieldKind.Opening, (headerRow[i].Box.X + headerRow[i + 1].Box.X + headerRow[i + 1].Box.Width) / 2.0));
                i++;
            }
            else if (current.Equals("Payments", StringComparison.OrdinalIgnoreCase))
            {
                slots.Add((SummaryFieldKind.PaymentsCredits, headerRow[i].Box.X + headerRow[i].Box.Width / 2.0));
            }
            else if (current.Equals("Purchases", StringComparison.OrdinalIgnoreCase))
            {
                slots.Add((SummaryFieldKind.PurchasesDebits, headerRow[i].Box.X + headerRow[i].Box.Width / 2.0));
            }
            else if (current.Equals("Total", StringComparison.OrdinalIgnoreCase)
                && (next.Equals("Amount", StringComparison.OrdinalIgnoreCase)
                    || next.Equals("Payment", StringComparison.OrdinalIgnoreCase))
                && next2.Equals("Due", StringComparison.OrdinalIgnoreCase))
            {
                slots.Add((SummaryFieldKind.ClosingTotalDue, (headerRow[i].Box.X + headerRow[i + 2].Box.X + headerRow[i + 2].Box.Width) / 2.0));
                i += 2;
            }
        }

        if (slots.Count < 2)
        {
            return;
        }

        foreach (var valueWord in valueRow)
        {
            if (!TryParseMoneyWithAffixes(valueWord.Box.Text, out var val, out var pfx, out var sfx))
            {
                continue;
            }

            var vMid = valueWord.Box.X + valueWord.Box.Width / 2.0;
            SummaryFieldKind? bestKind = null;
            var bestDist = 80.0;
            foreach (var (kind, midX) in slots)
            {
                var dist = Math.Abs(vMid - midX);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestKind = kind;
                }
            }

            if (bestKind is { } matchedKind && !candidates.ContainsKey(matchedKind))
            {
                candidates[matchedKind] = new CardSummaryCandidate(matchedKind, valueWord, val, pfx, sfx);
            }
        }
    }

    private static void TryCollectWrappedHorizontalCardSummary(
        IReadOnlyList<WordRef> topRow,
        IReadOnlyList<WordRef> subRow,
        IReadOnlyList<WordRef> valueRow,
        Dictionary<SummaryFieldKind, CardSummaryCandidate> candidates)
    {
        if (topRow.Count < 2 || valueRow.Count == 0)
        {
            return;
        }

        // Merge vertically stacked summary header words (e.g., "Previous" above "Balance") by horizontal proximity.
        var combined = new List<(string Text, double MidX)>(topRow.Count + subRow.Count);
        foreach (var w in topRow)
        {
            combined.Add((TrimEdgePunctuation(w.Box.Text), w.Box.X + w.Box.Width / 2.0));
        }

        foreach (var w in subRow)
        {
            if (TryParseMoneyWithAffixes(w.Box.Text, out _, out _, out _))
            {
                return;
            }

            combined.Add((TrimEdgePunctuation(w.Box.Text), w.Box.X + w.Box.Width / 2.0));
        }

        var slots = new List<(SummaryFieldKind Kind, double MidX)>();
        for (var i = 0; i < topRow.Count; i++)
        {
            var topText = TrimEdgePunctuation(topRow[i].Box.Text);
            var topMid = topRow[i].Box.X + topRow[i].Box.Width / 2.0;
            var nearBelow = subRow
                .Where(s => Math.Abs((s.Box.X + s.Box.Width / 2.0) - topMid) <= 45.0)
                .Select(static s => TrimEdgePunctuation(s.Box.Text))
                .ToList();

            var phrase = string.Join(" ", new[] { topText }.Concat(nearBelow));
            if (phrase.Contains("Previous", StringComparison.OrdinalIgnoreCase)
                || phrase.Contains("Opening", StringComparison.OrdinalIgnoreCase))
            {
                slots.Add((SummaryFieldKind.Opening, topMid));
            }
            else if (phrase.Contains("Payments", StringComparison.OrdinalIgnoreCase)
                || phrase.Contains("Credits", StringComparison.OrdinalIgnoreCase))
            {
                slots.Add((SummaryFieldKind.PaymentsCredits, topMid));
            }
            else if (phrase.Contains("Purchases", StringComparison.OrdinalIgnoreCase)
                || phrase.Contains("Debits", StringComparison.OrdinalIgnoreCase))
            {
                slots.Add((SummaryFieldKind.PurchasesDebits, topMid));
            }
            else if ((phrase.Contains("Total", StringComparison.OrdinalIgnoreCase)
                    || phrase.Contains("Amount", StringComparison.OrdinalIgnoreCase))
                && phrase.Contains("Due", StringComparison.OrdinalIgnoreCase))
            {
                slots.Add((SummaryFieldKind.ClosingTotalDue, topMid));
            }
        }

        if (slots.Count < 2)
        {
            return;
        }

        foreach (var valueWord in valueRow)
        {
            if (!TryParseMoneyWithAffixes(valueWord.Box.Text, out var val, out var pfx, out var sfx))
            {
                continue;
            }

            var vMid = valueWord.Box.X + valueWord.Box.Width / 2.0;
            SummaryFieldKind? bestKind = null;
            var bestDist = 80.0;
            foreach (var (kind, midX) in slots)
            {
                var dist = Math.Abs(vMid - midX);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestKind = kind;
                }
            }

            if (bestKind is { } matchedKind && !candidates.ContainsKey(matchedKind))
            {
                candidates[matchedKind] = new CardSummaryCandidate(matchedKind, valueWord, val, pfx, sfx);
            }
        }
    }

    private static bool TryFindRowCardDateTokens(
        IReadOnlyList<WordRef> row,
        (double MinX, double MaxX) dateBounds,
        out List<WordRef> matchedTokens)
    {
        matchedTokens = [];
        var inCol = row
            .Where(w => OverlapsColumn(w.Box, dateBounds))
            .ToList();

        foreach (var w in inCol)
        {
            if (IsCardDateLike(w.Box.Text))
            {
                matchedTokens.Add(w);
                return true;
            }
        }

        // Handle space-separated dates such as "14 Aug 26", "14 Aug 2026", or "14 Aug'26".
        for (var i = 0; i + 1 < inCol.Count; i++)
        {
            var day = TrimEdgePunctuation(inCol[i].Box.Text);
            if (!DayDigitsRegex().IsMatch(day))
            {
                continue;
            }

            var mid = TrimEdgePunctuation(inCol[i + 1].Box.Text);
            if (MonthNameRegex().IsMatch(mid))
            {
                matchedTokens.Add(inCol[i]);
                matchedTokens.Add(inCol[i + 1]);
                if (i + 2 < inCol.Count)
                {
                    var yr = TrimEdgePunctuation(inCol[i + 2].Box.Text).TrimStart('\'');
                    if (YearDigitsRegex().IsMatch(yr))
                    {
                        matchedTokens.Add(inCol[i + 2]);
                    }
                }

                return true;
            }

            if (MonthAndYearRegex().IsMatch(mid))
            {
                matchedTokens.Add(inCol[i]);
                matchedTokens.Add(inCol[i + 1]);
                return true;
            }
        }

        return false;
    }

    private static void TryCollectVerticalCardSummary(
        IReadOnlyList<WordRef> row,
        Dictionary<SummaryFieldKind, CardSummaryCandidate> candidates)
    {
        if (row.Any(w => IsCardDateLike(w.Box.Text)))
        {
            return;
        }

        var rowText = string.Join(" ", row.Select(static w => w.Box.Text));
        SummaryFieldKind? kind = null;
        if (rowText.Contains("Previous Balance", StringComparison.OrdinalIgnoreCase)
            || rowText.Contains("Opening Balance", StringComparison.OrdinalIgnoreCase))
        {
            kind = SummaryFieldKind.Opening;
        }
        else if (rowText.Contains("Total Amount Due", StringComparison.OrdinalIgnoreCase)
            || rowText.Contains("Total Payment Due", StringComparison.OrdinalIgnoreCase)
            || rowText.Contains("Closing Balance", StringComparison.OrdinalIgnoreCase))
        {
            kind = SummaryFieldKind.ClosingTotalDue;
        }
        else if (rowText.Contains("Total Purchases", StringComparison.OrdinalIgnoreCase)
            || rowText.Contains("Purchases & Other Charges", StringComparison.OrdinalIgnoreCase))
        {
            kind = SummaryFieldKind.PurchasesDebits;
        }
        else if (rowText.Contains("Total Payments", StringComparison.OrdinalIgnoreCase)
            || rowText.Contains("Payments & Credits", StringComparison.OrdinalIgnoreCase))
        {
            kind = SummaryFieldKind.PaymentsCredits;
        }

        if (kind is not { } resolvedKind || candidates.ContainsKey(resolvedKind))
        {
            return;
        }

        for (var i = row.Count - 1; i >= 0; i--)
        {
            if (TryParseMoneyWithAffixes(row[i].Box.Text, out var val, out var pfx, out var sfx))
            {
                candidates[resolvedKind] = new CardSummaryCandidate(resolvedKind, row[i], val, pfx, sfx);
                break;
            }
        }
    }

    private static bool TryParseMoneyWithAffixes(
        string text,
        out decimal amount,
        out string prefix,
        out string suffix)
    {
        amount = 0m;
        prefix = string.Empty;
        suffix = string.Empty;

        var trimmed = text.Trim();
        var match = AffixedMoneyDecimalRegex().Match(trimmed);
        if (!match.Success)
        {
            return false;
        }

        prefix = match.Groups["pfx"].Value;
        suffix = match.Groups["sfx"].Value;
        var numeric = match.Groups["num"].Value.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(
            numeric,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out amount);
    }

    private static string FormatMoneyWithAffixes(
        decimal amount,
        string originalRaw,
        string prefix,
        string suffix)
    {
        var trimmed = originalRaw.Trim();
        var numSample = trimmed;
        if (prefix.Length > 0 && numSample.StartsWith(prefix, StringComparison.Ordinal))
        {
            numSample = numSample[prefix.Length..];
        }

        if (suffix.Length > 0 && numSample.EndsWith(suffix, StringComparison.Ordinal))
        {
            numSample = numSample[..^suffix.Length];
        }

        return prefix + FormatMoneyLikeOriginal(amount, numSample) + suffix;
    }

    private static bool IsCardDateLike(string token)
    {
        if (IsDateLike(token))
        {
            return true;
        }

        var trimmed = TrimEdgePunctuation(token);
        return CardNumericDateRegex().IsMatch(trimmed);
    }

    [GeneratedRegex(@"^(?<pfx>(?:₹|Rs\.?|INR|`|Á)?)(?<num>-?(?:\d{1,3}(?:,\d{2,3})*|\d+)\.\d{2})(?<sfx>(?:Cr|Dr|CR|DR|C|D)?)$", RegexOptions.CultureInvariant)]
    private static partial Regex AffixedMoneyDecimalRegex();

    [GeneratedRegex(@"^(?:0?[1-9]|[12]\d|3[01])[/\-.](?:0?[1-9]|1[0-2])[/\-.](?:\d{2}|\d{4})$", RegexOptions.CultureInvariant)]
    private static partial Regex CardNumericDateRegex();

    [GeneratedRegex(@"^(?:0?[1-9]|[12]\d|3[01])$", RegexOptions.CultureInvariant)]
    private static partial Regex DayDigitsRegex();

    [GeneratedRegex(@"^(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MonthNameRegex();

    [GeneratedRegex(@"^(?:\d{2}|\d{4})$", RegexOptions.CultureInvariant)]
    private static partial Regex YearDigitsRegex();

    [GeneratedRegex(@"^(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Sept|Oct|Nov|Dec)[/\-'](?:\d{2}|\d{4})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MonthAndYearRegex();
}
