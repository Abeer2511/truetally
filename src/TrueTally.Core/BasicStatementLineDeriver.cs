namespace TrueTally.Core;

/// <summary>
/// Builds default derived entries for newly imported statement lines (architecture §4.4, D-055).
/// </summary>
public static class BasicStatementLineDeriver
{
    public const int MaxEntryDescriptionLength = 200;

    public static BuiltEntry BuildUnclassifiedEntry(
        long statementLineId,
        int accountId,
        string accountKind,
        int unclassifiedCategoryId,
        DateOnly postingDate,
        Money lineAmount,
        string direction,
        string lineDescription)
    {
        var safeDescription = string.IsNullOrWhiteSpace(lineDescription)
            ? SystemNames.UnclassifiedCategory
            : lineDescription.Trim();

        if (safeDescription.Length > MaxEntryDescriptionLength)
        {
            safeDescription = safeDescription[..MaxEntryDescriptionLength].TrimEnd();
        }

        var accountPosting = LedgerSignConventions.StatementLineAccountPosting(lineAmount, direction);
        var suspensePosting = LedgerSignConventions.StatementLineSuspensePosting(lineAmount, direction);

        return EntryBuilder
            .Create(postingDate, EntryKinds.Unclassified, EntryOrigins.Derived, safeDescription)
            .WithSourceLine(statementLineId)
            .AddAccountPosting(accountId, accountKind, accountPosting)
            .AddCategoryPosting(
                unclassifiedCategoryId,
                CategoryKinds.Suspense,
                SystemNames.UnclassifiedCategory,
                suspensePosting)
            .Build();
    }
}
