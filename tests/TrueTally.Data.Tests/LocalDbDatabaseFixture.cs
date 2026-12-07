using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TrueTally.Data;

namespace TrueTally.Data.Tests;

public sealed class LocalDbDatabaseFixture : IAsyncLifetime
{
    public string DatabaseName { get; }
    public string ConnectionString { get; }

    public LocalDbDatabaseFixture()
        : this($"tt_test_{Guid.NewGuid():N}")
    {
    }

    internal LocalDbDatabaseFixture(string databaseName)
    {
        DatabaseName = databaseName;
        ConnectionString = LocalDbGuard.BuildLocalDbConnectionString(databaseName);
        LocalDbGuard.EnsureLocalDb(ConnectionString);
    }

    public static DbContextOptions<TrueTallyDbContext> CreateOptions(string connectionString)
    {
        LocalDbGuard.EnsureLocalDb(connectionString);
        return new DbContextOptionsBuilder<TrueTallyDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    public TrueTallyDbContext CreateDbContext() => CreateDbContext(ConnectionString);

    public TrueTallyDbContext CreateDbContext(string connectionString) =>
        new(CreateOptions(connectionString));

    public async Task InitializeAsync()
    {
        LocalDbGuard.EnsureLocalDb(ConnectionString);
        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        LocalDbGuard.EnsureLocalDb(ConnectionString);
        await using var db = CreateDbContext();
        SqlConnection.ClearAllPools();
        await db.Database.EnsureDeletedAsync();
    }
}

public abstract class LocalDbTestBase(LocalDbDatabaseFixture fixture) : IClassFixture<LocalDbDatabaseFixture>
{
    protected LocalDbDatabaseFixture Fixture { get; } = fixture;

    protected TrueTallyDbContext CreateDbContext() => Fixture.CreateDbContext();

    protected TrueTallyDbContext CreateDbContext(string connectionString) =>
        Fixture.CreateDbContext(connectionString);
}
