using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrueTally.Security;

public sealed record RecoveryKeyDocument
{
    [JsonPropertyName("version")]
    public required int Version { get; init; }

    [JsonPropertyName("kdf")]
    public required string Kdf { get; init; }

    [JsonPropertyName("iterations")]
    public required int Iterations { get; init; }

    [JsonPropertyName("saltBase64")]
    public required string SaltBase64 { get; init; }

    [JsonPropertyName("nonceBase64")]
    public required string NonceBase64 { get; init; }

    [JsonPropertyName("tagBase64")]
    public required string TagBase64 { get; init; }

    [JsonPropertyName("wrappedKeyBase64")]
    public required string WrappedKeyBase64 { get; init; }

    [JsonPropertyName("createdAt")]
    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>
/// Manages the 256-bit data key protected with <see cref="IKeyProtector"/> in <c>keys/data.key</c> and recovery wrapping (D-034, D-035).
/// </summary>
public sealed class DataKeyStore(
    string keysDirectory,
    IKeyProtector keyProtector,
    TimeProvider? timeProvider = null)
{
    public const int KeySizeBytes = 32;
    public const string DataKeyFileName = "data.key";
    public const string DataKeyPurpose = "truetally-data-key-v1";
    public const string RecoveryKdf = "PBKDF2-SHA256";
    public const int RecoveryIterations = 600_000;
    public const string RecoveryAad = "truetally-recovery-key-v1";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _keysDirectory = string.IsNullOrWhiteSpace(keysDirectory)
        ? throw new ArgumentException("Keys directory cannot be empty.", nameof(keysDirectory))
        : keysDirectory;

    private readonly IKeyProtector _keyProtector = keyProtector ?? throw new ArgumentNullException(nameof(keyProtector));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Lock _sync = new();

    public string DataKeyFilePath => Path.Combine(_keysDirectory, DataKeyFileName);

    public bool Exists => File.Exists(DataKeyFilePath);

    public bool CanReadDataKey()
    {
        lock (_sync)
        {
            if (!File.Exists(DataKeyFilePath))
            {
                return false;
            }

            byte[]? unprotected = null;
            try
            {
                var protectedBytes = File.ReadAllBytes(DataKeyFilePath);
                unprotected = _keyProtector.Unprotect(protectedBytes, DataKeyPurpose);
                return unprotected.Length == KeySizeBytes;
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return false;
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

    public byte[] GetOrCreateDataKey()
    {
        lock (_sync)
        {
            if (File.Exists(DataKeyFilePath))
            {
                var protectedBytes = File.ReadAllBytes(DataKeyFilePath);
                var unprotected = _keyProtector.Unprotect(protectedBytes, DataKeyPurpose);
                if (unprotected.Length != KeySizeBytes)
                {
                    CryptographicOperations.ZeroMemory(unprotected);
                    throw new InvalidDataException("Stored data key has invalid length.");
                }

                return unprotected;
            }

            Directory.CreateDirectory(_keysDirectory);
            var key = RandomNumberGenerator.GetBytes(KeySizeBytes);
            try
            {
                WriteProtectedKeyAtomicLocked(key, overwrite: false);
                return key;
            }
            catch (IOException) when (File.Exists(DataKeyFilePath))
            {
                CryptographicOperations.ZeroMemory(key);
                var protectedBytes = File.ReadAllBytes(DataKeyFilePath);
                return _keyProtector.Unprotect(protectedBytes, DataKeyPurpose);
            }
            catch
            {
                CryptographicOperations.ZeroMemory(key);
                throw;
            }
        }
    }

    public void ImportRecoveredDataKey(ReadOnlySpan<byte> plaintextKey)
    {
        if (plaintextKey.Length != KeySizeBytes)
        {
            throw new ArgumentException($"Data key must be {KeySizeBytes} bytes.", nameof(plaintextKey));
        }

        lock (_sync)
        {
            Directory.CreateDirectory(_keysDirectory);
            WriteProtectedKeyAtomicLocked(plaintextKey, overwrite: true);
        }
    }

    public static RecoveryKeyDocument WrapForRecovery(
        ReadOnlySpan<byte> dataKey,
        string recoveryPassphrase,
        TimeProvider? timeProvider = null)
    {
        if (dataKey.Length != KeySizeBytes)
        {
            throw new ArgumentException($"Data key must be {KeySizeBytes} bytes.", nameof(dataKey));
        }

        if (string.IsNullOrEmpty(recoveryPassphrase))
        {
            throw new ArgumentException("Recovery passphrase cannot be empty.", nameof(recoveryPassphrase));
        }

        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var wrapped = new byte[KeySizeBytes];
        var tag = new byte[16];
        var kek = new byte[KeySizeBytes];
        var passBytes = Encoding.UTF8.GetBytes(recoveryPassphrase);

        try
        {
            Rfc2898DeriveBytes.Pbkdf2(passBytes, salt, kek, RecoveryIterations, HashAlgorithmName.SHA256);
            using var aes = new AesGcm(kek, 16);
            aes.Encrypt(nonce, dataKey, wrapped, tag, Encoding.UTF8.GetBytes(RecoveryAad));

            return new RecoveryKeyDocument
            {
                Version = 1,
                Kdf = RecoveryKdf,
                Iterations = RecoveryIterations,
                SaltBase64 = Convert.ToBase64String(salt),
                NonceBase64 = Convert.ToBase64String(nonce),
                TagBase64 = Convert.ToBase64String(tag),
                WrappedKeyBase64 = Convert.ToBase64String(wrapped),
                CreatedAt = (timeProvider ?? TimeProvider.System).GetUtcNow(),
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passBytes);
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    public static byte[] UnwrapFromRecovery(RecoveryKeyDocument document, string recoveryPassphrase)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrEmpty(recoveryPassphrase))
        {
            throw new ArgumentException("Recovery passphrase cannot be empty.", nameof(recoveryPassphrase));
        }

        if (document.Version != 1
            || !string.Equals(document.Kdf, RecoveryKdf, StringComparison.Ordinal)
            || document.Iterations < RecoveryIterations)
        {
            throw new CryptographicException("Unsupported or invalid recovery key format.");
        }

        byte[] salt;
        byte[] nonce;
        byte[] tag;
        byte[] wrapped;
        try
        {
            salt = Convert.FromBase64String(document.SaltBase64);
            nonce = Convert.FromBase64String(document.NonceBase64);
            tag = Convert.FromBase64String(document.TagBase64);
            wrapped = Convert.FromBase64String(document.WrappedKeyBase64);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("Recovery key payload contains invalid base64.", ex);
        }

        if (salt.Length < 16 || nonce.Length != 12 || tag.Length != 16 || wrapped.Length != KeySizeBytes)
        {
            throw new CryptographicException("Recovery key payload dimensions are invalid.");
        }

        var kek = new byte[KeySizeBytes];
        var plaintext = new byte[KeySizeBytes];
        var passBytes = Encoding.UTF8.GetBytes(recoveryPassphrase);

        try
        {
            Rfc2898DeriveBytes.Pbkdf2(passBytes, salt, kek, document.Iterations, HashAlgorithmName.SHA256);
            using var aes = new AesGcm(kek, 16);
            aes.Decrypt(nonce, wrapped, tag, plaintext, Encoding.UTF8.GetBytes(RecoveryAad));
            return plaintext;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passBytes);
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    public async Task WriteRecoveryKeyFileAsync(
        string outputPath,
        string recoveryPassphrase,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Output path cannot be empty.", nameof(outputPath));
        }

        var dataKey = GetOrCreateDataKey();
        RecoveryKeyDocument doc;
        try
        {
            doc = WrapForRecovery(dataKey, recoveryPassphrase, _timeProvider);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath))!;
        Directory.CreateDirectory(directory);

        var tempPath = Path.Combine(directory, $"recovery.{Guid.NewGuid():N}.tmp");
        try
        {
            var json = JsonSerializer.Serialize(doc, JsonOptions);
            await File.WriteAllTextAsync(tempPath, json, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, outputPath, overwrite: true);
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

    public async Task RecoverFromFileAsync(
        string recoveryKeyPath,
        string recoveryPassphrase,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(recoveryKeyPath) || !File.Exists(recoveryKeyPath))
        {
            throw new FileNotFoundException("Recovery key file not found.", recoveryKeyPath);
        }

        RecoveryKeyDocument? doc;
        await using (var stream = new FileStream(recoveryKeyPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            doc = await JsonSerializer.DeserializeAsync<RecoveryKeyDocument>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }

        if (doc is null)
        {
            throw new CryptographicException("Recovery key file is empty.");
        }

        var recoveredKey = UnwrapFromRecovery(doc, recoveryPassphrase);
        try
        {
            ImportRecoveredDataKey(recoveredKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(recoveredKey);
        }
    }

    private void WriteProtectedKeyAtomicLocked(ReadOnlySpan<byte> plaintextKey, bool overwrite)
    {
        var protectedBytes = _keyProtector.Protect(plaintextKey, DataKeyPurpose);
        var tempPath = Path.Combine(_keysDirectory, $"{DataKeyFileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tempPath, protectedBytes);
            File.Move(tempPath, DataKeyFilePath, overwrite);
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
}
