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

public sealed class KeyAndDocumentStoreTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "truetally_security_tests",
        Guid.NewGuid().ToString("N"));

    private readonly string _keysDir;
    private readonly string _docsDir;
    private readonly string _logDir;

    public KeyAndDocumentStoreTests()
    {
        _keysDir = Path.Combine(_tempRoot, "data", "keys");
        _docsDir = Path.Combine(_tempRoot, "data", "documents");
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
    public async Task Host_startup_creates_protected_data_key_and_document_store_round_trips_and_detects_tampering()
    {
        await using var harness = await ApiTestHostHarness.StartAsync(existingTempRoot: _tempRoot);
        var keyPath = Path.Combine(_keysDir, DataKeyStore.DataKeyFileName);
        File.Exists(keyPath).ShouldBeTrue();

        var docStore = harness.Services.GetRequiredService<EncryptedDocumentStore>();

        // Test empty, small, and multi-chunk (> 64KB) payloads.
        byte[][] payloads =
        [
            [],
            Encoding.UTF8.GetBytes("Sample statement content line 1\nline 2"),
            RandomNumberGenerator.GetBytes(150_000),
        ];

        foreach (var payload in payloads)
        {
            var expectedHash = Convert.ToHexStringLower(SHA256.HashData(payload));
            var stored = await docStore.StoreAsync(payload);

            stored.Sha256Hex.ShouldBe(expectedHash);
            stored.AlreadyExists.ShouldBeFalse();
            Path.GetFileName(stored.StoredPath).ShouldBe(expectedHash);
            File.Exists(stored.StoredPath).ShouldBeTrue();

            var duplicate = await docStore.StoreAsync(payload);
            duplicate.AlreadyExists.ShouldBeTrue();

            var decrypted = await docStore.ReadDecryptedAsync(expectedHash);
            decrypted.ShouldBe(payload);
        }

        // Tamper stored encrypted file -> authentication MUST fail cleanly
        var smallHash = Convert.ToHexStringLower(SHA256.HashData(payloads[1]));
        var smallPath = docStore.ResolvePath(smallHash);
        var diskBytes = await File.ReadAllBytesAsync(smallPath);
        diskBytes.ShouldNotBe(payloads[1]);
        diskBytes[^1] ^= 0x01;
        await File.WriteAllBytesAsync(smallPath, diskBytes);

        await Should.ThrowAsync<CryptographicException>(() => docStore.ReadDecryptedAsync(smallHash));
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
        const string recoveryPassphrase = "amber mountain river cedar lamp";

        var sampleBytes = Encoding.UTF8.GetBytes("Confidential historical archive bytes");
        var sink = new CapturingLogSink();

        // Machine 1 creates data key, encrypts document, and exports recovery key via task.
        var store1 = new DataKeyStore(Path.Combine(dataDir1, "keys"), originalProtector);
        var docs1 = new EncryptedDocumentStore(Path.Combine(dataDir1, "documents"), store1);
        var stored = await docs1.StoreAsync(sampleBytes);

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

        // Machine 2 has a different DPAPI account key protector and copies encrypted documents over.
        Directory.CreateDirectory(Path.Combine(dataDir2, "documents"));
        File.Copy(stored.StoredPath, Path.Combine(dataDir2, "documents", stored.Sha256Hex));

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

        // Right passphrase restores the exact data key protected by Machine 2's protector and decrypts Machine 1's document.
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
        var docs2 = new EncryptedDocumentStore(Path.Combine(dataDir2, "documents"), store2);
        var restoredBytes = await docs2.ReadDecryptedAsync(stored.Sha256Hex);
        restoredBytes.ShouldBe(sampleBytes);

        LogScan.AssertClean(sink, [recoveryPassphrase, "Confidential historical archive bytes"]);
    }

    private sealed class QueuedPrompt(params string[] items) : IConsolePrompt
    {
        private readonly Queue<string> _queue = new(items);

        public ValueTask<string> ReadSecretAsync(string prompt, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_queue.Dequeue());
    }
}
