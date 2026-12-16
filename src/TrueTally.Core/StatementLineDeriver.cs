namespace TrueTally.Core;

public sealed record DerivedAccountRef(int Id, string Kind);

public sealed record DerivedCategoryRef(
    int Id,
    string Kind,
    string Name,
    string DefaultBucket);

public sealed record DerivedSystemContext(
    int UnclassifiedCategoryId,
    int SalaryClearingAccountId,
    int CardPaymentsInTransitAccountId,
    int TransfersInTransitAccountId);

public sealed record DerivedSplitInput(
    DerivedCategoryRef? Category,
    DerivedAccountRef? Account,
    Money Amount,
    string? BucketOverride);

public sealed record StatementLineDeriveInput(
    long StatementLineId,
    int AccountId,
    string AccountKind,
    DateOnly PostingDate,
    Money LineAmount,
    string Direction,
    string LineDescription,
    string? EffectiveEntryKind,
    DerivedCategoryRef? Category,
    string? BucketOverride,
    IReadOnlyList<DerivedSplitInput> Splits,
    DerivedSystemContext System,
    bool UseSalaryClearing = false,
    Money? InrOverrideAmount = null,
    FxDetails? AccountFx = null);

/// <summary>
/// Builds the balanced derived ledger entry for a statement line from its effective classification (architecture §4.4, D-055).
/// </summary>
public static class StatementLineDeriver
{
    public const int MaxEntryDescriptionLength = 200;

    public static BuiltEntry Derive(StatementLineDeriveInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Splits);
        ArgumentNullException.ThrowIfNull(input.System);

        var safeDescription = TruncateDescription(input.LineDescription);
        var effectiveAmount = input.InrOverrideAmount ?? input.LineAmount;
        var accountPosting = LedgerSignConventions.StatementLineAccountPosting(effectiveAmount, input.Direction);
        var effectiveKind = ResolveEntryKind(input);

        var builder = EntryBuilder
            .Create(input.PostingDate, effectiveKind, EntryOrigins.Derived, safeDescription)
            .WithSourceLine(input.StatementLineId)
            .AddAccountPosting(input.AccountId, input.AccountKind, accountPosting, fx: input.AccountFx);

        switch (effectiveKind)
        {
            case EntryKinds.Unclassified:
                builder.AddCategoryPosting(
                    input.System.UnclassifiedCategoryId,
                    CategoryKinds.Suspense,
                    SystemNames.UnclassifiedCategory,
                    -accountPosting);
                break;

            case EntryKinds.CardPayment:
                builder.AddAccountPosting(
                    input.System.CardPaymentsInTransitAccountId,
                    AccountKinds.Clearing,
                    -accountPosting);
                break;

            case EntryKinds.Transfer:
                AddTransferCounterPostings(builder, input, accountPosting, input.System.TransfersInTransitAccountId);
                break;

            case EntryKinds.Investment:
                AddAccountOnlyCounterPostings(builder, input, accountPosting, input.System.TransfersInTransitAccountId);
                break;

            case EntryKinds.Spend:
                if (input.Splits.Count > 0)
                {
                    foreach (var split in input.Splits)
                    {
                        if (split.Category is { } category)
                        {
                            builder.AddCategoryPosting(
                                category.Id,
                                category.Kind,
                                category.Name,
                                split.Amount,
                                ResolveBucketOverride(category, split.BucketOverride));
                        }
                        else if (split.Account is { } splitAccount)
                        {
                            builder.AddAccountPosting(splitAccount.Id, splitAccount.Kind, split.Amount);
                        }
                        else
                        {
                            throw new InvalidOperationException("Split must target a category or account.");
                        }
                    }
                }
                else if (input.Category is { } category)
                {
                    builder.AddCategoryPosting(
                        category.Id,
                        category.Kind,
                        category.Name,
                        effectiveAmount,
                        ResolveBucketOverride(category, input.BucketOverride));
                }
                else
                {
                    throw new InvalidOperationException("Spend classification requires a category or splits.");
                }

                break;

            case EntryKinds.Income:
                if (input.Splits.Count > 0)
                {
                    foreach (var split in input.Splits)
                    {
                        if (split.Category is not { } category)
                        {
                            throw new InvalidOperationException("Income splits must target an income category.");
                        }

                        builder.AddCategoryPosting(
                            category.Id,
                            category.Kind,
                            category.Name,
                            -split.Amount);
                    }
                }
                else if (input.UseSalaryClearing && input.Direction == LineDirections.Credit)
                {
                    builder.AddAccountPosting(
                        input.System.SalaryClearingAccountId,
                        AccountKinds.Clearing,
                        -effectiveAmount);
                }
                else if (input.Category is { } category)
                {
                    builder.AddCategoryPosting(
                        category.Id,
                        category.Kind,
                        category.Name,
                        -effectiveAmount);
                }
                else
                {
                    throw new InvalidOperationException("Income classification requires an income category or splits.");
                }

                break;

            case EntryKinds.Refund:
                if (input.Splits.Count > 0)
                {
                    foreach (var split in input.Splits)
                    {
                        if (split.Category is not { } category)
                        {
                            throw new InvalidOperationException("Refund splits must target an expense category.");
                        }

                        builder.AddCategoryPosting(
                            category.Id,
                            category.Kind,
                            category.Name,
                            -split.Amount,
                            ResolveBucketOverride(category, split.BucketOverride));
                    }
                }
                else if (input.Category is { } category)
                {
                    builder.AddCategoryPosting(
                        category.Id,
                        category.Kind,
                        category.Name,
                        -effectiveAmount,
                        ResolveBucketOverride(category, input.BucketOverride));
                }
                else
                {
                    throw new InvalidOperationException("Refund classification requires an expense category or splits.");
                }

                break;

            default:
                throw new InvalidOperationException($"Unsupported derived entry kind '{effectiveKind}'.");
        }

