using TrueTally.Api.Hosting;
using TrueTally.Security;

namespace TrueTally.Api.Tasks;

public sealed class SetOpenAiKeyTask(
    OpenAiKeyStore openAiKeyStore,
    IConsolePrompt consolePrompt) : ITrueTallyTask
{
    public string Name => "set-openai-key";

    public async Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var key = await consolePrompt.ReadSecretAsync("Enter OpenAI API key: ", cancellationToken).ConfigureAwait(false);
        var trimmed = key?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > OpenAiKeyStore.MaxKeyLength || trimmed.Any(char.IsWhiteSpace))
        {
            await Console.Error.WriteLineAsync("OpenAI API key must be 1 to 300 non-whitespace characters.").ConfigureAwait(false);
            return 1;
        }

        openAiKeyStore.SaveApiKey(trimmed);
        await Console.Out.WriteLineAsync("OpenAI API key updated.").ConfigureAwait(false);
        return 0;
    }
}
