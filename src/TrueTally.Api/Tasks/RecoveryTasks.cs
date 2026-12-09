using System.Security.Cryptography;
using TrueTally.Api.Hosting;
using TrueTally.Security;

namespace TrueTally.Api.Tasks;

internal static class TaskArgumentHelpers
{
    public static string? GetFlagValue(IReadOnlyList<string> args, string flagName)
    {
        var prefix = flagName + "=";
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (arg.Equals(flagName, StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    return args[i + 1];
                }

                return null;
            }

            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return arg[prefix.Length..];
            }
        }

        return null;
    }
}

public sealed class CreateRecoveryKeyTask(
    DataKeyStore dataKeyStore,
    IConsolePrompt consolePrompt) : ITrueTallyTask
{
    public string Name => "create-recovery-key";

    public async Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var outPath = TaskArgumentHelpers.GetFlagValue(args, "--out");
        if (string.IsNullOrWhiteSpace(outPath))
        {
            await Console.Error.WriteLineAsync("Missing required --out <path> argument.").ConfigureAwait(false);
            return 1;
        }

        var first = await consolePrompt.ReadSecretAsync("Enter recovery passphrase: ", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(first) || first.Length > 200)
        {
            await Console.Error.WriteLineAsync("Recovery passphrase must be between 1 and 200 characters.").ConfigureAwait(false);
            return 1;
        }

        var second = await consolePrompt.ReadSecretAsync("Confirm recovery passphrase: ", cancellationToken).ConfigureAwait(false);
        if (!string.Equals(first, second, StringComparison.Ordinal))
        {
            await Console.Error.WriteLineAsync("Recovery passphrases do not match.").ConfigureAwait(false);
            return 1;
        }

        await dataKeyStore.WriteRecoveryKeyFileAsync(outPath, first, cancellationToken).ConfigureAwait(false);
        await Console.Out.WriteLineAsync("Recovery key written.").ConfigureAwait(false);
        return 0;
    }
}

public sealed class RecoverKeyTask(
    DataKeyStore dataKeyStore,
    IConsolePrompt consolePrompt) : ITrueTallyTask
{
    public string Name => "recover";

    public async Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var keyPath = TaskArgumentHelpers.GetFlagValue(args, "--recovery-key");
        if (string.IsNullOrWhiteSpace(keyPath) || !File.Exists(keyPath))
        {
            await Console.Error.WriteLineAsync("Missing or nonexistent --recovery-key <path> file.").ConfigureAwait(false);
            return 1;
        }

        var passphrase = await consolePrompt.ReadSecretAsync("Enter recovery passphrase: ", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(passphrase))
        {
            await Console.Error.WriteLineAsync("Recovery passphrase cannot be empty.").ConfigureAwait(false);
            return 1;
        }

        try
        {
            await dataKeyStore.RecoverFromFileAsync(keyPath, passphrase, cancellationToken).ConfigureAwait(false);
            await Console.Out.WriteLineAsync("Data key recovered.").ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or System.Text.Json.JsonException)
        {
            await Console.Error.WriteLineAsync("Failed to unwrap recovery key: wrong passphrase or invalid file.").ConfigureAwait(false);
            return 1;
        }
    }
}
