using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.SchemaGuard;

namespace TrueTally.Api.Hosting;

public sealed class SchemaGuardService(IServiceProvider serviceProvider, Serilog.ILogger logger) : ISchemaReadiness
{
    private readonly Lock _logSync = new();
    private bool _loggedBehind;
    private volatile SchemaGuardStatus _current = new(
        DatabaseReachable: false,
        IsBehind: false,
        LatestCompiledMigration: null,
        AppliedNewestMigration: null);

    public SchemaGuardStatus Current => _current;

    public bool IsReady =>
        serviceProvider.GetService<IDbContextFactory<TrueTallyDbContext>>() is null
        || (_current.DatabaseReachable && !_current.IsBehind);

    public async Task<bool> EnsureReadyAsync(CancellationToken cancellationToken = default)
    {
        if (IsReady)
        {
            return true;
        }

        await RefreshAsync(cancellationToken).ConfigureAwait(false);
        return IsReady;
    }

    public async Task<SchemaGuardStatus> RefreshAsync(CancellationToken cancellationToken = default)
    {
        var dbFactory = serviceProvider.GetService<IDbContextFactory<TrueTallyDbContext>>();
        if (dbFactory is null)
        {
            return _current;
        }

        var status = await DatabaseSchemaInspector.InspectAsync(dbFactory, cancellationToken).ConfigureAwait(false);
        _current = status;

        var shouldLogBehind = false;
        lock (_logSync)
        {
            if (status.IsBehind && !string.IsNullOrEmpty(status.LatestCompiledMigration))
            {
                if (!_loggedBehind)
                {
                    _loggedBehind = true;
                    shouldLogBehind = true;
                }
            }
            else if (status.DatabaseReachable)
            {
                _loggedBehind = false;
            }
        }

        if (shouldLogBehind && !string.IsNullOrEmpty(status.LatestCompiledMigration))
        {
            logger.Warning(
                "Event {EventCode} expected {Migration}",
                LogEvents.HostSchemaBehind,
                status.LatestCompiledMigration);
        }

        return status;
    }
}

/// <summary>
/// Blocks non-health, non-session <c>/api</c> routes with 503 <c>schema_behind</c> when DB migrations differ (architecture §6).
/// </summary>
public sealed class SchemaGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, SchemaGuardService schemaGuard)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(schemaGuard);

        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || IsAllowedWhenSchemaBehind(path)
            || !schemaGuard.Current.IsBehind)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var expectedMigration = schemaGuard.Current.LatestCompiledMigration ?? "latest";
        await TrueTallyProblem.WriteAsync(
            context,
            StatusCodes.Status503ServiceUnavailable,
            code: "schema_behind",
            title: "Database schema behind",
            detail: $"Database schema behind: run migration {expectedMigration}",
            cancellationToken: context.RequestAborted).ConfigureAwait(false);
    }

    public static bool IsAllowedWhenSchemaBehind(PathString path) =>
        path.StartsWithSegments("/api/session", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/health", StringComparison.OrdinalIgnoreCase);
}

internal sealed class SchemaGuardStartupHostedService(SchemaGuardService schemaGuard) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await schemaGuard.RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
