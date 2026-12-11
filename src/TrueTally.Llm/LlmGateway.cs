using System.ClientModel;
using System.ClientModel.Primitives;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OpenAI;
using OpenAI.Chat;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Entities;
using TrueTally.Security;

namespace TrueTally.Llm;

/// <summary>
/// Single gateway allowed to call OpenAI (D-019, D-038, D-039, D-043, D-073, D-084, D-085).
/// </summary>
public sealed class LlmGateway : ILlmGateway
{
    public const string DefaultModel = "gpt-6-luna";
    public const int DefaultMaxInputTokensPerDoc = 40_000;
    public const string ModelSettingKey = "llm.model";
    public const string SoftWarningUsdSettingKey = "llm.soft_warning_usd";
    public const string MaxInputTokensSettingKey = "llm.max_input_tokens_per_doc";
    public const string LegacyMonthlyCapUsdSettingKey = "llm.monthly_cap_usd";
    public const string LegacyWarnRatioSettingKey = "llm.warn_ratio";

    private readonly IDbContextFactory<TrueTallyDbContext> _dbFactory;
    private readonly OpenAiKeyStore _keyStore;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<LlmGateway> _logger;
    private readonly Func<HttpClient>? _httpClientFactory;

    public LlmGateway(
        IDbContextFactory<TrueTallyDbContext> dbFactory,
        OpenAiKeyStore keyStore,
        TimeProvider timeProvider,
        ILogger<LlmGateway> logger)
        : this(dbFactory, keyStore, timeProvider, logger, httpClientFactory: null)
    {
    }

    internal LlmGateway(
        IDbContextFactory<TrueTallyDbContext> dbFactory,
        OpenAiKeyStore keyStore,
        TimeProvider timeProvider,
        ILogger<LlmGateway> logger,
        Func<HttpClient>? httpClientFactory)
    {
        _dbFactory = dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
        _keyStore = keyStore ?? throw new ArgumentNullException(nameof(keyStore));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpClientFactory = httpClientFactory;
    }

    public Task<LlmStructuredResult> ExtractCardStatementAsync(
        LlmStructuredRequest request,
        CancellationToken cancellationToken) =>
        ExecuteStructuredAsync(request, expectedPurpose: LlmCallPurposes.ExtractCard, cancellationToken);

    public Task<LlmStructuredResult> ExtractPayslipAsync(
        LlmStructuredRequest request,
        CancellationToken cancellationToken) =>
        ExecuteStructuredAsync(request, expectedPurpose: LlmCallPurposes.ExtractPayslip, cancellationToken);

    public Task<LlmStructuredResult> ExtractForm16Async(
        LlmStructuredRequest request,
        CancellationToken cancellationToken) =>
        ExecuteStructuredAsync(request, expectedPurpose: LlmCallPurposes.ExtractForm16, cancellationToken);

    public Task<LlmStructuredResult> ExtractEpfPassbookAsync(
        LlmStructuredRequest request,
        CancellationToken cancellationToken) =>
        ExecuteStructuredAsync(request, expectedPurpose: LlmCallPurposes.ExtractEpf, cancellationToken);

    public Task<LlmStructuredResult> ExtractPpfStatementAsync(
        LlmStructuredRequest request,
        CancellationToken cancellationToken) =>
        ExecuteStructuredAsync(request, expectedPurpose: LlmCallPurposes.ExtractPpf, cancellationToken);

