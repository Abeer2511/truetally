namespace TrueTally.Core;

/// <summary>
/// Enforces D-052 sign conventions across accounts, categories, and statement lines.
/// </summary>
public static class LedgerSignConventions
{
    public static bool IsAssetAccountKind(string accountKind) => accountKind switch
    {
        AccountKinds.Savings or AccountKinds.Cash or AccountKinds.Epf or AccountKinds.Ppf
            or AccountKinds.Fd or AccountKinds.Rd or AccountKinds.Investment
            or AccountKinds.UsBroker or AccountKinds.MoneyLent => true,
        _ => false,
    };

    public static bool IsLiabilityAccountKind(string accountKind) =>
        accountKind is AccountKinds.CreditCard or AccountKinds.Loan;

    public static bool IsClearingAccountKind(string accountKind) =>
        accountKind == AccountKinds.Clearing;

    public static bool IsDebitNormalCategory(string categoryKind) =>
        categoryKind is CategoryKinds.Expense or CategoryKinds.Tax;

    public static bool IsCreditNormalCategory(string categoryKind) =>
        categoryKind is CategoryKinds.Income or CategoryKinds.Equity;

    public static Money StatementLineAccountPosting(Money lineAmount, string direction)
    {
        if (!lineAmount.IsPositive)
        {
            throw new ArgumentOutOfRangeException(nameof(lineAmount), "Statement line amounts must be strictly positive.");
        }

        return direction switch
        {
            LineDirections.Debit => -lineAmount,
            LineDirections.Credit => lineAmount,
            _ => throw new ArgumentException("Statement line direction must be 'D' or 'C'.", nameof(direction)),
        };
    }

    public static Money StatementLineSuspensePosting(Money lineAmount, string direction) =>
        -StatementLineAccountPosting(lineAmount, direction);

    public static Money OpeningBalanceEquityPosting(Money openingBalance) => -openingBalance;
}
