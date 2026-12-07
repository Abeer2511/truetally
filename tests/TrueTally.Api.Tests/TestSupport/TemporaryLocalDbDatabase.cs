using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TrueTally.Data;

namespace TrueTally.Api.Tests.TestSupport;

public sealed class TemporaryLocalDbDatabase : IAsyncDisposable, IAsyncLifetime
{
    public string DatabaseName { get; }

    public string ConnectionString { get; }

    public TemporaryLocalDbDatabase()
        : this(LocalDbGuard.BuildLocalDbConnectionString($"tt_test_{Guid.NewGuid():N}"))
    {
    }

    public TemporaryLocalDbDatabase(string connectionString)
    {
        var builder = LocalDbGuard.EnsureLocalDb(connectionString);
        DatabaseName = builder.InitialCatalog;
        ConnectionString = builder.ConnectionString;
    }

    public static DbContextOptions<TrueTallyDbContext> CreateOptions(string connectionString)
    {
        LocalDbGuard.EnsureLocalDb(connectionString);
        return new DbContextOptionsBuilder<TrueTallyDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    public TrueTallyDbContext CreateContext() => new(CreateOptions(ConnectionString));

    public Task InitializeAsync() => InitializeAsync(targetMigration: null);

    public async Task InitializeAsync(string? targetMigration)
    {
        LocalDbGuard.EnsureLocalDb(ConnectionString);
        await using var db = CreateContext();
        if (string.IsNullOrWhiteSpace(targetMigration))
        {
            await db.Database.MigrateAsync();
        }
        else
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(targetMigration);
        }
    }

    public async Task InitializeEmptyDatabaseWithoutMigrationsAsync()
    {
        LocalDbGuard.EnsureLocalDb(ConnectionString);
        var csb = new SqlConnectionStringBuilder(ConnectionString);
        var masterCsb = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };

        await using var masterConn = new SqlConnection(masterCsb.ConnectionString);
        await masterConn.OpenAsync();
        await using var cmd = masterConn.CreateCommand();
        var quoted = $"[{csb.InitialCatalog.Replace("]", "]]", StringComparison.Ordinal)}]";
        cmd.CommandText = $"""
            IF DB_ID(@name) IS NULL
            BEGIN
                CREATE DATABASE {quoted};
            END
            """;
        cmd.Parameters.AddWithValue("@name", csb.InitialCatalog);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        LocalDbGuard.EnsureLocalDb(ConnectionString);
        await using var db = CreateContext();
        SqlConnection.ClearAllPools();
        await db.Database.EnsureDeletedAsync();
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());
}