        return builder.Build();
    }

    public static string ResolveEntryKind(StatementLineDeriveInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!string.IsNullOrWhiteSpace(input.EffectiveEntryKind))
        {
            return input.EffectiveEntryKind;
        }

        if (input.Splits.Count > 0)
        {
            var hasAccountSplit = input.Splits.Any(static s => s.Account is not null);
            var hasCategorySplit = input.Splits.Any(static s => s.Category is not null);
            if (input.Direction == LineDirections.Credit
                && hasAccountSplit
                && hasCategorySplit
                && input.Splits.All(static s => s.Account is not null || s.Category?.Kind == CategoryKinds.Income))
            {
                return EntryKinds.Transfer;
            }

            var firstCategory = input.Splits.FirstOrDefault(static s => s.Category is not null)?.Category;
            if (firstCategory is not null)
            {
                if (input.Direction == LineDirections.Debit
                    && firstCategory.Kind is CategoryKinds.Expense or CategoryKinds.Tax)
                {
                    return EntryKinds.Spend;
                }

                if (input.Direction == LineDirections.Credit)
                {
                    return firstCategory.Kind switch
                    {
                        CategoryKinds.Income => EntryKinds.Income,
                        CategoryKinds.Expense => EntryKinds.Refund,
                        _ => EntryKinds.Unclassified,
                    };
                }
            }

            if (input.Splits.All(static s => s.Account is not null))
            {
                return EntryKinds.Transfer;
            }

            return EntryKinds.Unclassified;
        }

        if (input.Category is { } category)
        {
            return (input.Direction, category.Kind) switch
            {
                (LineDirections.Debit, CategoryKinds.Expense or CategoryKinds.Tax) => EntryKinds.Spend,
                (LineDirections.Credit, CategoryKinds.Income) => EntryKinds.Income,
                (LineDirections.Credit, CategoryKinds.Expense) => EntryKinds.Refund,
                (_, CategoryKinds.Suspense) => EntryKinds.Unclassified,
                _ => throw new InvalidOperationException(
                    $"Category kind '{category.Kind}' cannot be automatically paired with direction '{input.Direction}'."),
            };
        }

        return EntryKinds.Unclassified;
    }

    private static void AddTransferCounterPostings(
        EntryBuilder builder,
        StatementLineDeriveInput input,
        Money accountPosting,
        int defaultClearingAccountId)
    {
        if (input.Splits.Count > 0)
        {
            foreach (var split in input.Splits)
            {
                if (split.Account is { } splitAccount)
                {
                    var signedSplit = input.Direction == LineDirections.Debit
                        ? split.Amount
                        : -split.Amount;
                    builder.AddAccountPosting(splitAccount.Id, splitAccount.Kind, signedSplit);
                }
                else if (split.Category is { } splitCategory
                    && input.Direction == LineDirections.Credit
                    && splitCategory.Kind == CategoryKinds.Income)
                {
                    builder.AddCategoryPosting(
                        splitCategory.Id,
                        splitCategory.Kind,
                        splitCategory.Name,
                        -split.Amount);
                }
                else
                {
                    throw new InvalidOperationException("Transfer splits may only target an account, or an income category when money is coming in.");
                }
            }

            return;
        }

        builder.AddAccountPosting(defaultClearingAccountId, AccountKinds.Clearing, -accountPosting);
    }

    private static void AddAccountOnlyCounterPostings(
        EntryBuilder builder,
        StatementLineDeriveInput input,
        Money accountPosting,
        int defaultClearingAccountId)
    {
        if (input.Splits.Count > 0)
        {
            foreach (var split in input.Splits)
            {
                if (split.Account is not { } splitAccount)
                {
                    throw new InvalidOperationException("Transfer or investment splits must target an account.");
                }

                var signedSplit = input.Direction == LineDirections.Debit
                    ? split.Amount
                    : -split.Amount;
                builder.AddAccountPosting(splitAccount.Id, splitAccount.Kind, signedSplit);
            }

            return;
        }

        builder.AddAccountPosting(defaultClearingAccountId, AccountKinds.Clearing, -accountPosting);
    }

    private static string? ResolveBucketOverride(DerivedCategoryRef category, string? bucketOverride)
    {
        if (category.Kind != CategoryKinds.Expense || string.IsNullOrWhiteSpace(bucketOverride))
        {
            return null;
        }

        return string.Equals(bucketOverride, category.DefaultBucket, StringComparison.Ordinal)
            ? null
            : bucketOverride;
    }

    private static string TruncateDescription(string lineDescription)
    {
        var safeDescription = string.IsNullOrWhiteSpace(lineDescription)
            ? SystemNames.UnclassifiedCategory
            : lineDescription.Trim();

        return safeDescription.Length > MaxEntryDescriptionLength
            ? safeDescription[..MaxEntryDescriptionLength].TrimEnd()
            : safeDescription;
    }
}
