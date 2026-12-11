using System.Security.Cryptography;
using System.Text;

namespace TrueTally.Security;

/// <summary>
/// Stores the owner's OpenAI API key protected with <see cref="IKeyProtector"/> in <c>keys/openai.key</c> (D-034).
/// Never stores secrets in appsettings, environment variables, or the database.
/// </summary>
public sealed class OpenAiKeyStore(
    string keysDirectory,
    IKeyProtector keyProtector)
{
    public const string KeyFileName = "openai.key";
    public const string KeyPurpose = "truetally-openai-key-v1";
    public const int MaxKeyLength = 300;

    private readonly string _keysDirectory = string.IsNullOrWhiteSpace(keysDirectory)
        ? throw new ArgumentException("Keys directory cannot be empty.", nameof(keysDirectory))
        : keysDirectory;

    private readonly IKeyProtector _keyProtector = keyProtector ?? throw new ArgumentNullException(nameof(keyProtector));
    private readonly Lock _sync = new();

    public string KeyFilePath => Path.Combine(_keysDirectory, KeyFileName);

    public bool Exists => File.Exists(KeyFilePath);

    public bool CanReadKey() => TryReadApiKey() is not null;

    public string? TryReadApiKey()
    {
        lock (_sync)
        {
            if (!File.Exists(KeyFilePath))
            {
                return null;
            }

            byte[]? unprotected = null;
            try
            {
                var protectedBytes = File.ReadAllBytes(KeyFilePath);
                unprotected = _keyProtector.Unprotect(protectedBytes, KeyPurpose);
                if (unprotected.Length == 0)
                {
                    return null;
                }

                var value = Encoding.UTF8.GetString(unprotected).Trim();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return null;
            }
            finally
            {
                if (unprotected is not null)
                {
                    CryptographicOperations.ZeroMemory(unprotected);
                }
            }
        }
    }

    public void SaveApiKey(string apiKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        var trimmed = apiKey.Trim();
        if (trimmed.Length > MaxKeyLength || trimmed.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException("OpenAI API key must be 1 to 300 non-whitespace characters.", nameof(apiKey));
        }

        byte[]? plainBytes = null;
        try
        {
            plainBytes = Encoding.UTF8.GetBytes(trimmed);
            var protectedBytes = _keyProtector.Protect(plainBytes, KeyPurpose);

            lock (_sync)
            {
                Directory.CreateDirectory(_keysDirectory);
                var tmpPath = KeyFilePath + ".tmp";
                File.WriteAllBytes(tmpPath, protectedBytes);
                File.Move(tmpPath, KeyFilePath, overwrite: true);
            }
        }
        finally
        {
            if (plainBytes is not null)
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            if (File.Exists(KeyFilePath))
            {
                File.Delete(KeyFilePath);
            }
        }
    }
}
