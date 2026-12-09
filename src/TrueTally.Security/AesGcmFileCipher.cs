using System.Buffers.Binary;
using System.Security.Cryptography;

namespace TrueTally.Security;

/// <summary>
/// Streaming chunked AES-256-GCM encryption for documents and database backup files.
/// </summary>
public static class AesGcmFileCipher
{
    public const int DefaultChunkSize = 64 * 1024;
    private const int BaseNonceLength = 12;
    private const int TagLength = 16;
    private static readonly byte[] Magic = "TTENC1"u8.ToArray();

    public static async Task EncryptStreamAsync(
        Stream plaintext,
        Stream output,
        ReadOnlyMemory<byte> key,
        ReadOnlyMemory<byte> contextAad,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(output);
        if (key.Length != DataKeyStore.KeySizeBytes)
        {
            throw new ArgumentException($"Key must be {DataKeyStore.KeySizeBytes} bytes.", nameof(key));
        }

        var baseNonce = RandomNumberGenerator.GetBytes(BaseNonceLength);
        var header = new byte[Magic.Length + 1 + 4 + BaseNonceLength];
        Magic.CopyTo(header, 0);
        header[Magic.Length] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(Magic.Length + 1, 4), DefaultChunkSize);
        baseNonce.CopyTo(header, Magic.Length + 5);

        await output.WriteAsync(header, cancellationToken).ConfigureAwait(false);

        using var aes = new AesGcm(key.Span, TagLength);
        var buffer = new byte[DefaultChunkSize];
        var ciphertextBuffer = new byte[DefaultChunkSize];
        var tagBuffer = new byte[TagLength];
        var aadBuffer = new byte[contextAad.Length + 9];
        contextAad.Span.CopyTo(aadBuffer);

        var chunkIndex = 0UL;
        var eofWritten = false;

        while (!eofWritten)
        {
            var bytesRead = await ReadFullChunkAsync(plaintext, buffer, cancellationToken).ConfigureAwait(false);
            var isFinal = bytesRead < DefaultChunkSize;

            if (isFinal)
            {
                eofWritten = true;
            }
            else
            {
                // Peek 1 byte isn't possible on non-seekable streams; instead emit final marker when bytesRead == 0.
                isFinal = false;
            }

            WriteChunk(
                aes,
                baseNonce,
                chunkIndex,
                isFinal,
                aadBuffer,
                contextAad.Length,
                buffer.AsSpan(0, bytesRead),
                ciphertextBuffer.AsSpan(0, bytesRead),
                tagBuffer);

            var chunkHeader = new byte[5];
            BinaryPrimitives.WriteInt32LittleEndian(chunkHeader.AsSpan(0, 4), bytesRead);
            chunkHeader[4] = isFinal ? (byte)1 : (byte)0;

            await output.WriteAsync(chunkHeader, cancellationToken).ConfigureAwait(false);
            if (bytesRead > 0)
            {
                await output.WriteAsync(ciphertextBuffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
            }

            await output.WriteAsync(tagBuffer, cancellationToken).ConfigureAwait(false);
            chunkIndex++;
        }
    }

    public static async Task DecryptStreamAsync(
        Stream encrypted,
        Stream output,
        ReadOnlyMemory<byte> key,
        ReadOnlyMemory<byte> contextAad,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        ArgumentNullException.ThrowIfNull(output);
        if (key.Length != DataKeyStore.KeySizeBytes)
        {
            throw new ArgumentException($"Key must be {DataKeyStore.KeySizeBytes} bytes.", nameof(key));
        }

        var header = new byte[Magic.Length + 1 + 4 + BaseNonceLength];
        await ReadExactOrThrowAsync(encrypted, header, cancellationToken).ConfigureAwait(false);

        if (!header.AsSpan(0, Magic.Length).SequenceEqual(Magic) || header[Magic.Length] != 1)
        {
            throw new CryptographicException("Invalid encrypted file header.");
        }

        var maxChunkSize = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(Magic.Length + 1, 4));
        if (maxChunkSize is <= 0 or > 4 * 1024 * 1024)
        {
            throw new CryptographicException("Invalid encrypted chunk size.");
        }