    internal async Task<LlmStructuredResult> ExecuteStructuredAsync(
        LlmStructuredRequest request,
        string? expectedPurpose,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (expectedPurpose is not null && !string.Equals(request.Purpose, expectedPurpose, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Expected LLM purpose '{expectedPurpose}', received '{request.Purpose}'.", nameof(request));
        }

        if (!LlmCallPurposes.All.Contains(request.Purpose))
        {
            throw new ArgumentException($"Unknown LLM purpose '{request.Purpose}'.", nameof(request));
        }

        var (modelRequested, maxTokens) = await ReadGatewaySettingsAsync(cancellationToken).ConfigureAwait(false);
        var estimatedTokens = PdfVisualTextExtractor.EstimateTokens(request.DocumentText);
        if (estimatedTokens > maxTokens)
        {
            var refusedCall = await RecordCallAsync(
                purpose: request.Purpose,
                documentId: request.DocumentId,
                modelRequested: modelRequested,
                modelReturned: null,
                promptVersion: request.PromptVersion,
                schemaVersion: request.SchemaVersion,
                inputTokens: estimatedTokens,
                outputTokens: 0,
                costUsd: 0m,
                latencyMs: 0,
                outcome: LlmCallOutcomes.RefusedSize,
                attempt: 1,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            _logger.LogWarning(
                "Event {EventCode} call {LlmCallId} document {DocumentId} purpose {Purpose} estimatedTokens {EstimatedTokens} limit {TokenLimit}",
                LogEvents.LlmCallRefusedSize,
                refusedCall.Id,
                request.DocumentId,
                request.Purpose,
                estimatedTokens,
                maxTokens);

            throw new LlmGatewayException(
                "refused_size",
                $"This document is too large to process in a single AI request ({estimatedTokens:N0} estimated tokens exceeds the {maxTokens:N0} limit).",
                refusedCall.Id);
        }

        var apiKey = _keyStore.TryReadApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new LlmGatewayException(
                "openai_key_missing",
                "OpenAI API key is not configured. Add it with `--task set-openai-key` under the service account first.");
        }

        using var chatClient = BuildChatClient(apiKey, modelRequested);

        for (byte attempt = 1; attempt <= 2; attempt++)
        {
            var stopwatch = Stopwatch.StartNew();
            ChatResponse response;
            try
            {
                var messages = new List<Microsoft.Extensions.AI.ChatMessage>
                {
                    new(ChatRole.System, request.SystemPrompt),
                    new(ChatRole.User, request.DocumentText),
                };

                var options = new ChatOptions
                {
                    ModelId = modelRequested,
                    ResponseFormat = Microsoft.Extensions.AI.ChatResponseFormat.ForJsonSchema(
                        request.JsonSchema,
                        schemaName: request.SchemaName,
                        schemaDescription: request.SchemaDescription),
                    RawRepresentationFactory = static _ => new ChatCompletionOptions
                    {
                        StoredOutputEnabled = false,
                    },
                };

                response = await chatClient.GetResponseAsync(messages, options, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ClientResultException ex)
            {
                stopwatch.Stop();
                var isQuota = ex.Status == 429 && ContainsQuotaError(ex);
                var call = await RecordCallAsync(
                    purpose: request.Purpose,
                    documentId: request.DocumentId,
                    modelRequested: modelRequested,
                    modelReturned: null,
                    promptVersion: request.PromptVersion,
                    schemaVersion: request.SchemaVersion,
                    inputTokens: estimatedTokens,
                    outputTokens: 0,
                    costUsd: 0m,
                    latencyMs: (int)Math.Min(int.MaxValue, stopwatch.ElapsedMilliseconds),
                    outcome: LlmCallOutcomes.HttpError,
                    attempt: attempt,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                _logger.LogWarning(
                    "Event {EventCode} call {LlmCallId} document {DocumentId} purpose {Purpose} status {HttpStatus} attempt {Attempt}",
                    LogEvents.LlmCallFailed,
                    call.Id,
                    request.DocumentId,
                    request.Purpose,
                    ex.Status,
                    attempt);

                // D-073 / architecture §4.6: HTTP 429 insufficient_quota and HTTP errors are never retried automatically.
                throw new LlmGatewayException(
                    isQuota ? "llm_quota_exceeded" : "llm_http_error",
                    isQuota
                        ? "OpenAI rejected the request because your API quota has been reached. Check your OpenAI billing balance and retry manually."
                        : $"The AI extraction service returned HTTP {ex.Status}. Try again later.",
                    call.Id,
                    ex);
            }

            stopwatch.Stop();
            var latencyMs = (int)Math.Min(int.MaxValue, stopwatch.ElapsedMilliseconds);
            var modelReturned = Truncate(response.ModelId ?? modelRequested, 40);
            var inTokens = checked((int)(response.Usage?.InputTokenCount ?? estimatedTokens));
            var outTokens = checked((int)(response.Usage?.OutputTokenCount ?? 0));
            var costUsd = LlmPricing.ComputeCostUsd(modelReturned, inTokens, outTokens);
            var rawText = response.Text ?? string.Empty;

            if (TryParseValidJson(rawText, out var normalizedJson))
            {
                var okCall = await RecordCallAsync(
                    purpose: request.Purpose,
                    documentId: request.DocumentId,
                    modelRequested: modelRequested,
                    modelReturned: modelReturned,
                    promptVersion: request.PromptVersion,
                    schemaVersion: request.SchemaVersion,
                    inputTokens: inTokens,
                    outputTokens: outTokens,
                    costUsd: costUsd,
                    latencyMs: latencyMs,
                    outcome: LlmCallOutcomes.Ok,
                    attempt: attempt,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                _logger.LogInformation(
                    "Event {EventCode} call {LlmCallId} document {DocumentId} purpose {Purpose} attempt {Attempt} inTokens {InputTokens} outTokens {OutputTokens} latencyMs {LatencyMs}",
                    LogEvents.LlmCallCompleted,
                    okCall.Id,
                    request.DocumentId,
                    request.Purpose,
                    attempt,
                    inTokens,
                    outTokens,
                    latencyMs);

                return new LlmStructuredResult(
                    LlmCallId: okCall.Id,
                    JsonPayload: normalizedJson,
                    ModelReturned: modelReturned,
                    InputTokens: inTokens,
                    OutputTokens: outTokens,
                    CostUsd: costUsd,
                    LatencyMs: latencyMs,
                    Attempts: attempt);
            }

            var invalidCall = await RecordCallAsync(
                purpose: request.Purpose,
                documentId: request.DocumentId,
                modelRequested: modelRequested,
                modelReturned: modelReturned,
                promptVersion: request.PromptVersion,
                schemaVersion: request.SchemaVersion,
                inputTokens: inTokens,
                outputTokens: outTokens,
                costUsd: costUsd,
                latencyMs: latencyMs,
                outcome: LlmCallOutcomes.InvalidJson,
                attempt: attempt,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            _logger.LogWarning(
                "Event {EventCode} call {LlmCallId} document {DocumentId} purpose {Purpose} attempt {Attempt} outcome {Outcome}",
                LogEvents.LlmCallFailed,
                invalidCall.Id,
                request.DocumentId,
                request.Purpose,
                attempt,
                LlmCallOutcomes.InvalidJson);

            if (attempt == 2)
            {
                throw new LlmGatewayException(
                    "llm_invalid_json",
                    "The AI extraction returned invalid structured JSON twice on the same model.",
                    invalidCall.Id);
            }
        }

        throw new InvalidOperationException("Unreachable LLM retry termination.");
    }

    private IChatClient BuildChatClient(string apiKey, string model)
    {
        var clientOptions = new OpenAIClientOptions
        {
            // D-073 / D-084: never allow hidden SDK retries on HTTP 429 or network errors.
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
        };
        if (_httpClientFactory is not null)
        {
            clientOptions.Transport = new HttpClientPipelineTransport(_httpClientFactory());
        }

        var openAiClient = new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions);

        var inner = openAiClient.GetChatClient(model).AsIChatClient();
        return new OpenTelemetryChatClient(inner)
        {
            EnableSensitiveData = false,
        };
    }

    private async Task<(string Model, int MaxInputTokens)> ReadGatewaySettingsAsync(CancellationToken cancellationToken)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.Settings
            .AsNoTracking()
            .Where(static s => s.Key == ModelSettingKey || s.Key == MaxInputTokensSettingKey)
            .ToDictionaryAsync(static s => s.Key, static s => s.ValueJson, cancellationToken)
            .ConfigureAwait(false);

        var model = DefaultModel;
        if (rows.TryGetValue(ModelSettingKey, out var modelJson))
        {
            try
            {
                var parsedModel = JsonSerializer.Deserialize<string>(modelJson)?.Trim();
                if (!string.IsNullOrWhiteSpace(parsedModel))
                {
                    model = Truncate(parsedModel, 40);
                }
            }
            catch (JsonException)
            {
            }
        }

        var maxTokens = DefaultMaxInputTokensPerDoc;
        if (rows.TryGetValue(MaxInputTokensSettingKey, out var tokensJson))
        {
            try
            {
                var parsedTokens = JsonSerializer.Deserialize<int>(tokensJson);
                if (parsedTokens >= 1)
                {
                    maxTokens = parsedTokens;
                }
            }
            catch (JsonException)
            {
            }
        }

        return (model, maxTokens);
    }

    private async Task<LlmCallEntity> RecordCallAsync(
        string purpose,
        int? documentId,
        string? modelRequested,
        string? modelReturned,
        string? promptVersion,
        string? schemaVersion,
        int? inputTokens,
        int? outputTokens,
        decimal costUsd,
        int? latencyMs,
        string outcome,
        byte attempt,
        CancellationToken cancellationToken)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var entity = new LlmCallEntity
        {
            Purpose = Truncate(purpose, 30),
            DocumentId = documentId,
            ModelRequested = modelRequested is null ? null : Truncate(modelRequested, 40),
            ModelReturned = modelReturned is null ? null : Truncate(modelReturned, 40),
            PromptVersion = promptVersion is null ? null : Truncate(promptVersion, 20),
            SchemaVersion = schemaVersion is null ? null : Truncate(schemaVersion, 20),
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            CostUsd = costUsd,
            LatencyMs = latencyMs,
            Outcome = outcome,
            Attempt = attempt,
            At = _timeProvider.GetUtcNow(),
        };

        db.LlmCalls.Add(entity);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return entity;
    }

    private static bool TryParseValidJson(string rawText, out string normalizedJson)
    {
        normalizedJson = string.Empty;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawText);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            normalizedJson = doc.RootElement.GetRawText();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ContainsQuotaError(ClientResultException ex)
    {
        var rawBody = ex.GetRawResponse()?.Content?.ToString();
        if (!string.IsNullOrWhiteSpace(rawBody)
            && rawBody.Contains("insufficient_quota", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ex.Message.Contains("insufficient_quota", StringComparison.OrdinalIgnoreCase);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
