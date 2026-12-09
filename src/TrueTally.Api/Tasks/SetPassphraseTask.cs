using TrueTally.Api.Hosting;
using TrueTally.Security;

namespace TrueTally.Api.Tasks;

public sealed class SetPassphraseTask(
    UnlockPassphraseStore passphraseStore,
    IConsolePrompt consolePrompt) : ITrueTallyTask
{
    public const int MaxPassphraseLength = 200;

    public string Name => "set-passphrase";

    public async Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var first = await consolePrompt.ReadSecretAsync("Enter new unlock passphrase: ", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(first) || first.Length > MaxPassphraseLength)
        {
            await Console.Error.WriteLineAsync("Passphrase must be between 1 and 200 characters.").ConfigureAwait(false);
            return 1;
        }

        var second = await consolePrompt.ReadSecretAsync("Confirm unlock passphrase: ", cancellationToken).ConfigureAwait(false);
        if (!string.Equals(first, second, StringComparison.Ordinal))
        {
            await Console.Error.WriteLineAsync("Passphrases do not match.").ConfigureAwait(false);
            return 1;
        }

        await passphraseStore.SavePassphraseAsync(first, cancellationToken).ConfigureAwait(false);
        await Console.Out.WriteLineAsync("Unlock passphrase updated.").ConfigureAwait(false);
        return 0;
    }
}
