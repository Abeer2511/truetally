namespace TrueTally.Core;

public sealed record FxDetails
{
    public decimal OriginalAmount { get; }
    public string OriginalCurrency { get; }
    public decimal FxRate { get; }
    public string? FxSource { get; }

    public FxDetails(decimal originalAmount, string originalCurrency, decimal fxRate, string? fxSource = null)
    {
        if (originalAmount == 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(originalAmount), "Original amount cannot be zero.");
        }

        if (string.IsNullOrWhiteSpace(originalCurrency)
            || originalCurrency.Length != 3
            || !originalCurrency.All(static c => c is >= 'A' and <= 'Z'))
        {
            throw new ArgumentException("Original currency must be a 3-letter uppercase ISO code.", nameof(originalCurrency));
        }

        if (fxRate <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(fxRate), "FX rate must be positive.");
        }

        if (fxSource is not null && !FxSources.All.Contains(fxSource))
        {
            throw new ArgumentException($"Unknown FX source '{fxSource}'.", nameof(fxSource));
        }

        OriginalAmount = originalAmount;
        OriginalCurrency = originalCurrency;
        FxRate = fxRate;
        FxSource = fxSource;
    }
}

public abstract record PostingTarget
{
    public sealed record Account(int AccountId, string AccountKind) : PostingTarget;
    public sealed record Category(int CategoryId, string CategoryKind, string CategoryName) : PostingTarget;
}

public sealed record BuiltPosting(
    PostingTarget Target,
    Money Amount,
    FxDetails? Fx,
    string? BucketOverride,
    string? Memo);

public sealed record BuiltEntry(
    DateOnly EntryDate,
    string Kind,
    string Origin,
    string Description,
    long? StatementLineId,
    int? DocumentId,
    long? ReversesEntryId,
    IReadOnlyList<BuiltPosting> Postings,
    string? RoundingKey = null);

/// <summary>
/// Builds ledger entries while enforcing D-051, D-052, and schema.md posting combination invariants.
/// </summary>
public sealed class EntryBuilder
{
    private readonly DateOnly _entryDate;
    private readonly string _kind;
    private readonly string _origin;
    private readonly string _description;
    private readonly List<BuiltPosting> _postings = [];

    private long? _statementLineId;
    private int? _documentId;
    private long? _reversesEntryId;
    private string? _roundingKey;

    private EntryBuilder(DateOnly entryDate, string kind, string origin, string description)
    {
        _entryDate = entryDate;
        _kind = kind;
        _origin = origin;
        _description = description;
    }

    public static EntryBuilder Create(DateOnly entryDate, string kind, string origin, string description)
    {
        if (!EntryKinds.All.Contains(kind))
        {
            throw new ArgumentException($"Unknown entry kind '{kind}'.", nameof(kind));
        }

        if (!EntryOrigins.All.Contains(origin))
        {
            throw new ArgumentException($"Unknown entry origin '{origin}'.", nameof(origin));
        }

        if (string.IsNullOrWhiteSpace(description) || description.Length > 200)
        {
            throw new ArgumentException("Description must be 1 to 200 characters.", nameof(description));
        }

        return new EntryBuilder(entryDate, kind, origin, description.Trim());
    }

    public EntryBuilder WithSourceLine(long statementLineId)
    {
        if (statementLineId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(statementLineId));
        }

