using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class StatementLineDeriverTests
{
    private static readonly DerivedSystemContext SystemCtx = new(
        UnclassifiedCategoryId: 1,
        SalaryClearingAccountId: 2,
        CardPaymentsInTransitAccountId: 3,
        TransfersInTransitAccountId: 4);

    private static readonly DerivedCategoryRef Groceries = new(11, CategoryKinds.Expense, "Groceries", Buckets.Need);
    private static readonly DerivedCategoryRef DiningOut = new(22, CategoryKinds.Expense, "Dining out", Buckets.Want);
    private static readonly DerivedCategoryRef Salary = new(3, CategoryKinds.Income, "Salary", Buckets.None);
    private static readonly DerivedCategoryRef Tds = new(8, CategoryKinds.Tax, "Income tax (TDS)", Buckets.None);

    [Fact]
    public void Spend_with_splits_and_money_lent_sums_to_zero()
    {
        var input = new StatementLineDeriveInput(
            StatementLineId: 100,
            AccountId: 10,
            AccountKind: AccountKinds.Savings,
            PostingDate: new DateOnly(2026, 11, 5),
            LineAmount: Money.FromDecimal(1200.00m),
            Direction: LineDirections.Debit,
            LineDescription: "Dinner split",
            EffectiveEntryKind: EntryKinds.Spend,
            Category: null,
            BucketOverride: null,
            Splits:
            [
                new DerivedSplitInput(DiningOut, null, Money.FromDecimal(500.00m), Buckets.Need),
                new DerivedSplitInput(Groceries, null, Money.FromDecimal(300.00m), null),
                new DerivedSplitInput(null, new DerivedAccountRef(14, AccountKinds.MoneyLent), Money.FromDecimal(400.00m), null),
            ],
            System: SystemCtx);

        var built = StatementLineDeriver.Derive(input);

        built.Kind.ShouldBe(EntryKinds.Spend);
        built.Postings.Count.ShouldBe(4);
        Money.Sum(built.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);
        built.Postings[0].Amount.ShouldBe(Money.FromDecimal(-1200.00m));
        built.Postings[1].BucketOverride.ShouldBe(Buckets.Need);
        built.Postings[2].BucketOverride.ShouldBeNull();
        built.Postings[3].Target.ShouldBe(new PostingTarget.Account(14, AccountKinds.MoneyLent));
    }

    [Fact]
    public void Income_refund_tax_card_payment_and_transfer_all_balance_to_zero()
    {
        var income = StatementLineDeriver.Derive(new StatementLineDeriveInput(
            1, 10, AccountKinds.Savings, new DateOnly(2026, 11, 1),
            Money.FromDecimal(50000.00m), LineDirections.Credit, "Payroll",
            EntryKinds.Income, Salary, null, [], SystemCtx));
        income.Kind.ShouldBe(EntryKinds.Income);
        Money.Sum(income.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);

        var refund = StatementLineDeriver.Derive(new StatementLineDeriveInput(
            2, 10, AccountKinds.Savings, new DateOnly(2026, 11, 2),
            Money.FromDecimal(350.00m), LineDirections.Credit, "Merchant refund",
            EntryKinds.Refund, DiningOut, null, [], SystemCtx));
        refund.Kind.ShouldBe(EntryKinds.Refund);
        Money.Sum(refund.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);

        var taxSpend = StatementLineDeriver.Derive(new StatementLineDeriveInput(
            3, 10, AccountKinds.Savings, new DateOnly(2026, 11, 3),
            Money.FromDecimal(1500.00m), LineDirections.Debit, "Tax payment",
            null, Tds, null, [], SystemCtx));
        taxSpend.Kind.ShouldBe(EntryKinds.Spend);
        Money.Sum(taxSpend.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);

        var cardPay = StatementLineDeriver.Derive(new StatementLineDeriveInput(
            4, 10, AccountKinds.Savings, new DateOnly(2026, 11, 4),
            Money.FromDecimal(9000.00m), LineDirections.Debit, "CRED Bill",
            EntryKinds.CardPayment, null, null, [], SystemCtx));
        cardPay.Kind.ShouldBe(EntryKinds.CardPayment);
        Money.Sum(cardPay.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);
        cardPay.Postings[1].Target.ShouldBe(new PostingTarget.Account(SystemCtx.CardPaymentsInTransitAccountId, AccountKinds.Clearing));

        var transfer = StatementLineDeriver.Derive(new StatementLineDeriveInput(
            5, 10, AccountKinds.Savings, new DateOnly(2026, 11, 5),
            Money.FromDecimal(2500.00m), LineDirections.Debit, "Self transfer",
            EntryKinds.Transfer, null, null, [], SystemCtx));
        transfer.Kind.ShouldBe(EntryKinds.Transfer);
        Money.Sum(transfer.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);
        transfer.Postings[1].Target.ShouldBe(new PostingTarget.Account(SystemCtx.TransfersInTransitAccountId, AccountKinds.Clearing));
    }

    [Fact]
    public void Unclassified_entry_posts_to_unclassified_category()
    {
        var built = StatementLineDeriver.Derive(new StatementLineDeriveInput(
            6, 10, AccountKinds.Savings, new DateOnly(2026, 11, 6),
            Money.FromDecimal(199.00m), LineDirections.Debit, "UPI UNKNOWN",
            null, null, null, [], SystemCtx));

        built.Kind.ShouldBe(EntryKinds.Unclassified);
        Money.Sum(built.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);
        built.Postings[1].Target.ShouldBe(new PostingTarget.Category(SystemCtx.UnclassifiedCategoryId, CategoryKinds.Suspense, SystemNames.UnclassifiedCategory));
    }

    [Fact]
    public void Credit_with_account_and_income_splits_resolves_and_derives_as_transfer()
    {
        var interest = new DerivedCategoryRef(4, CategoryKinds.Income, "Interest", Buckets.None);
        var rdAccount = new DerivedAccountRef(15, AccountKinds.Rd);

        var input = new StatementLineDeriveInput(
            StatementLineId: 201,
            AccountId: 10,
            AccountKind: AccountKinds.Savings,
            PostingDate: new DateOnly(2026, 10, 1),
            LineAmount: Money.FromDecimal(53000.00m),
            Direction: LineDirections.Credit,
            LineDescription: "RD MATURITY CREDIT",
            EffectiveEntryKind: null,
            Category: null,
            BucketOverride: null,
            Splits:
            [
                new DerivedSplitInput(null, rdAccount, Money.FromDecimal(50000.00m), null),
                new DerivedSplitInput(interest, null, Money.FromDecimal(3000.00m), null),
            ],
            System: SystemCtx);

        StatementLineDeriver.ResolveEntryKind(input).ShouldBe(EntryKinds.Transfer);

        var built = StatementLineDeriver.Derive(input);
        built.Kind.ShouldBe(EntryKinds.Transfer);
        built.Postings.Count.ShouldBe(3);
        Money.Sum(built.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);
        built.Postings[0].Target.ShouldBe(new PostingTarget.Account(10, AccountKinds.Savings));
        built.Postings[0].Amount.ShouldBe(Money.FromDecimal(53000.00m));
        built.Postings[1].Target.ShouldBe(new PostingTarget.Account(15, AccountKinds.Rd));
        built.Postings[1].Amount.ShouldBe(Money.FromDecimal(-50000.00m));
        built.Postings[2].Target.ShouldBe(new PostingTarget.Category(4, CategoryKinds.Income, "Interest"));
        built.Postings[2].Amount.ShouldBe(Money.FromDecimal(-3000.00m));

        // Existing debit split [expense, money_lent] still resolves as Spend.
        var debitMixedInput = new StatementLineDeriveInput(
            StatementLineId: 202,
            AccountId: 10,
            AccountKind: AccountKinds.Savings,
            PostingDate: new DateOnly(2026, 10, 2),
            LineAmount: Money.FromDecimal(1000.00m),
            Direction: LineDirections.Debit,
            LineDescription: "Dinner split",
            EffectiveEntryKind: null,
            Category: null,
            BucketOverride: null,
            Splits:
            [
                new DerivedSplitInput(DiningOut, null, Money.FromDecimal(600.00m), null),
                new DerivedSplitInput(null, new DerivedAccountRef(14, AccountKinds.MoneyLent), Money.FromDecimal(400.00m), null),
            ],
            System: SystemCtx);

        StatementLineDeriver.ResolveEntryKind(debitMixedInput).ShouldBe(EntryKinds.Spend);
    }
}
