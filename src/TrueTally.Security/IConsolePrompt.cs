using System.Text;

namespace TrueTally.Security;

/// <summary>
/// Interactive prompt abstraction for admin tasks that read passphrases without echoing to console.
/// </summary>
public interface IConsolePrompt
{
    ValueTask<string> ReadSecretAsync(string prompt, CancellationToken cancellationToken = default);
}

public sealed class SystemConsolePrompt : IConsolePrompt
{
    public ValueTask<string> ReadSecretAsync(string prompt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        cancellationToken.ThrowIfCancellationRequested();

        Console.Out.Write(prompt);

        if (Console.IsInputRedirected)
        {
            var redirected = Console.In.ReadLine() ?? string.Empty;
            Console.Out.WriteLine();
            return ValueTask.FromResult(redirected);
        }

        var buffer = new StringBuilder();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var keyInfo = Console.ReadKey(intercept: true);
            if (keyInfo.Key == ConsoleKey.Enter)
            {
                Console.Out.WriteLine();
                return ValueTask.FromResult(buffer.ToString());
            }

            if (keyInfo.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Length--;
                }

                continue;
            }

            if (!char.IsControl(keyInfo.KeyChar))
            {
                buffer.Append(keyInfo.KeyChar);
            }
        }
    }
}
