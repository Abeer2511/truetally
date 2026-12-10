namespace TrueTally.Data.Entities;

public sealed class MonthCloseEntity
{
    public string YearMonth { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset? ReopenedAt { get; set; }
    public int? ImportSessionId { get; set; }
}

public sealed class CoverageExemptionEntity
{
    public int AccountId { get; set; }
    public string YearMonth { get; set; } = string.Empty;
    public string? Reason { get; set; }
}

public sealed class ImportSessionEntity
{
    public int Id { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? TargetMonth { get; set; }
    public int DocumentsCount { get; set; }
}
