using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class LedgerSignConventionsTests
{
    [Theory]
    [InlineData(AccountKinds.Savings, true, false, false)]
    [InlineData(AccountKinds.MoneyLent, true, false, false)]
    [InlineData(AccountKinds.UsBroker, true, false, false)]
    [InlineData(AccountKinds.CreditCard, false, true, false)]
    [InlineData(AccountKinds.Loan, false, true, false)]
    [InlineData(AccountKinds.Clearing, false, false, true)]
    public void Account_kinds_map_to_asset_liability_or_clearing(
        string kind, bool isAsset, bool isLiability, bool isClearing)
    {
        LedgerSignConventions.IsAssetAccountKind(kind).ShouldBe(isAsset);
        LedgerSignConventions.IsLiabilityAccountKind(kind).ShouldBe(isLiability);
        LedgerSignConventions.IsClearingAccountKind(kind).ShouldBe(isClearing);
    }

    [Fact]
    public void Statement_line_directions_follow_D052_sign_convention()
    {
        var amount = Money.Parse("500.00");

        LedgerSignConventions.StatementLineAccountPosting(amount, LineDirections.Debit)
            .ShouldBe(Money.Parse("-500.00"));
        LedgerSignConventions.StatementLineAccountPosting(amount, LineDirections.Credit)
            .ShouldBe(Money.Parse("500.00"));

        LedgerSignConventions.StatementLineSuspensePosting(amount, LineDirections.Debit)
            .ShouldBe(Money.Parse("500.00"));
        LedgerSignConventions.StatementLineSuspensePosting(amount, LineDirections.Credit)
            .ShouldBe(Money.Parse("-500.00"));
    }

    [Fact]
    public void Opening_balance_equity_posting_balances_assets_and_liabilities()
    {
        var bankOpening = Money.Parse("41250.00");
        (bankOpening + LedgerSignConventions.OpeningBalanceEquityPosting(bankOpening))
            .ShouldBe(Money.Zero);

        var cardOwing = Money.Parse("-12500.00");
        LedgerSignConventions.OpeningBalanceEquityPosting(cardOwing).ShouldBe(Money.Parse("12500.00"));
        (cardOwing + LedgerSignConventions.OpeningBalanceEquityPosting(cardOwing))
            .ShouldBe(Money.Zero);
    }

    [Fact]
    public void Statement_line_helpers_reject_non_positive_amounts_and_bad_directions()
    {
        Should.Throw<ArgumentOutOfRangeException>(() =>
            LedgerSignConventions.StatementLineAccountPosting(Money.Zero, LineDirections.Debit));
        Should.Throw<ArgumentOutOfRangeException>(() =>
            LedgerSignConventions.StatementLineAccountPosting(Money.Parse("-10.00"), LineDirections.Debit));
        Should.Throw<ArgumentException>(() =>
            LedgerSignConventions.StatementLineAccountPosting(Money.Parse("10.00"), "X"));
    }
}
