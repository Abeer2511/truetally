namespace TrueTally.Data.Entities;

public sealed class AccountEntity
{
    public int Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? LoanGroup { get; set; }
    public string Institution { get; set; } = string.Empty;
    public string? MaskedIdentifier { get; set; }
    public string Currency { get; set; } = "INR";
    public DateOnly OpeningDate { get; set; }
    public DateOnly? MaturityDate { get; set; }
    public decimal? AnnualRatePercent { get; set; }
    public decimal? PrincipalOrInstalment { get; set; }
    public decimal? MaturityAmount { get; set; }
    public decimal OpeningBalance { get; set; }
    public bool IsSpendingAccount { get; set; }
    public byte? StatementDueDay { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class CategoryEntity
{
    public int Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? ParentId { get; set; }
    public string DefaultBucket { get; set; } = string.Empty;
    public bool IsSystem { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class CounterpartyEntity
{
    public int Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public int? OwnAccountId { get; set; }
    public int? DefaultCategoryId { get; set; }
    public string? DefaultBucket { get; set; }
    public string? DefaultEntryKind { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class CounterpartyRuleEntity
{
    public int Id { get; set; }
    public int CounterpartyId { get; set; }
    public string MatchField { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public int? AccountId { get; set; }
    public string? Direction { get; set; }
    public decimal? Amount { get; set; }
    public string? SplitMode { get; set; }
    public int Priority { get; set; }
    public DateOnly? EffectiveFrom { get; set; }
    public DateTimeOffset? RetiredAt { get; set; }
    public bool IsSystem { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class CounterpartyRuleSplitEntity
{
    public int Id { get; set; }
    public int RuleId { get; set; }
    public int? CategoryId { get; set; }
    public int? AccountId { get; set; }
    public decimal? Amount { get; set; }
    public decimal? Percent { get; set; }
    public string? Bucket { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
