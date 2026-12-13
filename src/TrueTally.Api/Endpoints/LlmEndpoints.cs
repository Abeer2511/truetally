using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TrueTally.Api.Http;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Llm;
using TrueTally.Security;

namespace TrueTally.Api.Endpoints;

public sealed record LlmCallSummaryDto(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("purpose")] string Purpose,
    [property: JsonPropertyName("documentId")] int? DocumentId,
    [property: JsonPropertyName("modelRequested")] string? ModelRequested,
    [property: JsonPropertyName("modelReturned")] string? ModelReturned,
    [property: JsonPropertyName("promptVersion")] string? PromptVersion,
    [property: JsonPropertyName("schemaVersion")] string? SchemaVersion,
    [property: JsonPropertyName("inputTokens")] int? InputTokens,
    [property: JsonPropertyName("outputTokens")] int? OutputTokens,
    [property: JsonPropertyName("costUsd")] string CostUsd,
    [property: JsonPropertyName("latencyMs")] int? LatencyMs,
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("attempt")] byte Attempt,
    [property: JsonPropertyName("at")] string At);

public sealed record LlmUsageDto(
    [property: JsonPropertyName("month")] string Month,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("openAiKeyConfigured")] bool OpenAiKeyConfigured,
    [property: JsonPropertyName("callCount")] int CallCount,
    [property: JsonPropertyName("inputTokens")] int InputTokens,
    [property: JsonPropertyName("outputTokens")] int OutputTokens,
    [property: JsonPropertyName("totalCostUsd")] string TotalCostUsd,
    [property: JsonPropertyName("softWarningUsd")] string? SoftWarningUsd,
    [property: JsonPropertyName("softWarningTriggered")] bool SoftWarningTriggered,
    [property: JsonPropertyName("lastCallOutcome")] string? LastCallOutcome,
    [property: JsonPropertyName("lastCallAt")] string? LastCallAt,
    [property: JsonPropertyName("recentCalls")] IReadOnlyList<LlmCallSummaryDto> RecentCalls);

public static partial class LlmEndpoints
{
    private static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);

    public static IEndpointRouteBuilder MapLlmEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/llm/usage", async (
            string? month,
            TrueTallyDbContext db,
            OpenAiKeyStore keyStore,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            string targetMonth;
            if (!string.IsNullOrWhiteSpace(month))
            {
                if (!YearMonthRegex().IsMatch(month))
                {
                    return ApiMessages.ValidationProblem("Month must be in YYYY-MM format (for example 2026-11).");
                }

                targetMonth = month;
            }
            else
            {
                var istNow = timeProvider.GetUtcNow().ToOffset(IndiaOffset);
                targetMonth = $"{istNow.Year:D4}-{istNow.Month:D2}";
            }

            var year = int.Parse(targetMonth[..4], CultureInfo.InvariantCulture);
            var monthNum = int.Parse(targetMonth[5..7], CultureInfo.InvariantCulture);
            var startUtc = new DateTimeOffset(year, monthNum, 1, 0, 0, 0, IndiaOffset).ToUniversalTime();
            var endUtc = startUtc.AddMonths(1);

            var settings = await SettingsEndpoints.ReadSettingsAsync(db, cancellationToken).ConfigureAwait(false);
            var calls = await db.LlmCalls
                .AsNoTracking()
                .Where(c => c.At >= startUtc && c.At < endUtc)
                .OrderByDescending(static c => c.At)
                .ThenByDescending(static c => c.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var inputTokens = calls.Sum(static c => c.InputTokens ?? 0);
            var outputTokens = calls.Sum(static c => c.OutputTokens ?? 0);
            var totalCost = calls.Sum(static c => c.CostUsd);

            decimal? softWarningAmount = settings.LlmSoftWarningUsd is not null
                && Money.TryParse(settings.LlmSoftWarningUsd, out var parsedWarn)
                    ? parsedWarn.Amount
                    : null;

            var warningTriggered = softWarningAmount is decimal w && totalCost >= w;

            var recent = calls
                .Take(50)
                .Select(static c => new LlmCallSummaryDto(
                    Id: c.Id,
                    Purpose: c.Purpose,
                    DocumentId: c.DocumentId,
                    ModelRequested: c.ModelRequested,
                    ModelReturned: c.ModelReturned,
                    PromptVersion: c.PromptVersion,
                    SchemaVersion: c.SchemaVersion,
                    InputTokens: c.InputTokens,
                    OutputTokens: c.OutputTokens,
                    CostUsd: c.CostUsd.ToString("0.000000", CultureInfo.InvariantCulture),
                    LatencyMs: c.LatencyMs,
                    Outcome: c.Outcome,
                    Attempt: c.Attempt,
                    At: c.At.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)))
                .ToList();

            var latestCallOverall = await db.LlmCalls
                .AsNoTracking()
                .OrderByDescending(static c => c.At)
                .ThenByDescending(static c => c.Id)
                .Select(static c => new { c.Outcome, c.At })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return Results.Ok(new LlmUsageDto(
                Month: targetMonth,
                Model: settings.LlmModel,
                OpenAiKeyConfigured: keyStore.CanReadKey(),
                CallCount: calls.Count,
                InputTokens: inputTokens,
                OutputTokens: outputTokens,
                TotalCostUsd: totalCost.ToString("0.000000", CultureInfo.InvariantCulture),
                SoftWarningUsd: settings.LlmSoftWarningUsd,
                SoftWarningTriggered: warningTriggered,
                LastCallOutcome: latestCallOverall?.Outcome,
                LastCallAt: latestCallOverall?.At.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                RecentCalls: recent));
        });

        return endpoints;
    }

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$", RegexOptions.CultureInvariant)]
    private static partial Regex YearMonthRegex();
}
