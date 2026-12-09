using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace TrueTally.Data.SchemaGuard;

public sealed record SchemaGuardStatus(
    bool DatabaseReachable,
    bool IsBehind,
    string? LatestCompiledMigration,
    string? AppliedNewestMigration);

public static class DatabaseSchemaInspector
{
    public static async Task<SchemaGuardStatus> InspectAsync(
        IDbContextFactory<TrueTallyDbContext> dbFactory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbFactory);

        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var compiled = db.Database.GetMigrations().ToList();
            var latestCompiled = compiled.LastOrDefault();

            var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
            var appliedNewest = applied.LastOrDefault();

            var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Any();
            var isBehind = pending || !string.Equals(latestCompiled, appliedNewest, StringComparison.Ordinal);

            return new SchemaGuardStatus(
                DatabaseReachable: true,
                IsBehind: isBehind,
                LatestCompiledMigration: latestCompiled,
                AppliedNewestMigration: appliedNewest);
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException)
        {
            return new SchemaGuardStatus(
                DatabaseReachable: false,
                IsBehind: false,
                LatestCompiledMigration: null,
                AppliedNewestMigration: null);
        }
    }
}
