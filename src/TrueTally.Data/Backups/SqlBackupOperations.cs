using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace TrueTally.Data.Backups;

public sealed record RestoreVerificationResult(
    bool Matched,
    string? MismatchReason,
    IReadOnlyDictionary<string, long> TableRowCounts,
    IReadOnlyDictionary<int, decimal> AccountPostingSums);

public interface ISqlBackupOperations
{
    Task BackupToDiskAsync(string backupFilePath, CancellationToken cancellationToken = default);

    Task<RestoreVerificationResult> RestoreAndVerifyAsync(
        string backupFilePath,
        string scratchDatabaseName,
        CancellationToken cancellationToken = default);
}

public sealed class SqlBackupOperations : ISqlBackupOperations
{
    private readonly IDbContextFactory<TrueTallyDbContext> _dbFactory;
    private readonly Func<SqlConnection, string, Task> _dropScratchAsync;

    public SqlBackupOperations(IDbContextFactory<TrueTallyDbContext> dbFactory)
        : this(dbFactory, DropScratchDatabaseCoreAsync)
    {
    }

    internal SqlBackupOperations(
        IDbContextFactory<TrueTallyDbContext> dbFactory,
        Func<SqlConnection, string, Task> dropScratchAsync)
    {
        ArgumentNullException.ThrowIfNull(dbFactory);
        ArgumentNullException.ThrowIfNull(dropScratchAsync);

        _dbFactory = dbFactory;
        _dropScratchAsync = dropScratchAsync;
    }

    public async Task BackupToDiskAsync(string backupFilePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(backupFilePath))
        {
            throw new ArgumentException("Backup path cannot be empty.", nameof(backupFilePath));
        }

