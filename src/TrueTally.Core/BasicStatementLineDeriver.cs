namespace TrueTally.Core;

/// <summary>
/// Builds default derived entries for newly imported statement lines (architecture §4.4, D-055).
/// </summary>
public static class BasicStatementLineDeriver
{
    public const int MaxEntryDescriptionLength = StatementLineDeriver.MaxEntryDescriptionLength;

    public static BuiltEntry BuildUnclassifiedEntry(
        long statementLineId,
        int accountId,
        string accountKind,
        int unclassifiedCategoryId,
        DateOnly postingDate,
        Money lineAmount,
        string direction,
        string lineDescription) =>
        StatementLineDeriver.Derive(new StatementLineDeriveInput(
            StatementLineId: statementLineId,
            AccountId: accountId,
            AccountKind: accountKind,
            PostingDate: postingDate,
            LineAmount: lineAmount,
            Direction: direction,
            LineDescription: lineDescription,
            EffectiveEntryKind: EntryKinds.Unclassified,
            Category: null,
            BucketOverride: null,
            Splits: [],
            System: new DerivedSystemContext(
                UnclassifiedCategoryId: unclassifiedCategoryId,
                SalaryClearingAccountId: 0,
                CardPaymentsInTransitAccountId: 0,
                TransfersInTransitAccountId: 0)));
}
