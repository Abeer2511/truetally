namespace TrueTally.Core;

/// <summary>
/// Coordinates background workers with database schema readiness so workers pause cleanly when migrations are behind.
/// </summary>
public interface ISchemaReadiness
{
    bool IsReady { get; }

    Task<bool> EnsureReadyAsync(CancellationToken cancellationToken = default);
}