        var fullPath = Path.GetFullPath(backupFilePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var connString = db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Database connection string is not configured.");

        var csb = new SqlConnectionStringBuilder(connString);
        var dbName = csb.InitialCatalog;
        if (string.IsNullOrWhiteSpace(dbName))
        {
            throw new InvalidOperationException("Initial catalog is required for backup.");
        }

        var quotedDb = QuoteIdentifier(dbName);
        await using var conn = new SqlConnection(connString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var cmd = conn.CreateCommand();
        cmd.CommandTimeout = 300;
        cmd.CommandText = $"BACKUP DATABASE {quotedDb} TO DISK = @path WITH CHECKSUM, COPY_ONLY;";
        cmd.Parameters.Add(new SqlParameter("@path", SqlDbType.NVarChar, 400) { Value = fullPath });
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<RestoreVerificationResult> RestoreAndVerifyAsync(
        string backupFilePath,
        string scratchDatabaseName,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(backupFilePath) || !File.Exists(backupFilePath))
        {
            throw new FileNotFoundException("Plain backup file not found.", backupFilePath);
        }

        if (string.IsNullOrWhiteSpace(scratchDatabaseName))
        {
            throw new ArgumentException("Scratch database name cannot be empty.", nameof(scratchDatabaseName));
        }

        var fullBakPath = Path.GetFullPath(backupFilePath);
        var bakDir = Path.GetDirectoryName(fullBakPath)!;

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var liveConnString = db.Database.GetConnectionString()
            ?? throw new InvalidOperationException("Database connection string is not configured.");

        var liveCsb = new SqlConnectionStringBuilder(liveConnString);
        var masterCsb = new SqlConnectionStringBuilder(liveConnString) { InitialCatalog = "master" };
        var scratchCsb = new SqlConnectionStringBuilder(liveConnString) { InitialCatalog = scratchDatabaseName };

        var liveCounts = await ReadTableRowCountsAsync(liveConnString, cancellationToken).ConfigureAwait(false);
        var liveSums = await ReadAccountPostingSumsAsync(liveConnString, cancellationToken).ConfigureAwait(false);

        await using var masterConn = new SqlConnection(masterCsb.ConnectionString);
        await masterConn.OpenAsync(cancellationToken).ConfigureAwait(false);

        List<(string LogicalName, string FileType)> logicalFiles = [];
        await using (var fileListCmd = masterConn.CreateCommand())
        {
            fileListCmd.CommandTimeout = 120;
            fileListCmd.CommandText = "RESTORE FILELISTONLY FROM DISK = @path;";
            fileListCmd.Parameters.Add(new SqlParameter("@path", SqlDbType.NVarChar, 400) { Value = fullBakPath });
            await using var reader = await fileListCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var logical = reader.GetString(reader.GetOrdinal("LogicalName"));
                var type = reader.GetString(reader.GetOrdinal("Type"));
                logicalFiles.Add((logical, type));
            }
        }

        if (logicalFiles.Count == 0)
        {
            return new RestoreVerificationResult(false, "empty_filelist", liveCounts, liveSums);
        }

        Exception? primaryException = null;
        RestoreVerificationResult? verificationResult;
        try
        {
            await using (var restoreCmd = masterConn.CreateCommand())
            {
                restoreCmd.CommandTimeout = 300;
                var quotedScratch = QuoteIdentifier(scratchDatabaseName);
                var moveClauses = new List<string>(logicalFiles.Count);
                for (var i = 0; i < logicalFiles.Count; i++)
                {
                    var (logical, type) = logicalFiles[i];
                    var ext = string.Equals(type, "L", StringComparison.OrdinalIgnoreCase) ? ".ldf" : ".mdf";
                    var targetFile = Path.Combine(bakDir, $"{scratchDatabaseName}_{i}{ext}");
                    var logicalParam = $"@logical{i}";
                    var targetParam = $"@target{i}";
                    restoreCmd.Parameters.Add(new SqlParameter(logicalParam, SqlDbType.NVarChar, 256) { Value = logical });
                    restoreCmd.Parameters.Add(new SqlParameter(targetParam, SqlDbType.NVarChar, 400) { Value = targetFile });
                    moveClauses.Add($"MOVE {logicalParam} TO {targetParam}");
                }

                restoreCmd.Parameters.Add(new SqlParameter("@path", SqlDbType.NVarChar, 400) { Value = fullBakPath });
                restoreCmd.CommandText =
                    $"RESTORE DATABASE {quotedScratch} FROM DISK = @path WITH REPLACE, CHECKSUM, {string.Join(", ", moveClauses)};";

                await restoreCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var scratchCounts = await ReadTableRowCountsAsync(scratchCsb.ConnectionString, cancellationToken)
                .ConfigureAwait(false);
            var scratchSums = await ReadAccountPostingSumsAsync(scratchCsb.ConnectionString, cancellationToken)
                .ConfigureAwait(false);

            var mismatch = CompareSnapshots(liveCounts, scratchCounts, liveSums, scratchSums);
            verificationResult = new RestoreVerificationResult(
                Matched: mismatch is null,
                MismatchReason: mismatch,
                TableRowCounts: scratchCounts,
                AccountPostingSums: scratchSums);
        }
        catch (Exception ex)
        {
            primaryException = ex;
            throw;
        }
        finally
        {
            SqlConnection.ClearAllPools();
            try
            {
                if (masterConn.State != ConnectionState.Open)
                {
                    await masterConn.OpenAsync(CancellationToken.None).ConfigureAwait(false);
                }

                await _dropScratchAsync(masterConn, scratchDatabaseName).ConfigureAwait(false);
            }
            catch (Exception cleanupEx)
            {
                if (primaryException is not null)
                {
                    throw new AggregateException(
                        "Restore verification failed and scratch database cleanup also failed.",
                        primaryException,
                        cleanupEx);
                }

                throw;
            }
        }

        return verificationResult;
    }

    private static string? CompareSnapshots(
        Dictionary<string, long> liveCounts,
        Dictionary<string, long> scratchCounts,
        Dictionary<int, decimal> liveSums,
        Dictionary<int, decimal> scratchSums)
    {
        if (liveCounts.Count != scratchCounts.Count)
        {
            return "table_count_mismatch";
        }

        foreach (var (table, liveCount) in liveCounts)
        {
            if (!scratchCounts.TryGetValue(table, out var restoredCount) || restoredCount != liveCount)
            {
                return $"row_count_mismatch:{table}";
            }
        }

        if (liveSums.Count != scratchSums.Count)
        {
            return "account_sum_count_mismatch";
        }

        foreach (var (accountId, liveSum) in liveSums)
        {
            if (!scratchSums.TryGetValue(accountId, out var restoredSum) || restoredSum != liveSum)
            {
                return $"posting_sum_mismatch:{accountId}";
            }
        }

        return null;
    }

    internal static async Task DropScratchDatabaseCoreAsync(SqlConnection masterConn, string scratchDatabaseName)
    {
        var quoted = QuoteIdentifier(scratchDatabaseName);
        await using var cmd = masterConn.CreateCommand();
        cmd.CommandTimeout = 60;
        cmd.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = scratchDatabaseName });
        cmd.CommandText = $"""
            IF DB_ID(@name) IS NOT NULL
            BEGIN
                ALTER DATABASE {quoted} SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE {quoted};
            END
            """;
        await cmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, long>> ReadTableRowCountsAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        var tables = new List<string>();
        await using (var listCmd = conn.CreateCommand())
        {
            listCmd.CommandText = """
                SELECT t.name
                FROM sys.tables t
                INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
                WHERE s.name = N'tt'
                ORDER BY t.name;
                """;
            await using var reader = await listCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                tables.Add(reader.GetString(0));
            }
        }

        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
            await using var countCmd = conn.CreateCommand();
            countCmd.CommandText = $"SELECT COUNT_BIG(*) FROM [tt].{QuoteIdentifier(table)};";
            var countObj = await countCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            counts[table] = Convert.ToInt64(countObj, System.Globalization.CultureInfo.InvariantCulture);
        }

        return counts;
    }

    private static async Task<Dictionary<int, decimal>> ReadAccountPostingSumsAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

        var sums = new Dictionary<int, decimal>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT p.account_id, COALESCE(SUM(p.amount), 0)
            FROM tt.postings p
            INNER JOIN tt.entries e ON e.id = p.entry_id
            WHERE e.posted = 1 AND p.account_id IS NOT NULL
            GROUP BY p.account_id
            ORDER BY p.account_id;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            sums[reader.GetInt32(0)] = reader.GetDecimal(1);
        }

        return sums;
    }

    private static string QuoteIdentifier(string identifier) =>
        $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";
}
