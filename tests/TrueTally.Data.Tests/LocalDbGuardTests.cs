using Shouldly;
using TrueTally.Data;

namespace TrueTally.Data.Tests;

public sealed class LocalDbGuardTests
{
    [Theory]
    [InlineData(@"Server=.\TRUETALLY;Database=TrueTally;Integrated Security=true;TrustServerCertificate=true")]
    [InlineData(@"Data Source=.\TRUETALLY;Initial Catalog=TrueTally;Integrated Security=true")]
    [InlineData("Server=localhost;Database=TrueTally;Integrated Security=true")]
    [InlineData("Server=localhost,1433;Database=TrueTally;Integrated Security=true")]
    [InlineData(@"Data Source=localhost\TRUETALLY;Initial Catalog=TrueTally;Integrated Security=true")]
    [InlineData("Server=127.0.0.1;Database=TrueTally;Integrated Security=true")]
    [InlineData("Server=127.0.0.1,1433;Database=TrueTally;Integrated Security=true")]
    [InlineData("Address=127.0.0.1;Database=TrueTally;Integrated Security=true")]
    [InlineData("Server=.;Database=TrueTally;Integrated Security=true")]
    [InlineData("Server=(local);Database=TrueTally;Integrated Security=true")]
    [InlineData("Server=(localdb);Database=TrueTally;Integrated Security=true")]
    [InlineData(@"Server=(localdb)\;Database=TrueTally;Integrated Security=true")]
    [InlineData(@"Server=(localdb)\MSSQLLocalDB,1433;Database=TrueTally;Integrated Security=true")]
    [InlineData("Database=TrueTally;Integrated Security=true")]
    public void EnsureLocalDb_throws_for_non_localdb_connection_strings(string connectionString)
    {
        Should.Throw<InvalidOperationException>(() => LocalDbGuard.EnsureLocalDb(connectionString));
        Should.Throw<InvalidOperationException>(() => LocalDbDatabaseFixture.CreateOptions(connectionString));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a valid connection string")]
    public void EnsureLocalDb_throws_for_empty_or_malformed_connection_strings(string connectionString)
    {
        Should.Throw<ArgumentException>(() => LocalDbGuard.EnsureLocalDb(connectionString));
    }

    [Fact]
    public void EnsureLocalDb_throws_for_null_connection_string()
    {
        Should.Throw<ArgumentException>(() => LocalDbGuard.EnsureLocalDb(null!));
    }

    [Theory]
    [InlineData(@"Server=(localdb)\MSSQLLocalDB;Database=tt_test_1;Integrated Security=true;TrustServerCertificate=true")]
    [InlineData(@"Data Source=(LocalDB)\MSSQLLocalDB;Initial Catalog=tt_test_2;Integrated Security=true")]
    [InlineData(@"Server=(localdb)\ProjectModels;Database=tt_test_3;Integrated Security=true")]
    public void EnsureLocalDb_accepts_localdb_connection_strings(string connectionString)
    {
        var builder = LocalDbGuard.EnsureLocalDb(connectionString);
        builder.DataSource.ShouldStartWith(@"(localdb)\", Case.Insensitive);
    }
}