        var baseNonce = header.AsSpan(Magic.Length + 5, BaseNonceLength).ToArray();
        var nonce = new byte[BaseNonceLength];
        using var aes = new AesGcm(key.Span, TagLength);

        var cipherBuffer = new byte[maxChunkSize];
        var plainBuffer = new byte[maxChunkSize];
        var tagBuffer = new byte[TagLength];
        var chunkHeader = new byte[5];
        var aadBuffer = new byte[contextAad.Length + 9];
        contextAad.Span.CopyTo(aadBuffer);

        var chunkIndex = 0UL;
        var sawFinal = false;

        while (!sawFinal)
        {
            await ReadExactOrThrowAsync(encrypted, chunkHeader, cancellationToken).ConfigureAwait(false);
            var chunkLength = BinaryPrimitives.ReadInt32LittleEndian(chunkHeader.AsSpan(0, 4));
            var isFinal = chunkHeader[4] switch
            {
                0 => false,
                1 => true,
                _ => throw new CryptographicException("Invalid encrypted chunk terminator flag."),
            };

            if (chunkLength < 0 || chunkLength > maxChunkSize)
            {
                throw new CryptographicException("Invalid encrypted chunk length.");
            }

            if (chunkLength > 0)
            {
                await ReadExactOrThrowAsync(encrypted, cipherBuffer.AsMemory(0, chunkLength), cancellationToken)
                    .ConfigureAwait(false);
            }

            await ReadExactOrThrowAsync(encrypted, tagBuffer, cancellationToken).ConfigureAwait(false);

            DeriveChunkNonce(baseNonce, chunkIndex, nonce);

            BinaryPrimitives.WriteUInt64LittleEndian(aadBuffer.AsSpan(contextAad.Length, 8), chunkIndex);
            aadBuffer[contextAad.Length + 8] = isFinal ? (byte)1 : (byte)0;

            aes.Decrypt(
                nonce,
                cipherBuffer.AsSpan(0, chunkLength),
                tagBuffer,
                plainBuffer.AsSpan(0, chunkLength),
                aadBuffer);

            if (chunkLength > 0)
            {
                await output.WriteAsync(plainBuffer.AsMemory(0, chunkLength), cancellationToken).ConfigureAwait(false);
            }

            sawFinal = isFinal;
            chunkIndex++;
        }

        var trailingProbe = new byte[1];
        if (await encrypted.ReadAsync(trailingProbe, cancellationToken).ConfigureAwait(false) != 0)
        {
            throw new CryptographicException("Unexpected trailing data after final encrypted chunk.");
        }
    }

    private static void WriteChunk(
        AesGcm aes,
        ReadOnlySpan<byte> baseNonce,
        ulong chunkIndex,
        bool isFinal,
        Span<byte> aadBuffer,
        int contextLen,
        ReadOnlySpan<byte> plain,
        Span<byte> cipher,
        Span<byte> tag)
    {
        Span<byte> nonce = stackalloc byte[BaseNonceLength];
        DeriveChunkNonce(baseNonce, chunkIndex, nonce);
        BinaryPrimitives.WriteUInt64LittleEndian(aadBuffer.Slice(contextLen, 8), chunkIndex);
        aadBuffer[contextLen + 8] = isFinal ? (byte)1 : (byte)0;
        aes.Encrypt(nonce, plain, cipher, tag, aadBuffer);
    }

    private static void DeriveChunkNonce(ReadOnlySpan<byte> baseNonce, ulong chunkIndex, Span<byte> target)
    {
        baseNonce.CopyTo(target);
        Span<byte> counterBytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(counterBytes, chunkIndex);
        for (var i = 0; i < 8; i++)
        {
            target[BaseNonceLength - 8 + i] ^= counterBytes[i];
        }
    }

    private static async Task<int> ReadFullChunkAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static async Task ReadExactOrThrowAsync(Stream stream, Memory<byte> destination, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < destination.Length)
        {
            var read = await stream.ReadAsync(destination[offset..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new CryptographicException("Encrypted file ended unexpectedly.");
            }

            offset += read;
        }
    }
}
