using System.Text;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Logging;
using TrueTally.Data;
using TrueTally.Importers;

namespace TrueTally.Api.Endpoints;

public sealed record DiagnosticParserDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("version")] string Version);

public sealed record DiagnosticJobDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("errorCode")] string? ErrorCode);

public sealed record DiagnosticBundleDto(
    [property: JsonPropertyName("appVersion")] string AppVersion,
    [property: JsonPropertyName("generatedAt")] DateTimeOffset GeneratedAt,
    [property: JsonPropertyName("parsers")] IReadOnlyList<DiagnosticParserDto> Parsers,
    [property: JsonPropertyName("jobs")] IReadOnlyList<DiagnosticJobDto> Jobs,
    [property: JsonPropertyName("tableCounts")] IReadOnlyDictionary<string, int> TableCounts,
    [property: JsonPropertyName("logLines")] IReadOnlyList<string> LogLines);

public static class DiagnosticsEndpoints
{
    public const int MaxLogLines = 200;

    public static IEndpointRouteBuilder MapDiagnosticsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/diagnostics/bundle", async (
            TrueTallyDbContext db,
            IConfiguration configuration,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var recentJobs = await db.Jobs
                .AsNoTracking()
                .OrderByDescending(static j => j.Id)
                .Take(100)
                .Select(static j => new DiagnosticJobDto(j.Id, j.Kind, j.Status, j.ErrorCode))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var tableCounts = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["accounts"] = await db.Accounts.CountAsync(cancellationToken).ConfigureAwait(false),
                ["categories"] = await db.Categories.CountAsync(cancellationToken).ConfigureAwait(false),
                ["source_documents"] = await db.SourceDocuments.CountAsync(cancellationToken).ConfigureAwait(false),
                ["statement_periods"] = await db.StatementPeriods.CountAsync(cancellationToken).ConfigureAwait(false),
                ["statement_lines"] = await db.StatementLines.CountAsync(cancellationToken).ConfigureAwait(false),
                ["entries"] = await db.Entries.CountAsync(cancellationToken).ConfigureAwait(false),
                ["postings"] = await db.Postings.CountAsync(cancellationToken).ConfigureAwait(false),
                ["counterparties"] = await db.Counterparties.CountAsync(cancellationToken).ConfigureAwait(false),
                ["counterparty_rules"] = await db.CounterpartyRules.CountAsync(cancellationToken).ConfigureAwait(false),
                ["labels"] = await db.Labels.CountAsync(cancellationToken).ConfigureAwait(false),
                ["transfer_links"] = await db.TransferLinks.CountAsync(cancellationToken).ConfigureAwait(false),
                ["jobs"] = await db.Jobs.CountAsync(cancellationToken).ConfigureAwait(false),
                ["backup_runs"] = await db.BackupRuns.CountAsync(cancellationToken).ConfigureAwait(false),
                ["settings"] = await db.Settings.CountAsync(cancellationToken).ConfigureAwait(false),
                ["audit_log"] = await db.AuditLog.CountAsync(cancellationToken).ConfigureAwait(false),
            };

            var logDirectory = TrueTallyLogging.ResolveLogDirectory(configuration);
            var logLines = await ReadTrailingLogLinesAsync(logDirectory, MaxLogLines, cancellationToken)
                .ConfigureAwait(false);

            var appVersion = typeof(DiagnosticsEndpoints).Assembly.GetName().Version?.ToString() ?? "0.1.0";

            return Results.Ok(new DiagnosticBundleDto(
                AppVersion: appVersion,
                GeneratedAt: timeProvider.GetUtcNow(),
                Parsers:
                [
                    new DiagnosticParserDto(SbiStatementParser.ParserName, SbiStatementParser.ParserVersion),
                    new DiagnosticParserDto(AxisStatementParser.ParserName, AxisStatementParser.ParserVersion),
                ],
                Jobs: recentJobs,
                TableCounts: tableCounts,
                LogLines: logLines));
        });

        return endpoints;
    }

    public static async Task<IReadOnlyList<string>> ReadTrailingLogLinesAsync(
        string logDirectory,
        int maxLines,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(logDirectory) || maxLines <= 0)
        {
            return [];
        }

        var files = Directory.EnumerateFiles(logDirectory, "truetally-*.jsonl")
            .OrderByDescending(static path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToList();

        var collectedDescendingChunks = new List<List<string>>();
        var remaining = maxLines;

        foreach (var file in files)
        {
            if (remaining <= 0)
            {
                break;
            }

            var lines = new List<string>();
            await using (var stream = new FileStream(
                file,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        lines.Add(line);
                    }
                }
            }

            if (lines.Count > remaining)
            {
                collectedDescendingChunks.Add(lines.GetRange(lines.Count - remaining, remaining));
                remaining = 0;
            }
            else if (lines.Count > 0)
            {
                collectedDescendingChunks.Add(lines);
                remaining -= lines.Count;
            }
        }

        collectedDescendingChunks.Reverse();
        var result = new List<string>(maxLines);
        foreach (var chunk in collectedDescendingChunks)
        {
            result.AddRange(chunk);
        }

        return result;
    }
}
