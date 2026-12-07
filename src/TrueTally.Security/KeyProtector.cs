using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace TrueTally.Security;

/// <summary>
/// Protects local key material (DPAPI CurrentUser in production; deterministic test double in isolated tests).
/// </summary>
public interface IKeyProtector
{
    byte[] Protect(ReadOnlySpan<byte> plaintext, string? purpose = null);

    byte[] Unprotect(ReadOnlySpan<byte> ciphertext, string? purpose = null);
}

public sealed class InMemoryTestKeyProtector : IKeyProtector
{
    private readonly byte[] _masterKey;

    public InMemoryTestKeyProtector(byte[]? masterKey = null)
    {
        if (masterKey is null)
        {
            _masterKey = RandomNumberGenerator.GetBytes(32);
        }
        else
        {
            if (masterKey.Length != 32)
            {
                throw new ArgumentException("Master key must be 32 bytes.", nameof(masterKey));
            }

            _masterKey = [.. masterKey];
        }
    }

    public byte[] Protect(ReadOnlySpan<byte> plaintext, string? purpose = null)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        var aad = purpose is null ? [] : Encoding.UTF8.GetBytes(purpose);

        using var aes = new AesGcm(_masterKey, 16);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);

        var output = new byte[12 + 16 + ciphertext.Length];
        nonce.CopyTo(output, 0);
        tag.CopyTo(output, 12);
        ciphertext.CopyTo(output, 28);
        return output;
    }

    public byte[] Unprotect(ReadOnlySpan<byte> ciphertext, string? purpose = null)
    {
        if (ciphertext.Length < 28)
        {
            throw new CryptographicException("Protected payload is truncated.");
        }

        var nonce = ciphertext[..12];
        var tag = ciphertext[12..28];
        var encrypted = ciphertext[28..];
        var plaintext = new byte[encrypted.Length];
        var aad = purpose is null ? [] : Encoding.UTF8.GetBytes(purpose);

        using var aes = new AesGcm(_masterKey, 16);
        aes.Decrypt(nonce, encrypted, tag, plaintext, aad);
        return plaintext;
    }
}

[SupportedOSPlatform("windows")]
public sealed class DpapiKeyProtector : IKeyProtector
{
    private const int CryptProtectUiForbidden = 0x1;

    public byte[] Protect(ReadOnlySpan<byte> plaintext, string? purpose = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPI is supported only on Windows.");
        }

        return CryptProtectOrUnprotect(protect: true, plaintext, purpose);
    }

    public byte[] Unprotect(ReadOnlySpan<byte> ciphertext, string? purpose = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPI is supported only on Windows.");
        }

        return CryptProtectOrUnprotect(protect: false, ciphertext, purpose);
    }

    private static byte[] CryptProtectOrUnprotect(
        bool protect,
        ReadOnlySpan<byte> input,
        string? purpose)
    {
        var entropyBytes = purpose is null ? [] : SHA256.HashData(Encoding.UTF8.GetBytes(purpose));
        var inputCopy = input.ToArray();
        var inputHandle = inputCopy.Length > 0 ? GCHandle.Alloc(inputCopy, GCHandleType.Pinned) : default;
        var entropyHandle = entropyBytes.Length > 0 ? GCHandle.Alloc(entropyBytes, GCHandleType.Pinned) : default;

        try
        {
            var dataIn = new DataBlob
            {
                cbData = (uint)inputCopy.Length,
                pbData = inputHandle.IsAllocated ? inputHandle.AddrOfPinnedObject() : nint.Zero,
            };

            var entropy = new DataBlob
            {
                cbData = (uint)entropyBytes.Length,
                pbData = entropyHandle.IsAllocated ? entropyHandle.AddrOfPinnedObject() : nint.Zero,
            };

            DataBlob dataOut;
            var ok = protect
                ? (entropyHandle.IsAllocated
                    ? NativeMethods.CryptProtectData(ref dataIn, null, ref entropy, nint.Zero, nint.Zero, CryptProtectUiForbidden, out dataOut)
                    : NativeMethods.CryptProtectData(ref dataIn, null, nint.Zero, nint.Zero, nint.Zero, CryptProtectUiForbidden, out dataOut))
                : (entropyHandle.IsAllocated
                    ? NativeMethods.CryptUnprotectData(ref dataIn, nint.Zero, ref entropy, nint.Zero, nint.Zero, CryptProtectUiForbidden, out dataOut)
                    : NativeMethods.CryptUnprotectData(ref dataIn, nint.Zero, nint.Zero, nint.Zero, nint.Zero, CryptProtectUiForbidden, out dataOut));

            if (!ok)
            {
                throw new CryptographicException(Marshal.GetLastWin32Error());
            }

            try
            {
                var result = new byte[dataOut.cbData];
                if (dataOut.cbData > 0)
                {
                    Marshal.Copy(dataOut.pbData, result, 0, (int)dataOut.cbData);
                }

                return result;
            }
            finally
            {
                if (dataOut.pbData != nint.Zero)
                {
                    if (dataOut.cbData > 0)
                    {
                        var zeros = new byte[dataOut.cbData];
                        Marshal.Copy(zeros, 0, dataOut.pbData, (int)dataOut.cbData);
                    }

                    NativeMethods.LocalFree(dataOut.pbData);
                }
            }
        }
        finally
        {
            if (inputHandle.IsAllocated)
            {
                inputHandle.Free();
            }

            if (entropyHandle.IsAllocated)
            {
                entropyHandle.Free();
            }

            CryptographicOperations.ZeroMemory(inputCopy);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public uint cbData;
        public nint pbData;
    }

    private static class NativeMethods
    {
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            string? szDataDescr,
            ref DataBlob pOptionalEntropy,
            nint pvReserved,
            nint pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            string? szDataDescr,
            nint pOptionalEntropy,
            nint pvReserved,
            nint pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            nint ppszDataDescr,
            ref DataBlob pOptionalEntropy,
            nint pvReserved,
            nint pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            nint ppszDataDescr,
            nint pOptionalEntropy,
            nint pvReserved,
            nint pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern nint LocalFree(nint hMem);
    }
}
