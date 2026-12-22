using System.Diagnostics;
using System.Text;
using System.Text.Json;
using TrueTally.Api.Hosting;
using TrueTally.Core;

namespace TrueTally.Api.Documents;

public interface ICasparserRunner
{
    Task<string> ParseCasPdfAsync(
        byte[] pdfBytes,
        string? configuredPythonPath,
        CancellationToken cancellationToken);
}

public sealed class CasparserException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Runs tools/casparser-bridge/parse_cas.py using the configured Python executable (D-018, D-042, D-043).
/// This is the sole type outside TrueTally.Llm permitted to reference System.Diagnostics.Process.
/// </summary>
public sealed class CasparserRunner(
    IConfiguration configuration,
    Serilog.ILogger logger) : ICasparserRunner
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    private readonly TimeSpan _timeout = DefaultTimeout;

    internal CasparserRunner(
        IConfiguration configuration,
        Serilog.ILogger logger,
        TimeSpan timeout)
        : this(configuration, logger)
    {
        _timeout = timeout;
    }

    public async Task<string> ParseCasPdfAsync(
        byte[] pdfBytes,
        string? configuredPythonPath,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);

        if (string.IsNullOrWhiteSpace(configuredPythonPath) || !File.Exists(configuredPythonPath))
        {
            throw new CasparserException(
                "cas_parse_failed",
                "Python executable for CDSL CAS parsing is not configured or could not be found. Set it in Settings.");
        }

        var scriptPath = ResolveBridgeScriptPath();
        if (scriptPath is null)
        {
            throw new CasparserException(
                "cas_parse_failed",
                "CAS parser bridge script (parse_cas.py) could not be found.");
        }

        var tmpDir = Path.Combine(TrueTallyPaths.ResolveDataDirectory(configuration), "tmp");
        Directory.CreateDirectory(tmpDir);
        var tempPdfPath = Path.Combine(tmpDir, $"cas-{Guid.NewGuid():N}.pdf");

        try
        {
            await File.WriteAllBytesAsync(tempPdfPath, pdfBytes, cancellationToken).ConfigureAwait(false);

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = configuredPythonPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                },
            };
            process.StartInfo.ArgumentList.Add(scriptPath);

            var sw = Stopwatch.StartNew();
            if (!process.Start())
            {
                throw new CasparserException("cas_parse_failed", "Could not start Python for CAS parsing.");
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_timeout);

            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            var requestJson = JsonSerializer.Serialize(new { path = tempPdfPath });
            await process.StandardInput.WriteAsync(requestJson.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
            process.StandardInput.Close();

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                TryKillProcessTree(process);
                logger.Warning(
                    "Event {EventCode} durationMs {DurationMs} timedOut {TimedOut}",
                    LogEvents.DocumentRejected,
                    sw.ElapsedMilliseconds,
                    true);
                throw new CasparserException(
                    "cas_parse_failed",
                    $"CDSL CAS parsing timed out after {(int)Math.Ceiling(_timeout.TotalSeconds)} seconds.");
            }

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            if (process.ExitCode != 0)
            {
                var safeDetail = TryExtractSafeBridgeError(stderr);
                throw new CasparserException("cas_parse_failed", safeDetail);
            }

            if (string.IsNullOrWhiteSpace(stdout))
            {
                throw new CasparserException("cas_parse_failed", "CAS parser returned empty output.");
            }

            return stdout;
        }
        finally
        {
            TryDeleteTempFile(tempPdfPath);
        }
    }

    internal static string? ResolveBridgeScriptPath()
    {
        var baseCandidate = Path.Combine(
            AppContext.BaseDirectory,
            "tools",
            "casparser-bridge",
            "parse_cas.py");
        if (File.Exists(baseCandidate))
        {
            return baseCandidate;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "casparser-bridge", "parse_cas.py");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string TryExtractSafeBridgeError(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr))
        {
            return "CDSL CAS parsing failed.";
        }

        try
        {
            using var errDoc = JsonDocument.Parse(stderr);
            if (errDoc.RootElement.ValueKind == JsonValueKind.Object
                && errDoc.RootElement.TryGetProperty("detail", out var detailEl)
                && detailEl.ValueKind == JsonValueKind.String)
            {
                var detail = detailEl.GetString()?.Trim();
                if (!string.IsNullOrEmpty(detail) && detail.Length <= 200)
                {
                    return detail;
                }
            }
        }
        catch (JsonException)
        {
            // Never echo raw stderr back to API/logs.
        }

        return "CDSL CAS parsing failed.";
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Best effort cleanup; never throw over original result.
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort cleanup.
        }
    }
}
