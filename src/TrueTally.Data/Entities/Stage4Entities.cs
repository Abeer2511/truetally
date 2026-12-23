namespace TrueTally.Data.Entities;

public sealed class LlmCallEntity
{
    public long Id { get; set; }
    public string Purpose { get; set; } = string.Empty;
    public int? DocumentId { get; set; }
    public string? ModelRequested { get; set; }
    public string? ModelReturned { get; set; }
    public string? PromptVersion { get; set; }
    public string? SchemaVersion { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public decimal CostUsd { get; set; }
    public int? LatencyMs { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public byte Attempt { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class ExtractionReviewEntity
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public long? LlmCallId { get; set; }
    public string ExtractedJson { get; set; } = string.Empty;
    public string? FailedCheck { get; set; }
    public string? FailedDetail { get; set; }
    public string State { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class InstrumentEntity
{
    public int Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string? Symbol { get; set; }
    public string? Isin { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Sector { get; set; }
    public string? MarketCap { get; set; }
    public string Currency { get; set; } = "INR";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class ValuationSnapshotEntity
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public int? InstrumentId { get; set; }
    public DateOnly AsOf { get; set; }
    public decimal? Units { get; set; }
    public decimal? Price { get; set; }
    public decimal Value { get; set; }
    public string Currency { get; set; } = "INR";
    public decimal ValueInr { get; set; }
    public decimal? FxRate { get; set; }
    public string? FxSource { get; set; }
    public decimal? CostInr { get; set; }
    public string Origin { get; set; } = string.Empty;
    public int? DocumentId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class FixedDepositEntity
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public decimal PrincipalOrInstalment { get; set; }
    public decimal AnnualRatePercent { get; set; }
    public string Compounding { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly MaturityDate { get; set; }
    public decimal? MaturityAmount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class InsurancePolicyEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Insurer { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public decimal SumAssured { get; set; }
    public decimal Premium { get; set; }
    public string Frequency { get; set; } = string.Empty;
    public DateOnly? RenewalDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class LoanEntity
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public int? CounterpartyId { get; set; }
    public decimal Principal { get; set; }
    public decimal AnnualRatePercent { get; set; }
    public DateOnly StartDate { get; set; }
    public decimal? Emi { get; set; }
    public int? TenureMonths { get; set; }
    public string? Purpose { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class SipEntity
{
    public int Id { get; set; }
    public int InstrumentId { get; set; }
    public int? AccountId { get; set; }
    public int? SourceAccountId { get; set; }
    public string LabelPattern { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public bool MatchExactAmount { get; set; } = true;
    public byte? DebitDay { get; set; }
    public string Frequency { get; set; } = string.Empty;
    public bool Active { get; set; } = true;
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class InstrumentCostAllocationEntity
{
    public int Id { get; set; }
    public int InstrumentId { get; set; }
    public int? SourceAccountId { get; set; }
    public DateOnly AllocationDate { get; set; }
    public decimal AmountInr { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
