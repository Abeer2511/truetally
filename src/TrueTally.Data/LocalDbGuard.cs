using Microsoft.Data.SqlClient;

namespace TrueTally.Data;

/// <summary>
/// Rejects any SQL Server connection string that does not target a LocalDB instance.
/// </summary>
public static class LocalDbGuard
{
    private const string LocalDbPrefix = @"(localdb)\";

    public static SqlConnectionStringBuilder EnsureLocalDb(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("Connection string cannot be null or empty.", nameof(connectionString));
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException)
        {
            throw new ArgumentException("Connection string is malformed.", nameof(connectionString), ex);
        }

        var dataSource = builder.DataSource.Trim();
        if (!dataSource.StartsWith(LocalDbPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Refusing non-LocalDB connection. Data source must start with '{LocalDbPrefix}'.");
        }

        var instanceName = dataSource[LocalDbPrefix.Length..];
        if (string.IsNullOrWhiteSpace(instanceName)
            || instanceName.Contains(',', StringComparison.Ordinal)
            || instanceName.Contains('/', StringComparison.Ordinal)
            || instanceName.Contains('\\', StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Refusing invalid LocalDB data source. Expected '{LocalDbPrefix}<instance>'.");
        }

        return builder;
    }

    public static string BuildLocalDbConnectionString(string databaseName, string instanceName = "MSSQLLocalDB")
    {
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new ArgumentException("Database name cannot be null or empty.", nameof(databaseName));
        }

        if (string.IsNullOrWhiteSpace(instanceName))
        {
            throw new ArgumentException("Instance name cannot be null or empty.", nameof(instanceName));
        }

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = $"{LocalDbPrefix}{instanceName.Trim()}",
            InitialCatalog = databaseName.Trim(),
            IntegratedSecurity = true,
            TrustServerCertificate = true,
        };

        EnsureLocalDb(builder.ConnectionString);
        return builder.ConnectionString;
    }
}
