using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Shouldly;
using TrueTally.Core;

namespace TrueTally.Data.Tests;

public sealed class LocalDbMigrationRoundTripTests(LocalDbDatabaseFixture fixture)
    : LocalDbTestBase(fixture)
{
    [Fact]
    public async Task Shared_fixture_creates_localdb_database_and_applies_all_migrations()
    {
        Fixture.DatabaseName.ShouldStartWith("tt_test_");
        var builder = LocalDbGuard.EnsureLocalDb(Fixture.ConnectionString);
        builder.DataSource.ShouldBe(@"(localdb)\MSSQLLocalDB", StringCompareShould.IgnoreCase);

        await using var db = CreateDbContext();
        (await db.Database.CanConnectAsync()).ShouldBeTrue();

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();

        applied.ShouldContain(m => m.EndsWith("_InitialEmpty", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_Stage1Schema", StringComparison.Ordinal));
        applied.ShouldContain(m => m.EndsWith("_LedgerTriggers", StringComparison.Ordinal));
        pending.ShouldBeEmpty();
    }

    [Fact]
    public async Task Migrations_round_trip_from_empty_through_stage1_and_back()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        try
        {
            await using var db = isolatedFixture.CreateDbContext();
            var migrator = db.GetService<IMigrator>();

            var allMigrations = db.Database.GetMigrations().ToList();
            var initialEmpty = allMigrations.Single(m => m.EndsWith("_InitialEmpty", StringComparison.Ordinal));
            var stage1 = allMigrations.Single(m => m.EndsWith("_Stage1Schema", StringComparison.Ordinal));
            var triggers = allMigrations.Single(m => m.EndsWith("_LedgerTriggers", StringComparison.Ordinal));

            await migrator.MigrateAsync(initialEmpty);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty]);

            await migrator.MigrateAsync(stage1);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1]);
            (await db.Accounts.CountAsync()).ShouldBe(3);
            (await db.Categories.CountAsync()).ShouldBe(30);

            await migrator.MigrateAsync(triggers);
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers]);

            await migrator.MigrateAsync("0");
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBeEmpty();

            await migrator.MigrateAsync();
            (await db.Database.GetAppliedMigrationsAsync()).ShouldBe([initialEmpty, stage1, triggers]);
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task Fixture_lifecycle_creates_and_drops_database_on_localdb()
    {
        var isolatedFixture = new LocalDbDatabaseFixture();
        var masterConnectionString = LocalDbGuard.BuildLocalDbConnectionString("master");
        LocalDbGuard.EnsureLocalDb(masterConnectionString);

        try
        {
            await isolatedFixture.InitializeAsync();
            (await DatabaseExistsAsync(masterConnectionString, isolatedFixture.DatabaseName)).ShouldBeTrue();
        }
        finally
        {
            await isolatedFixture.DisposeAsync();
        }

        (await DatabaseExistsAsync(masterConnectionString, isolatedFixture.DatabaseName)).ShouldBeFalse();
    }

    private static async Task<bool> DatabaseExistsAsync(string masterConnectionString, string databaseName)
    {
        LocalDbGuard.EnsureLocalDb(masterConnectionString);
        await using var conn = new SqlConnection(masterConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE name = @name;";
        cmd.Parameters.AddWithValue("@name", databaseName);
        var count = Convert.ToInt32(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        return count > 0;
    }
}
