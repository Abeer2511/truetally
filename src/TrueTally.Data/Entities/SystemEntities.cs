namespace TrueTally.Data.Entities;

public sealed class AuditLogEntity
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string SubjectTable { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class JobEntity
{
    public int Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public int? SubjectId { get; set; }
    public string Status { get; set; } = string.Empty;
    public byte Attempts { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorDetail { get; set; }
    public DateTimeOffset? HeartbeatAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class DocumentPasswordEntity
{
    public string Institution { get; set; } = string.Empty;
    public byte[] ProtectedValue { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class BackupRunEntity
{
    public int Id { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? FileName { get; set; }
    public long? SizeBytes { get; set; }
    public byte[]? Sha256 { get; set; }
    public bool CopiedToExternal { get; set; }
    public DateTimeOffset? RestoreVerifiedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class SettingEntity
{
    public string Key { get; set; } = string.Empty;
    public string ValueJson { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
