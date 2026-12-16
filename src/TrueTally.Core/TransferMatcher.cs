namespace TrueTally.Core;

public sealed record TransferCandidateLine(
    long LineId,
    int AccountId,
    string LineKey,
    DateOnly PostingDate,
    Money Amount,
    string Direction,
    string Channel,
    string? Reference,
    string EffectiveEntryKind,
    bool HasManualSpendOrIncomeLabel,
    bool HasDirectAccountTarget = false,
    bool IsLrsAccount = false);

public sealed record ExistingTransferLinkPair(
    int FromAccountId,
    string FromLineKey,
    int? ToAccountId,
    string? ToLineKey,
    string State);

public sealed record ProposedTransferLink(
    string Kind,
    int FromAccountId,
    string FromLineKey,
    int? ToAccountId,
    string? ToLineKey,
    string State,
    string? MatchedOn);

/// <summary>
/// Deterministic transfer matcher (architecture §4.5, S3-06):
/// UPI ref match first (confirmed), then equal-amount date-window match (suggested), else unmatched.
/// Rejected pairs are never suggested again.
/// </summary>
public static class TransferMatcher
{
    public const int DefaultWindowDays = 3;
    public const int CardPaymentWindowDays = 45;
    public const int UpiRefWindowDays = 7;

    public static IReadOnlyList<ProposedTransferLink> Match(
        IEnumerable<TransferCandidateLine> allLines,
        IEnumerable<ExistingTransferLinkPair> existingLinks)
    {
        ArgumentNullException.ThrowIfNull(allLines);
        ArgumentNullException.ThrowIfNull(existingLinks);

        var lines = allLines.ToList();
        var existing = existingLinks.ToList();

        var rejectedPairs = new HashSet<(int FromAcc, string FromKey, int ToAcc, string ToKey)>();
        var confirmedFrom = new HashSet<(int Acc, string Key)>();
        var confirmedTo = new HashSet<(int Acc, string Key)>();

        foreach (var link in existing)
        {
            if (link.State == TransferStates.Rejected
                && link.ToAccountId is int rejToAcc
                && link.ToLineKey is { } rejToKey)
            {
                rejectedPairs.Add((link.FromAccountId, link.FromLineKey, rejToAcc, rejToKey));
            }
            else if (link.State == TransferStates.Confirmed)
            {
                confirmedFrom.Add((link.FromAccountId, link.FromLineKey));
                if (link.ToAccountId is int confToAcc && link.ToLineKey is { } confToKey)
                {
                    confirmedTo.Add((confToAcc, confToKey));
                }
            }
        }

        var outflows = lines
            .Where(l =>
                l.Direction == LineDirections.Debit
                && !l.HasDirectAccountTarget
                && l.EffectiveEntryKind is EntryKinds.Transfer or EntryKinds.CardPayment or EntryKinds.Investment
                && !confirmedFrom.Contains((l.AccountId, l.LineKey)))
            .OrderBy(static l => l.PostingDate)
            .ThenBy(static l => l.LineId)
            .ToList();

        var inflows = lines
            .Where(l =>
                l.Direction == LineDirections.Credit
                && !l.HasManualSpendOrIncomeLabel
                && !confirmedTo.Contains((l.AccountId, l.LineKey)))
            .OrderBy(static l => l.PostingDate)
            .ThenBy(static l => l.LineId)
            .ToList();

        var claimedInflows = new HashSet<(int Acc, string Key)>(confirmedTo);
        var proposals = new List<ProposedTransferLink>();

        foreach (var outflow in outflows)
        {
            var defaultTransferKind = outflow.IsLrsAccount
                ? TransferKinds.Lrs
                : outflow.EffectiveEntryKind switch
                {
                    EntryKinds.CardPayment => TransferKinds.CardPayment,
                    EntryKinds.Investment => TransferKinds.Investment,
                    _ => TransferKinds.OwnAccount,
                };

            var eligibleInflows = inflows
                .Where(inflow =>
                    inflow.AccountId != outflow.AccountId
                    && inflow.Amount == outflow.Amount
                    && !claimedInflows.Contains((inflow.AccountId, inflow.LineKey))
                    && !rejectedPairs.Contains((outflow.AccountId, outflow.LineKey, inflow.AccountId, inflow.LineKey)))
                .ToList();

            // 1. Same UPI reference on another account -> confirmed (if unique) or suggested (if ambiguous).
            if (outflow.Channel == Channels.Upi && !string.IsNullOrWhiteSpace(outflow.Reference))
            {
                var upiMatches = eligibleInflows
                    .Where(inflow =>
                        !string.IsNullOrWhiteSpace(inflow.Reference)
                        && string.Equals(inflow.Reference, outflow.Reference, StringComparison.OrdinalIgnoreCase)
                        && Math.Abs(inflow.PostingDate.DayNumber - outflow.PostingDate.DayNumber) <= UpiRefWindowDays)
                    .ToList();

                if (upiMatches.Count == 1)
                {
                    var match = upiMatches[0];
                    var kind = ResolvePairKind(defaultTransferKind, outflow, match);
                    claimedInflows.Add((match.AccountId, match.LineKey));
                    proposals.Add(new ProposedTransferLink(
                        Kind: kind,
                        FromAccountId: outflow.AccountId,
                        FromLineKey: outflow.LineKey,
                        ToAccountId: match.AccountId,
                        ToLineKey: match.LineKey,
                        State: TransferStates.Confirmed,
                        MatchedOn: TransferMatchedOn.UpiRef));
                    continue;
                }

                if (upiMatches.Count > 1)
                {
                    foreach (var match in upiMatches)
                    {
                        var kind = ResolvePairKind(defaultTransferKind, outflow, match);
                        proposals.Add(new ProposedTransferLink(
                            Kind: kind,
                            FromAccountId: outflow.AccountId,
                            FromLineKey: outflow.LineKey,
                            ToAccountId: match.AccountId,
                            ToLineKey: match.LineKey,
                            State: TransferStates.Suggested,
                            MatchedOn: TransferMatchedOn.UpiRef));
                    }

                    continue;
                }
            }

            // 2. Equal amount within window for that account pair -> suggested.
            var windowDays = defaultTransferKind == TransferKinds.CardPayment
                ? CardPaymentWindowDays
                : DefaultWindowDays;

            var windowMatches = eligibleInflows
                .Where(inflow => Math.Abs(inflow.PostingDate.DayNumber - outflow.PostingDate.DayNumber) <= windowDays)
                .ToList();

            if (windowMatches.Count > 0)
            {
                foreach (var match in windowMatches)
                {
                    var kind = ResolvePairKind(defaultTransferKind, outflow, match);
                    proposals.Add(new ProposedTransferLink(
                        Kind: kind,
                        FromAccountId: outflow.AccountId,
                        FromLineKey: outflow.LineKey,
                        ToAccountId: match.AccountId,
                        ToLineKey: match.LineKey,
                        State: TransferStates.Suggested,
                        MatchedOn: TransferMatchedOn.Window));
                }

                continue;
            }

            // 3. Nothing found -> unmatched ("waiting for the other side").
            proposals.Add(new ProposedTransferLink(
                Kind: defaultTransferKind,
                FromAccountId: outflow.AccountId,
                FromLineKey: outflow.LineKey,
                ToAccountId: null,
                ToLineKey: null,
                State: TransferStates.Unmatched,
                MatchedOn: null));
        }

        return proposals;
    }

    private static string ResolvePairKind(string defaultTransferKind, TransferCandidateLine outflow, TransferCandidateLine inflow) =>
        outflow.IsLrsAccount || inflow.IsLrsAccount ? TransferKinds.Lrs : defaultTransferKind;
}
