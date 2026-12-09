using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using TrueTally.Api.Hosting;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
using TrueTally.Security;

namespace TrueTally.Api.Tests.Security;

public sealed class KeyAndRecoveryTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "truetally_security_tests",
        Guid.NewGuid().ToString("N"));

    private readonly string _keysDir;
    private readonly string _logDir;

    public KeyAndRecoveryTests()
    {
        _keysDir = Path.Combine(_tempRoot, "data", "keys");
        _logDir = Path.Combine(_tempRoot, "logs");
        Directory.CreateDirectory(_logDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Key_protectors_round_trip_and_reject_tampering_or_wrong_purpose()
    {
        List<IKeyProtector> protectors = [new InMemoryTestKeyProtector()];
        if (OperatingSystem.IsWindows())
        {
            protectors.Add(new DpapiKeyProtector());
        }

        foreach (var protector in protectors)
        {
            var raw = RandomNumberGenerator.GetBytes(32);
            var protectedBytes = protector.Protect(raw, "purpose-a");
            protector.Unprotect(protectedBytes, "purpose-a").ShouldBe(raw);

            Should.Throw<CryptographicException>(() => protector.Unprotect(protectedBytes, "purpose-b"));

            var tampered = (byte[])protectedBytes.Clone();
            tampered[^1] ^= 0xFF;
            Should.Throw<CryptographicException>(() => protector.Unprotect(tampered, "purpose-a"));
        }
    }

    [Fact]
    public async Task Host_startup_creates_protected_data_key_and_aes_gcm_cipher_round_trips_and_detects_tampering()
    {
        await using var harness = await ApiTestHostHarness.StartAsync(existingTempRoot: _tempRoot);
        var keyPath = Path.Combine(_keysDir, DataKeyStore.DataKeyFileName);
        File.Exists(keyPath).ShouldBeTrue();

        var dataKeyStore = harness.Services.GetRequiredService<DataKeyStore>();
        dataKeyStore.CanReadDataKey().ShouldBeTrue();

        var key = dataKeyStore.GetOrCreateDataKey();
        try
        {
            var aad = "truetally-cipher-test-v1"u8.ToArray();

            // Test empty, small, and multi-chunk (> 64 KB) payloads.
            byte[][] payloads =
            [
                [],
                Encoding.UTF8.GetBytes("Sample backup payload line 1\nline 2"),
                RandomNumberGenerator.GetBytes(150_000),
            ];

            for (var i = 0; i < payloads.Length; i++)
            {
                var payload = payloads[i];
                var encPath = Path.Combine(_tempRoot, $"cipher-{i}.enc");

                await using (var plainIn = new MemoryStream(payload, writable: false))
                await using (var encOut = new FileStream(encPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await AesGcmFileCipher.EncryptStreamAsync(plainIn, encOut, key, aad);
                }

                await using (var encIn = new FileStream(encPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var plainOut = new MemoryStream())
                {
                    await AesGcmFileCipher.DecryptStreamAsync(encIn, plainOut, key, aad);
                    plainOut.ToArray().ShouldBe(payload);
                }

                // Tamper encrypted file -> authentication MUST throw CryptographicException.
                var diskBytes = await File.ReadAllBytesAsync(encPath);
                if (payload.Length > 0)
                {
                    diskBytes.ShouldNotBe(payload);
                }

                diskBytes[^1] ^= 0x01;
                await File.WriteAllBytesAsync(encPath, diskBytes);

                await using var tamperedIn = new FileStream(encPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var shouldFailOut = new MemoryStream();
                await Should.ThrowAsync<CryptographicException>(() =>
                    AesGcmFileCipher.DecryptStreamAsync(tamperedIn, shouldFailOut, key, aad));
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Recovery_key_tasks_restore_data_key_on_new_machine_and_fail_cleanly_on_wrong_passphrase()
    {
        var originalProtector = new InMemoryTestKeyProtector();
        var newAccountProtector = new InMemoryTestKeyProtector();
        var dataDir1 = Path.Combine(_tempRoot, "machine1");
        var dataDir2 = Path.Combine(_tempRoot, "machine2");
        var recoveryFile = Path.Combine(_tempRoot, "external", "recovery-key.json");
        var encryptedSamplePath = Path.Combine(_tempRoot, "machine1-sample.enc");
        const string recoveryPassphrase = "amber mountain river cedar lamp";

        var sampleBytes = Encoding.UTF8.GetBytes("Confidential historical archive bytes");
        var sampleAad = "truetally-backup-v1"u8.ToArray();
        var sink = new CapturingLogSink();

        // Machine 1 creates data key, encrypts sample into a temp file, and exports recovery key via task.
        var store1 = new DataKeyStore(Path.Combine(dataDir1, "keys"), originalProtector);
        var key1 = store1.GetOrCreateDataKey();
        try
        {
            await using var plainIn = new MemoryStream(sampleBytes, writable: false);
            await using var encOut = new FileStream(encryptedSamplePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await AesGcmFileCipher.EncryptStreamAsync(plainIn, encOut, key1, sampleAad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key1);
        }

        var createCode = await TrueTallyApiHost.RunAsync(
            ["--task", "create-recovery-key", "--out", recoveryFile, $"--TrueTally:DataDirectory={dataDir1}", $"--TrueTally:LogDirectory={_logDir}"],
            new TrueTallyHostOptions
            {
                AdditionalLogSink = sink,
                EnvironmentName = Environments.Development,
                ConsolePrompt = new QueuedPrompt(recoveryPassphrase, recoveryPassphrase),
                KeyProtector = originalProtector,
            });
        createCode.ShouldBe(0);
        File.Exists(recoveryFile).ShouldBeTrue();

        var recoveryJson = await File.ReadAllTextAsync(recoveryFile);
        recoveryJson.ShouldNotContain(recoveryPassphrase);

        // Machine 2 has a different DPAPI account key protector.
        // Wrong recovery passphrase MUST fail cleanly without writing keys/data.key.
        var wrongCode = await TrueTallyApiHost.RunAsync(
            ["--task", "recover", "--recovery-key", recoveryFile, $"--TrueTally:DataDirectory={dataDir2}", $"--TrueTally:LogDirectory={_logDir}"],
            new TrueTallyHostOptions
            {
                AdditionalLogSink = sink,
                EnvironmentName = Environments.Development,
                ConsolePrompt = new QueuedPrompt("totally wrong recovery passphrase"),
                KeyProtector = newAccountProtector,
            });
        wrongCode.ShouldNotBe(0);
        File.Exists(Path.Combine(dataDir2, "keys", DataKeyStore.DataKeyFileName)).ShouldBeFalse();

        // Right passphrase restores the exact data key protected by Machine 2's protector and decrypts Machine 1's file.
        var recoverCode = await TrueTallyApiHost.RunAsync(
            ["--task", "recover", "--recovery-key", recoveryFile, $"--TrueTally:DataDirectory={dataDir2}", $"--TrueTally:LogDirectory={_logDir}"],
            new TrueTallyHostOptions
            {
                AdditionalLogSink = sink,
                EnvironmentName = Environments.Development,
                ConsolePrompt = new QueuedPrompt(recoveryPassphrase),
                KeyProtector = newAccountProtector,
            });
        recoverCode.ShouldBe(0);
        File.Exists(Path.Combine(dataDir2, "keys", DataKeyStore.DataKeyFileName)).ShouldBeTrue();

        var store2 = new DataKeyStore(Path.Combine(dataDir2, "keys"), newAccountProtector);
        store2.CanReadDataKey().ShouldBeTrue();
        var key2 = store2.GetOrCreateDataKey();
        try
        {
            await using var encIn = new FileStream(encryptedSamplePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var plainOut = new MemoryStream();
            await AesGcmFileCipher.DecryptStreamAsync(encIn, plainOut, key2, sampleAad);
            plainOut.ToArray().ShouldBe(sampleBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key2);
        }

        LogScan.AssertClean(sink, [recoveryPassphrase, "Confidential historical archive bytes"]);
    }

    private sealed class QueuedPrompt(params string[] items) : IConsolePrompt
    {
        private readonly Queue<string> _queue = new(items);

        public ValueTask<string> ReadSecretAsync(string prompt, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_queue.Dequeue());
    }
}
