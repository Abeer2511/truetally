using System.Security.Cryptography;
using System.Text;

namespace TrueTally.Security;

public sealed record StoredDocumentResult(
    string Sha256Hex,
    byte[] Sha256Bytes,
    string StoredPath,
    int SizeBytes,
    bool AlreadyExists);

/// <summary>
/// Stores and reads AES-256-GCM encrypted files named by lowercase plaintext SHA-256 (architecture §6).
/// </summary>
public sealed class EncryptedDocumentStore(
    string documentsDirectory,
    DataKeyStore dataKeyStore)
{
    private readonly string _documentsDirectory = string.IsNullOrWhiteSpace(documentsDirectory)
        ? throw new ArgumentException("Documents directory cannot be empty.", nameof(documentsDirectory))
        : documentsDirectory;

    private readonly DataKeyStore _dataKeyStore = dataKeyStore ?? throw new ArgumentNullException(nameof(dataKeyStore));

    public string DocumentsDirectory => _documentsDirectory;

    public async Task<StoredDocumentResult> StoreAsync(
        byte[] plaintextBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintextBytes);

        var sha256Bytes = SHA256.HashData(plaintextBytes);
        var sha256Hex = Convert.ToHexStringLower(sha256Bytes);
        var targetPath = ResolvePath(sha256Hex);

        Directory.CreateDirectory(_documentsDirectory);
        if (File.Exists(targetPath))
        {
            return new StoredDocumentResult(sha256Hex, sha256Bytes, targetPath, plaintextBytes.Length, AlreadyExists: true);
        }

        var dataKey = _dataKeyStore.GetOrCreateDataKey();
        var tempPath = Path.Combine(_documentsDirectory, $"{sha256Hex}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var plainStream = new MemoryStream(plaintextBytes, writable: false))
            await using (var outStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await AesGcmFileCipher.EncryptStreamAsync(
                    plainStream,
                    outStream,
                    dataKey,
                    Encoding.UTF8.GetBytes(sha256Hex),
                    cancellationToken).ConfigureAwait(false);
            }

            try
            {
                File.Move(tempPath, targetPath, overwrite: false);
                return new StoredDocumentResult(sha256Hex, sha256Bytes, targetPath, plaintextBytes.Length, AlreadyExists: false);
            }
            catch (IOException) when (File.Exists(targetPath))
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }

                return new StoredDocumentResult(sha256Hex, sha256Bytes, targetPath, plaintextBytes.Length, AlreadyExists: true);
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
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    public async Task<byte[]> ReadDecryptedAsync(string sha256Hex, CancellationToken cancellationToken = default)
    {
        ValidateSha256Hex(sha256Hex);
        var path = ResolvePath(sha256Hex);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Stored document was not found.", sha256Hex);
        }

        var dataKey = _dataKeyStore.GetOrCreateDataKey();
        try
        {
            await using var inStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var outStream = new MemoryStream();
            await AesGcmFileCipher.DecryptStreamAsync(
                inStream,
                outStream,
                dataKey,
                Encoding.UTF8.GetBytes(sha256Hex),
                cancellationToken).ConfigureAwait(false);

            var plaintext = outStream.ToArray();
            var actualHash = Convert.ToHexStringLower(SHA256.HashData(plaintext));
            if (!string.Equals(actualHash, sha256Hex, StringComparison.Ordinal))
            {
                throw new CryptographicException("Decrypted document hash does not match expected SHA-256.");
            }

            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    public IReadOnlyList<string> ListStoredHashes()
    {
        if (!Directory.Exists(_documentsDirectory))
        {
            return [];
        }

        return Directory.EnumerateFiles(_documentsDirectory)
            .Select(Path.GetFileName)
            .Where(static name => name is not null && IsValidSha256Hex(name))
            .Cast<string>()
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToArray();
    }

    public string ResolvePath(string sha256Hex)
    {
        ValidateSha256Hex(sha256Hex);
        return Path.Combine(_documentsDirectory, sha256Hex);
    }

    public static bool IsValidSha256Hex(string? value) =>
        value is { Length: 64 }
        && value.All(static c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    private static void ValidateSha256Hex(string sha256Hex)
    {
        if (!IsValidSha256Hex(sha256Hex))
        {
            throw new ArgumentException("SHA-256 identifier must be 64 lowercase hexadecimal characters.", nameof(sha256Hex));
        }
    }
}
