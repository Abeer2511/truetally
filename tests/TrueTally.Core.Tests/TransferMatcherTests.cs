using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class TransferMatcherTests
{
    [Fact]
    public void Matches_same_upi_ref_as_confirmed_and_window_as_suggested_and_skips_rejected()
    {
        var sbiOutUpi = new TransferCandidateLine(
            1, 4, new string('1', 64), new DateOnly(2026, 11, 5), Money.FromDecimal(5000.00m),
            LineDirections.Debit, Channels.Upi, "689857693934", EntryKinds.Transfer, false);
        var axisInUpi = new TransferCandidateLine(
            2, 5, new string('2', 64), new DateOnly(2026, 11, 5), Money.FromDecimal(5000.00m),
            LineDirections.Credit, Channels.Upi, "689857693934", EntryKinds.Unclassified, false);

        var sbiOutNeft = new TransferCandidateLine(
            3, 4, new string('3', 64), new DateOnly(2026, 11, 8), Money.FromDecimal(12000.00m),
            LineDirections.Debit, Channels.Neft, "NEFT1", EntryKinds.Transfer, false);
        var axisInNeft = new TransferCandidateLine(
            4, 5, new string('4', 64), new DateOnly(2026, 11, 10), Money.FromDecimal(12000.00m),
            LineDirections.Credit, Channels.Neft, "NEFT2", EntryKinds.Unclassified, false);

        var cardPayOut = new TransferCandidateLine(
            5, 4, new string('5', 64), new DateOnly(2026, 11, 12), Money.FromDecimal(9500.00m),
            LineDirections.Debit, Channels.Upi, "999999999999", EntryKinds.CardPayment, false);

        var links = TransferMatcher.Match(
            [sbiOutUpi, axisInUpi, sbiOutNeft, axisInNeft, cardPayOut],
            []);

        links.Count.ShouldBe(3);

        var upiLink = links.Single(l => l.FromLineKey == sbiOutUpi.LineKey);
        upiLink.State.ShouldBe(TransferStates.Confirmed);
        upiLink.MatchedOn.ShouldBe(TransferMatchedOn.UpiRef);
        upiLink.ToAccountId.ShouldBe(5);

        var windowLink = links.Single(l => l.FromLineKey == sbiOutNeft.LineKey);
        windowLink.State.ShouldBe(TransferStates.Suggested);
        windowLink.MatchedOn.ShouldBe(TransferMatchedOn.Window);
        windowLink.ToAccountId.ShouldBe(5);

        var unmatchedCard = links.Single(l => l.FromLineKey == cardPayOut.LineKey);
        unmatchedCard.Kind.ShouldBe(TransferKinds.CardPayment);
        unmatchedCard.State.ShouldBe(TransferStates.Unmatched);
        unmatchedCard.ToAccountId.ShouldBeNull();

        // Rejecting the window pair suppresses it permanently; outflow becomes unmatched instead.
        var afterReject = TransferMatcher.Match(
            [sbiOutNeft, axisInNeft],
            [new ExistingTransferLinkPair(4, sbiOutNeft.LineKey, 5, axisInNeft.LineKey, TransferStates.Rejected)]);
        afterReject.Single().State.ShouldBe(TransferStates.Unmatched);
    }
}
