using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrueTally.Security;

public sealed record UnlockHashDocument
{
    [JsonPropertyName("algorithm")]
    public required string Algorithm { get; init; }

    [JsonPropertyName("iterations")]
    public required int Iterations { get; init; }

    [JsonPropertyName("saltBase64")]
    public required string SaltBase64 { get; init; }

    [JsonPropertyName("hashBase64")]
    public required string HashBase64 { get; init; }

    [JsonPropertyName("updatedAt")]
    public required DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>
/// Manages PBKDF2-SHA256 passphrase hashing and storage in <c>keys/unlock.json</c> (D-031).
/// </summary>
public sealed class UnlockPassphraseStore(string keysDirectory, TimeProvider? timeProvider = null) : IDisposable
{
    public const int Pbkdf2Iterations = 600_000;
    public const int SaltSizeBytes = 16;
    public const int HashSizeBytes = 32;
    public const string AlgorithmName = "PBKDF2-SHA256";
    public const string UnlockFileName = "unlock.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _unlockFilePath = Path.Combine(
        string.IsNullOrWhiteSpace(keysDirectory)
            ? throw new ArgumentException("Keys directory cannot be empty.", nameof(keysDirectory))
            : keysDirectory,
        UnlockFileName);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string UnlockFilePath => _unlockFilePath;

    public bool Exists => File.Exists(_unlockFilePath);

    public static UnlockHashDocument HashPassphrase(string passphrase, TimeProvider? timeProvider = null)
    {
        if (string.IsNullOrEmpty(passphrase))
        {
            throw new ArgumentException("Passphrase cannot be empty.", nameof(passphrase));
        }

        Span<byte> salt = stackalloc byte[SaltSizeBytes];
        RandomNumberGenerator.Fill(salt);

        Span<byte> hash = stackalloc byte[HashSizeBytes];
        var passwordBytes = Encoding.UTF8.GetBytes(passphrase);
        try
        {
            Rfc2898DeriveBytes.Pbkdf2(
                passwordBytes,
                salt,
                hash,
                Pbkdf2Iterations,
                HashAlgorithmName.SHA256);

            return new UnlockHashDocument
            {
                Algorithm = AlgorithmName,
                Iterations = Pbkdf2Iterations,
                SaltBase64 = Convert.ToBase64String(salt),
                HashBase64 = Convert.ToBase64String(hash),
                UpdatedAt = (timeProvider ?? TimeProvider.System).GetUtcNow(),
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    public static bool VerifyAgainstDocument(string passphrase, UnlockHashDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrEmpty(passphrase)
            || !string.Equals(document.Algorithm, AlgorithmName, StringComparison.Ordinal)
            || document.Iterations < Pbkdf2Iterations)
        {
            return false;
        }

        byte[] salt;
        byte[] expectedHash;
        try
        {
            salt = Convert.FromBase64String(document.SaltBase64);
            expectedHash = Convert.FromBase64String(document.HashBase64);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length < SaltSizeBytes || expectedHash.Length != HashSizeBytes)
        {
            return false;
        }

        var actualHash = new byte[expectedHash.Length];
        var passwordBytes = Encoding.UTF8.GetBytes(passphrase);
        try
        {
            Rfc2898DeriveBytes.Pbkdf2(
                passwordBytes,
                salt,
                actualHash,
                document.Iterations,
                HashAlgorithmName.SHA256);

            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(actualHash);
        }
    }

    public async Task SavePassphraseAsync(string passphrase, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(passphrase))
        {
            throw new ArgumentException("Passphrase cannot be empty.", nameof(passphrase));
        }

        var document = HashPassphrase(passphrase, _timeProvider);
        var json = JsonSerializer.Serialize(document, JsonOptions);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_unlockFilePath)!;
            Directory.CreateDirectory(directory);

            var tempPath = Path.Combine(directory, $"{UnlockFileName}.{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                File.Move(tempPath, _unlockFilePath, overwrite: true);
            }
            catch
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }

                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> VerifyAsync(string passphrase, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(passphrase))
        {
            return false;
        }

        UnlockHashDocument? document;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_unlockFilePath))
            {
                return false;
            }

            await using var stream = new FileStream(
                _unlockFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);

            document = await JsonSerializer.DeserializeAsync<UnlockHashDocument>(
                stream,
                JsonOptions,
                cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return false;
        }
        finally
        {
            _gate.Release();
        }

        return document is not null && VerifyAgainstDocument(passphrase, document);
    }

    public async Task EnsureInitializedIfMissingAsync(
        string passphrase,
        CancellationToken cancellationToken = default)
    {
        if (Exists)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(_unlockFilePath))
            {
                return;
            }

            var document = HashPassphrase(passphrase, _timeProvider);
            var json = JsonSerializer.Serialize(document, JsonOptions);

            var directory = Path.GetDirectoryName(_unlockFilePath)!;
            Directory.CreateDirectory(directory);

            var tempPath = Path.Combine(directory, $"{UnlockFileName}.{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
                File.Move(tempPath, _unlockFilePath, overwrite: false);
            }
            catch (IOException) when (File.Exists(_unlockFilePath))
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }

                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
