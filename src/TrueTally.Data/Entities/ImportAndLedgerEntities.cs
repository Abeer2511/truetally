namespace TrueTally.Data.Entities;

public sealed class SourceDocumentEntity
{
    public int Id { get; set; }
    public byte[] Sha256 { get; set; } = [];
    public string DocType { get; set; } = string.Empty;
    public string? SelectedDocType { get; set; }
    public string? DetectedDocType { get; set; }
    public int? AccountId { get; set; }
    public int? SelectedAccountId { get; set; }
    public string OriginalFilename { get; set; } = string.Empty;
    public int SizeBytes { get; set; }
    public short? PageCount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? RejectCode { get; set; }
    public string? RejectDetail { get; set; }
    public string? ParserName { get; set; }
    public string? ParserVersion { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? CommittedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class StagedStatementSectionEntity
{
    public int Id { get; set; }
    public int DocumentId { get; set; }
    public int SectionIndex { get; set; }
    public string AccountType { get; set; } = string.Empty;
    public bool IsLiability { get; set; }
    public string? MaskedAccountNumber { get; set; }
    public string? MaskedLast4 { get; set; }
    public int? MatchedAccountId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal ClosingBalance { get; set; }
    public string? RoundingAdjustmentsJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class StagedStatementLineEntity
{
    public long Id { get; set; }
    public int SectionId { get; set; }
    public int DocumentId { get; set; }
    public int LineIndex { get; set; }
    public DateOnly PostingDate { get; set; }
    public DateOnly? ValueDate { get; set; }
    public decimal Amount { get; set; }
    public string Direction { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public byte Occurrence { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal? RunningBalance { get; set; }
    public string Channel { get; set; } = string.Empty;
    public string? UpiKind { get; set; }
    public string? CounterpartyName { get; set; }
    public string? CounterpartyVpa { get; set; }
    public string? CounterpartyBank { get; set; }
    public short Page { get; set; }
    public short RowOnPage { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class SourceDocumentContentEntity
{
    public int SourceDocumentId { get; set; }
    public byte[] Content { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class StatementPeriodEntity
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public int DocumentId { get; set; }
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal ClosingBalance { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class StatementLineEntity
{
    public long Id { get; set; }
    public int AccountId { get; set; }
    public string LineKey { get; set; } = string.Empty;
    public DateOnly PostingDate { get; set; }
    public DateOnly? ValueDate { get; set; }
    public decimal Amount { get; set; }
    public string Direction { get; set; } = string.Empty;
    public string Currency { get; set; } = "INR";
    public string? Reference { get; set; }
    public byte Occurrence { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal? RunningBalance { get; set; }
    public string Channel { get; set; } = string.Empty;
    public string? UpiKind { get; set; }
    public string? CounterpartyName { get; set; }
    public string? CounterpartyVpa { get; set; }
    public string? CounterpartyBank { get; set; }
    public string ParserName { get; set; } = string.Empty;
    public string ParserVersion { get; set; } = string.Empty;
    public int FirstDocumentId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class StatementLineSourceEntity
{
    public long StatementLineId { get; set; }
    public int DocumentId { get; set; }
    public short Page { get; set; }
    public short RowOnPage { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class EntryEntity
{
    public long Id { get; set; }
    public DateOnly EntryDate { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Origin { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public long? StatementLineId { get; set; }
    public int? DocumentId { get; set; }
    public long? ReversesEntryId { get; set; }
    public string? RoundingKey { get; set; }
    public bool Posted { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class PostingEntity
{
    public long Id { get; set; }
    public long EntryId { get; set; }
    public int? AccountId { get; set; }
    public int? CategoryId { get; set; }
    public decimal Amount { get; set; }
    public decimal? OriginalAmount { get; set; }
    public string? OriginalCurrency { get; set; }
    public decimal? FxRate { get; set; }
    public string? FxSource { get; set; }
    public string? BucketOverride { get; set; }
    public string? Memo { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class LabelEntity
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public string LineKey { get; set; } = string.Empty;
    public string? EntryKind { get; set; }
    public int? CounterpartyId { get; set; }
    public int? CategoryId { get; set; }
    public string? Bucket { get; set; }
    public string? Note { get; set; }
    public bool DecideLater { get; set; }
    public string Source { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class LabelSplitEntity
{
    public int Id { get; set; }
    public int LabelId { get; set; }
    public int? CategoryId { get; set; }
    public int? AccountId { get; set; }
    public decimal Amount { get; set; }
    public string? Bucket { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class TransferLinkEntity
{
    public int Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public int FromAccountId { get; set; }
    public string FromLineKey { get; set; } = string.Empty;
    public int? ToAccountId { get; set; }
    public string? ToLineKey { get; set; }
    public string State { get; set; } = string.Empty;
    public string? MatchedOn { get; set; }
    public decimal? MatchedAmount { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
