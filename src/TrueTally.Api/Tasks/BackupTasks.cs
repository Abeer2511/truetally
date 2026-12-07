using TrueTally.Api.Backups;
using TrueTally.Api.Hosting;
using TrueTally.Security;

namespace TrueTally.Api.Tasks;

public sealed class RestoreTestTask(IServiceProvider serviceProvider) : ITrueTallyTask
{
    public string Name => "restore-test";

    public async Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var backupService = serviceProvider.GetService<BackupService>();
        if (backupService is null)
        {
            await Console.Error.WriteLineAsync("Database connection string is not configured.")
                .ConfigureAwait(false);
            return 1;
        }

        var result = await backupService
            .RunRestoreTestAsync("TrueTally_RestoreTest", cancellationToken)
            .ConfigureAwait(false);

        if (!result.Matched)
        {
            await Console.Error
                .WriteLineAsync($"Restore test failed ({result.MismatchReason ?? "mismatch"}).").ConfigureAwait(false);
            return 1;
        }

        await Console.Out.WriteLineAsync("Restore test passed").ConfigureAwait(false);
        return 0;
    }
}

public sealed class DecryptBackupTask(DataKeyStore dataKeyStore) : ITrueTallyTask
{
    public string Name => "decrypt-backup";

    public async Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var inPath = TaskArgumentHelpers.GetFlagValue(args, "--in");
        var outPath = TaskArgumentHelpers.GetFlagValue(args, "--out");
        if (string.IsNullOrWhiteSpace(inPath) || string.IsNullOrWhiteSpace(outPath))
        {
            await Console.Error.WriteLineAsync("Missing required --in <enc> and --out <bak> arguments.")
                .ConfigureAwait(false);
            return 1;
        }

        await BackupService.DecryptBackupAsync(dataKeyStore, inPath, outPath, cancellationToken).ConfigureAwait(false);
        await Console.Out.WriteLineAsync("Backup decrypted.").ConfigureAwait(false);
        return 0;
    }
}