        _statementLineId = statementLineId;
        return this;
    }

    public EntryBuilder WithSourceDocument(int documentId)
    {
        if (documentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(documentId));
        }

        _documentId = documentId;
        return this;
    }

    public EntryBuilder Reverses(long entryId)
    {
        if (entryId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(entryId));
        }

        _reversesEntryId = entryId;
        return this;
    }

    public EntryBuilder WithRoundingKey(string roundingKey)
    {
        if (string.IsNullOrWhiteSpace(roundingKey) || roundingKey.Length > 128)
        {
            throw new ArgumentException("Rounding key must be 1 to 128 characters.", nameof(roundingKey));
        }

        _roundingKey = roundingKey;
        return this;
    }

    public EntryBuilder AddAccountPosting(
        int accountId,
        string accountKind,
        Money amount,
        string? bucketOverride = null,
        FxDetails? fx = null,
        string? memo = null)
    {
        if (accountId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(accountId));
        }

        if (!AccountKinds.All.Contains(accountKind))
        {
            throw new ArgumentException($"Unknown account kind '{accountKind}'.", nameof(accountKind));
        }

        ValidateCommonPostingFields(amount, bucketOverride, memo);
        _postings.Add(new BuiltPosting(
            new PostingTarget.Account(accountId, accountKind),
            amount,
            fx,
            bucketOverride,
            memo));
        return this;
    }

    public EntryBuilder AddCategoryPosting(
        int categoryId,
        string categoryKind,
        string categoryName,
        Money amount,
        string? bucketOverride = null,
        string? memo = null)
    {
        if (categoryId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(categoryId));
        }

        if (!CategoryKinds.All.Contains(categoryKind))
        {
            throw new ArgumentException($"Unknown category kind '{categoryKind}'.", nameof(categoryKind));
        }

        if (string.IsNullOrWhiteSpace(categoryName))
        {
            throw new ArgumentException("Category name is required.", nameof(categoryName));
        }

        ValidateCommonPostingFields(amount, bucketOverride, memo);
        _postings.Add(new BuiltPosting(
            new PostingTarget.Category(categoryId, categoryKind, categoryName),
            amount,
            null,
            bucketOverride,
            memo));
        return this;
    }

    public BuiltEntry Build()
    {
        if (_postings.Count < 2)
        {
            throw new InvalidOperationException("An entry must contain at least two postings.");
        }

        var sum = Money.Sum(_postings.Select(static p => p.Amount));
        if (!sum.IsZero)
        {
            throw new InvalidOperationException("Entry postings must sum to zero.");
        }

        ValidateKindCombination();

        return new BuiltEntry(
            _entryDate,
            _kind,
            _origin,
            _description,
            _statementLineId,
            _documentId,
            _reversesEntryId,
            _postings.AsReadOnly(),
            _roundingKey);
    }

    private static void ValidateCommonPostingFields(Money amount, string? bucketOverride, string? memo)
    {
        if (amount.IsZero)
        {
            throw new ArgumentException("Posting amount cannot be zero.", nameof(amount));
        }

        if (bucketOverride is not null && !Buckets.All.Contains(bucketOverride))
        {
            throw new ArgumentException($"Unknown bucket override '{bucketOverride}'.", nameof(bucketOverride));
        }

        if (memo is not null && memo.Length > 200)
        {
            throw new ArgumentException("Memo cannot exceed 200 characters.", nameof(memo));
        }
    }

    private void ValidateKindCombination()
    {
        var accounts = _postings
            .Where(static p => p.Target is PostingTarget.Account)
            .Select(static p => (Posting: p, Account: (PostingTarget.Account)p.Target))
            .ToList();

        var categories = _postings
            .Where(static p => p.Target is PostingTarget.Category)
            .Select(static p => (Posting: p, Category: (PostingTarget.Category)p.Target))
            .ToList();

        switch (_kind)
        {
            case EntryKinds.Spend:
                if (accounts.Count == 0 || categories.Count == 0)
                {
                    throw new InvalidOperationException("Spend entries require account and category postings.");
                }

                if (!accounts.Any(static a => a.Posting.Amount.IsNegative))
                {
                    throw new InvalidOperationException("Spend entries require at least one money-out account posting.");
                }

                if (accounts.Any(static a => a.Posting.Amount.IsPositive && a.Account.AccountKind != AccountKinds.MoneyLent))
                {
                    throw new InvalidOperationException("Spend entries may only post positive amounts to money_lent accounts.");
                }

                if (categories.Any(static c =>
                    c.Category.CategoryKind is not (CategoryKinds.Expense or CategoryKinds.Tax)
                    || !c.Posting.Amount.IsPositive))
                {
                    throw new InvalidOperationException("Spend category postings must be positive expense or tax postings.");
                }

                break;

            case EntryKinds.Income:
                if (accounts.Count == 0)
                {
                    throw new InvalidOperationException("Income entries require account postings.");
                }

                if (categories.Count == 0)
                {
                    // D-056: Salary credits from an employer counterparty clear through Salary clearing.
                    if (accounts.Count != 2
                        || !accounts.Any(static a => a.Posting.Amount.IsPositive && a.Account.AccountKind != AccountKinds.Clearing)
                        || !accounts.Any(static a => a.Posting.Amount.IsNegative && a.Account.AccountKind == AccountKinds.Clearing))
                    {
                        throw new InvalidOperationException("Income entries require income category postings or a Salary clearing counter-posting.");
                    }
                }
                else
                {
                    if (accounts.Any(static a => !a.Posting.Amount.IsPositive))
                    {
                        throw new InvalidOperationException("Income account postings must be positive.");
                    }

                    if (categories.Any(static c =>
                        c.Category.CategoryKind != CategoryKinds.Income
                        || !c.Posting.Amount.IsNegative))
                    {
                        throw new InvalidOperationException("Income category postings must be negative income postings.");
                    }
                }

                break;

            case EntryKinds.Refund:
                if (accounts.Count == 0 || categories.Count == 0)
                {
                    throw new InvalidOperationException("Refund entries require account and category postings.");
                }

                if (accounts.Any(static a => !a.Posting.Amount.IsPositive))
                {
                    throw new InvalidOperationException("Refund account postings must be positive (money in).");
                }

                if (categories.Any(static c =>
                    c.Category.CategoryKind != CategoryKinds.Expense
                    || !c.Posting.Amount.IsNegative))
                {
                    throw new InvalidOperationException("Refund category postings must be negative expense postings.");
                }

                break;

            case EntryKinds.Transfer:
                if (accounts.Count < 2)
                {
                    throw new InvalidOperationException("'transfer' entries require at least two account postings.");
                }

                if (categories.Any(static c =>
                    c.Category.CategoryKind != CategoryKinds.Income
                    || !c.Posting.Amount.IsNegative))
                {
                    throw new InvalidOperationException("'transfer' entries only allow negative income category postings.");
                }

                break;

            case EntryKinds.CardPayment:
            case EntryKinds.Investment:
                if (categories.Count != 0 || accounts.Count < 2)
                {
                    throw new InvalidOperationException($"'{_kind}' entries allow account postings only.");
                }

                break;

            case EntryKinds.OpeningBalance:
                if (_postings.Count != 2 || accounts.Count != 1 || categories.Count != 1
                    || categories[0].Category.CategoryKind != CategoryKinds.Equity
                    || categories[0].Category.CategoryName != SystemNames.OpeningBalanceCategory)
                {
                    throw new InvalidOperationException("Opening balance entries require one account posting and the Opening balance equity category.");
                }

                break;

            case EntryKinds.Unclassified:
                if (_postings.Count != 2 || accounts.Count != 1 || categories.Count != 1
                    || categories[0].Category.CategoryKind != CategoryKinds.Suspense
                    || categories[0].Category.CategoryName != SystemNames.UnclassifiedCategory)
                {
                    throw new InvalidOperationException("Unclassified entries require one account posting and the Unclassified suspense category.");
                }

                break;

            case EntryKinds.Adjustment:
                if (_origin != EntryOrigins.Manual)
                {
                    throw new InvalidOperationException("Adjustment entries must have manual origin.");
                }

                break;

            default:
                throw new InvalidOperationException($"Unsupported entry kind '{_kind}'.");
        }
    }
}
