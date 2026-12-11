using Shouldly;
using TrueTally.Core;

namespace TrueTally.Core.Tests;

public sealed class EntryBuilderTests
{
    private static readonly DateOnly SampleDate = new(2026, 11, 15);

    [Fact]
    public void Build_refuses_unbalanced_or_too_few_postings()
    {
        var single = EntryBuilder.Create(SampleDate, EntryKinds.Spend, EntryOrigins.Derived, "Groceries")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("-100.00"));
        Should.Throw<InvalidOperationException>(() => single.Build());

        var unbalanced = EntryBuilder.Create(SampleDate, EntryKinds.Spend, EntryOrigins.Derived, "Groceries")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("-100.00"))
            .AddCategoryPosting(11, CategoryKinds.Expense, "Groceries", Money.Parse("99.00"));
        Should.Throw<InvalidOperationException>(() => unbalanced.Build());
    }

    [Fact]
    public void AddPosting_refuses_zero_amount()
    {
        var builder = EntryBuilder.Create(SampleDate, EntryKinds.Spend, EntryOrigins.Derived, "Zero check");
        Should.Throw<ArgumentException>(() =>
            builder.AddAccountPosting(1, AccountKinds.Savings, Money.Zero));
        Should.Throw<ArgumentException>(() =>
            builder.AddCategoryPosting(11, CategoryKinds.Expense, "Groceries", Money.Zero));
    }

    [Fact]
    public void Spend_allows_expense_tax_and_split_money_lent_postings()
    {
        var entry = EntryBuilder.Create(SampleDate, EntryKinds.Spend, EntryOrigins.Derived, "Dinner split")
            .WithSourceLine(42)
            .AddAccountPosting(1, AccountKinds.CreditCard, Money.Parse("-1000.00"))
            .AddCategoryPosting(22, CategoryKinds.Expense, "Dining out", Money.Parse("450.00"), Buckets.Want)
            .AddCategoryPosting(8, CategoryKinds.Tax, SystemNames.IncomeTaxCategory, Money.Parse("50.00"))
            .AddAccountPosting(9, AccountKinds.MoneyLent, Money.Parse("500.00"))
            .Build();

        entry.Kind.ShouldBe(EntryKinds.Spend);
        entry.Postings.Count.ShouldBe(4);
        Money.Sum(entry.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);
    }

    [Fact]
    public void Spend_rejects_invalid_posting_combinations()
    {
        var positiveBank = EntryBuilder.Create(SampleDate, EntryKinds.Spend, EntryOrigins.Derived, "Bad spend")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("-200.00"))
            .AddAccountPosting(2, AccountKinds.Savings, Money.Parse("100.00"))
            .AddCategoryPosting(11, CategoryKinds.Expense, "Groceries", Money.Parse("100.00"));
        Should.Throw<InvalidOperationException>(() => positiveBank.Build());

        var incomeCategoryInSpend = EntryBuilder.Create(SampleDate, EntryKinds.Spend, EntryOrigins.Derived, "Bad spend")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("-100.00"))
            .AddCategoryPosting(3, CategoryKinds.Income, SystemNames.SalaryCategory, Money.Parse("100.00"));
        Should.Throw<InvalidOperationException>(() => incomeCategoryInSpend.Build());

        var noCategory = EntryBuilder.Create(SampleDate, EntryKinds.Spend, EntryOrigins.Derived, "Bad spend")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("-100.00"))
            .AddAccountPosting(2, AccountKinds.MoneyLent, Money.Parse("100.00"));
        Should.Throw<InvalidOperationException>(() => noCategory.Build());
    }

    [Fact]
    public void Income_and_refund_enforce_sign_and_category_kind()
    {
        var income = EntryBuilder.Create(SampleDate, EntryKinds.Income, EntryOrigins.Derived, "Interest")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("250.00"))
            .AddCategoryPosting(4, CategoryKinds.Income, "Interest", Money.Parse("-250.00"))
            .Build();
        income.Kind.ShouldBe(EntryKinds.Income);

        var badIncomeWithExpense = EntryBuilder.Create(SampleDate, EntryKinds.Income, EntryOrigins.Derived, "Bad")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("250.00"))
            .AddCategoryPosting(11, CategoryKinds.Expense, "Groceries", Money.Parse("-250.00"));
        Should.Throw<InvalidOperationException>(() => badIncomeWithExpense.Build());

        var refund = EntryBuilder.Create(SampleDate, EntryKinds.Refund, EntryOrigins.Derived, "Order refund")
            .AddAccountPosting(1, AccountKinds.CreditCard, Money.Parse("499.00"))
            .AddCategoryPosting(24, CategoryKinds.Expense, "Shopping", Money.Parse("-499.00"))
            .Build();
        refund.Kind.ShouldBe(EntryKinds.Refund);

        var badRefundWithIncomeCategory = EntryBuilder.Create(SampleDate, EntryKinds.Refund, EntryOrigins.Derived, "Bad")
            .AddAccountPosting(1, AccountKinds.CreditCard, Money.Parse("499.00"))
            .AddCategoryPosting(4, CategoryKinds.Income, "Interest", Money.Parse("-499.00"));
        Should.Throw<InvalidOperationException>(() => badRefundWithIncomeCategory.Build());

        var salaryClearing = EntryBuilder.Create(SampleDate, EntryKinds.Income, EntryOrigins.Derived, "Employer payroll")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("85000.00"))
            .AddAccountPosting(2, AccountKinds.Clearing, Money.Parse("-85000.00"))
            .Build();
        salaryClearing.Kind.ShouldBe(EntryKinds.Income);
    }

    [Theory]
    [InlineData(EntryKinds.Transfer)]
    [InlineData(EntryKinds.CardPayment)]
    [InlineData(EntryKinds.Investment)]
    public void Account_only_kinds_accept_accounts_and_reject_categories(string kind)
    {
        var valid = EntryBuilder.Create(SampleDate, kind, EntryOrigins.Derived, "Move")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("-1000.00"))
            .AddAccountPosting(2, AccountKinds.Clearing, Money.Parse("1000.00"))
            .Build();
        valid.Kind.ShouldBe(kind);

        var withCategory = EntryBuilder.Create(SampleDate, kind, EntryOrigins.Derived, "Bad")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("-1000.00"))
            .AddCategoryPosting(11, CategoryKinds.Expense, "Groceries", Money.Parse("1000.00"));
        Should.Throw<InvalidOperationException>(() => withCategory.Build());
    }

    [Fact]
    public void Opening_balance_and_unclassified_require_their_system_categories()
    {
        var opening = EntryBuilder.Create(SampleDate, EntryKinds.OpeningBalance, EntryOrigins.Manual, "Opening")
            .AddAccountPosting(4, AccountKinds.Savings, Money.Parse("50000.00"))
            .AddCategoryPosting(2, CategoryKinds.Equity, SystemNames.OpeningBalanceCategory, Money.Parse("-50000.00"))
            .Build();
        opening.Kind.ShouldBe(EntryKinds.OpeningBalance);

        var badOpeningCategory = EntryBuilder.Create(SampleDate, EntryKinds.OpeningBalance, EntryOrigins.Manual, "Opening")
            .AddAccountPosting(4, AccountKinds.Savings, Money.Parse("50000.00"))
            .AddCategoryPosting(1, CategoryKinds.Suspense, SystemNames.UnclassifiedCategory, Money.Parse("-50000.00"));
        Should.Throw<InvalidOperationException>(() => badOpeningCategory.Build());

        var unclassified = EntryBuilder.Create(SampleDate, EntryKinds.Unclassified, EntryOrigins.Derived, "Unknown")
            .AddAccountPosting(4, AccountKinds.Savings, Money.Parse("-120.00"))
            .AddCategoryPosting(1, CategoryKinds.Suspense, SystemNames.UnclassifiedCategory, Money.Parse("120.00"))
            .Build();
        unclassified.Kind.ShouldBe(EntryKinds.Unclassified);

        var badUnclassifiedCategory = EntryBuilder.Create(SampleDate, EntryKinds.Unclassified, EntryOrigins.Derived, "Unknown")
            .AddAccountPosting(4, AccountKinds.Savings, Money.Parse("-120.00"))
            .AddCategoryPosting(11, CategoryKinds.Expense, "Groceries", Money.Parse("120.00"));
        Should.Throw<InvalidOperationException>(() => badUnclassifiedCategory.Build());
    }

    [Fact]
    public void Adjustment_requires_manual_origin_and_supports_fx_details()
    {
        var derivedAdjustment = EntryBuilder.Create(SampleDate, EntryKinds.Adjustment, EntryOrigins.Derived, "Adj")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("-10.00"))
            .AddCategoryPosting(11, CategoryKinds.Expense, "Groceries", Money.Parse("10.00"));
        Should.Throw<InvalidOperationException>(() => derivedAdjustment.Build());

        var fx = new FxDetails(100.000000m, "USD", 84.500000m, FxSources.Manual);
        var manualAdjustment = EntryBuilder.Create(SampleDate, EntryKinds.Adjustment, EntryOrigins.Manual, "FX adj")
            .Reverses(10)
            .AddAccountPosting(5, AccountKinds.UsBroker, Money.Parse("8450.00"), fx: fx)
            .AddCategoryPosting(2, CategoryKinds.Equity, SystemNames.OpeningBalanceCategory, Money.Parse("-8450.00"))
            .Build();

        manualAdjustment.Origin.ShouldBe(EntryOrigins.Manual);
        manualAdjustment.ReversesEntryId.ShouldBe(10);
        manualAdjustment.Postings[0].Fx.ShouldBe(fx);
    }

    [Fact]
    public void Transfer_accepts_credit_split_with_negative_income_and_enforces_rules()
    {
        var maturityTransfer = EntryBuilder.Create(SampleDate, EntryKinds.Transfer, EntryOrigins.Derived, "RD maturity")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("53000.00"))
            .AddAccountPosting(2, AccountKinds.Rd, Money.Parse("-50000.00"))
            .AddCategoryPosting(4, CategoryKinds.Income, "Interest", Money.Parse("-3000.00"))
            .Build();

        maturityTransfer.Kind.ShouldBe(EntryKinds.Transfer);
        maturityTransfer.Postings.Count.ShouldBe(3);
        Money.Sum(maturityTransfer.Postings.Select(static p => p.Amount)).ShouldBe(Money.Zero);

        // Rejects expense category in Transfer
        var transferWithExpense = EntryBuilder.Create(SampleDate, EntryKinds.Transfer, EntryOrigins.Derived, "Bad")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("53000.00"))
            .AddAccountPosting(2, AccountKinds.Rd, Money.Parse("-56000.00"))
            .AddCategoryPosting(11, CategoryKinds.Expense, "Groceries", Money.Parse("3000.00"));
        Should.Throw<InvalidOperationException>(() => transferWithExpense.Build());

        // Rejects positive income posting in Transfer
        var transferWithPositiveIncome = EntryBuilder.Create(SampleDate, EntryKinds.Transfer, EntryOrigins.Derived, "Bad")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("-50000.00"))
            .AddAccountPosting(2, AccountKinds.Rd, Money.Parse("47000.00"))
            .AddCategoryPosting(4, CategoryKinds.Income, "Interest", Money.Parse("3000.00"));
        Should.Throw<InvalidOperationException>(() => transferWithPositiveIncome.Build());

        // Rejects Transfer with income row but only one account posting
        var transferSingleAccount = EntryBuilder.Create(SampleDate, EntryKinds.Transfer, EntryOrigins.Derived, "Bad")
            .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("53000.00"))
            .AddCategoryPosting(4, CategoryKinds.Income, "Interest", Money.Parse("-53000.00"));
        Should.Throw<InvalidOperationException>(() => transferSingleAccount.Build());

        // Rejects Investment and CardPayment with any category (including negative income)
        foreach (var accountOnlyKind in new[] { EntryKinds.Investment, EntryKinds.CardPayment })
        {
            var bad = EntryBuilder.Create(SampleDate, accountOnlyKind, EntryOrigins.Derived, "Bad")
                .AddAccountPosting(1, AccountKinds.Savings, Money.Parse("53000.00"))
                .AddAccountPosting(2, AccountKinds.Rd, Money.Parse("-50000.00"))
                .AddCategoryPosting(4, CategoryKinds.Income, "Interest", Money.Parse("-3000.00"));
            Should.Throw<InvalidOperationException>(() => bad.Build());
        }
    }
}
