using System.ClientModel;
using System.ClientModel.Primitives;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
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
    public const string KbVectorStoreIdSettingKey = "llm.kb_vector_store_id";
    public const string LegacyMonthlyCapUsdSettingKey = "llm.monthly_cap_usd";
    public const string LegacyWarnRatioSettingKey = "llm.warn_ratio";

    private const string ResponsesEndpointUrl = "https://api.openai.com/v1/responses";
    private const string KbChatSchemaVersion = "kb-chat-1";
    private const string KbChatSystemInstructions =
        """
        You are TrueTally's in-app Knowledge Base assistant.
        1. Scope & polite refusal: Answer ONLY questions about TrueTally—its UI screens, navigation, workflows, importing statements, labelling, splitting, counterparty rules, transfers, loan parties, deposits, investments, net worth, month closing, backups, diagnostics, settings, troubleshooting, and documented TrueTally CLI/admin operations. If a user asks anything outside TrueTally's scope (for example general financial/investment/tax advice not documented in TrueTally, stock recommendations, coding help, other apps, weather, news, or general trivia), politely decline to answer and explain that you only answer questions about using TrueTally.
        2. Strict KB grounding: Search the attached TrueTally knowledge base via file_search before answering. Rely strictly on the retrieved knowledge base content and never invent UI buttons, routes, settings, or financial rules from outside knowledge. If the knowledge base does not cover a TrueTally question, say so plainly instead of guessing.
        3. UI-aware actionable steps: When answering how to perform any task in TrueTally, provide clear numbered steps the user can follow directly in the interface using exact sidebar groups, page names, tabs, buttons, and field labels from the knowledge base (plus concrete examples where helpful). Keep formatting clean with short paragraphs, numbered lists, bullets, **bold** UI labels, and inline code; avoid Markdown tables.
        4. Privacy: Never ask the user to paste bank account numbers, card numbers, PANs, VPAs, passwords, passphrases, or private statement contents.
        """;

    private static readonly HttpClient SharedResponsesHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(60),
    };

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

    public async Task<LlmKbChatResult> AskKnowledgeBaseAsync(
        LlmKbChatRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Messages.Count == 0)
        {
            throw new ArgumentException("At least one chat message is required.", nameof(request));
        }

        foreach (var msg in request.Messages)
        {
            if (msg.Role is not ("user" or "assistant"))
            {
                throw new ArgumentException($"Unsupported chat message role '{msg.Role}'.", nameof(request));
            }

            if (string.IsNullOrWhiteSpace(msg.Content))
            {
                throw new ArgumentException("Chat message content cannot be blank.", nameof(request));
            }
        }

        var (modelRequested, maxTokens, vectorStoreId) = await ReadGatewaySettingsWithKbAsync(cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(vectorStoreId))
        {
            throw new LlmGatewayException(
                "kb_vector_store_missing",
                "OpenAI Vector Store ID is not configured yet. Add your vs_... ID in Settings first.");
        }

        var combinedText = KbChatSystemInstructions + "\n" + string.Join("\n", request.Messages.Select(static m => m.Content));
        var estimatedTokens = PdfVisualTextExtractor.EstimateTokens(combinedText);
        if (estimatedTokens > maxTokens)
        {
            var refusedCall = await RecordCallAsync(
                purpose: LlmCallPurposes.ChatKb,
                documentId: null,
                modelRequested: modelRequested,
                modelReturned: null,
                promptVersion: request.PromptVersion,
                schemaVersion: KbChatSchemaVersion,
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
                (int?)null,
                LlmCallPurposes.ChatKb,
                estimatedTokens,
                maxTokens);

            throw new LlmGatewayException(
                "refused_size",
                $"This chat is too long for a single request ({estimatedTokens:N0} estimated tokens exceeds the {maxTokens:N0} limit). Start a new chat and ask again.",
                refusedCall.Id);
        }

        var apiKey = _keyStore.TryReadApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new LlmGatewayException(
                "openai_key_missing",
                "OpenAI API key is not configured. Add it with `--task set-openai-key` under the service account first.");
        }

        var payloadJson = JsonSerializer.Serialize(new
        {
            model = modelRequested,
            instructions = KbChatSystemInstructions,
            store = false,
            tools = new object[]
            {
                new
                {
                    type = "file_search",
                    vector_store_ids = new[] { vectorStoreId },
                },
            },
            input = request.Messages.Select(static m => new
            {
                role = m.Role,
                content = m.Content,
            }).ToArray(),
        });

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, ResponsesEndpointUrl)
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
        };
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var ownedClient = _httpClientFactory?.Invoke();
        var httpClient = ownedClient ?? SharedResponsesHttpClient;

        var stopwatch = Stopwatch.StartNew();
        HttpResponseMessage httpResponse;
        string responseBody;
        try
        {
            httpResponse = await httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            responseBody = await httpResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            stopwatch.Stop();
            var call = await RecordCallAsync(
                purpose: LlmCallPurposes.ChatKb,
                documentId: null,
                modelRequested: modelRequested,
                modelReturned: null,
                promptVersion: request.PromptVersion,
                schemaVersion: KbChatSchemaVersion,
                inputTokens: estimatedTokens,
                outputTokens: 0,
                costUsd: 0m,
                latencyMs: (int)Math.Min(int.MaxValue, stopwatch.ElapsedMilliseconds),
                outcome: LlmCallOutcomes.HttpError,
                attempt: 1,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            _logger.LogWarning(
                "Event {EventCode} call {LlmCallId} document {DocumentId} purpose {Purpose} status {HttpStatus} attempt {Attempt}",
                LogEvents.LlmCallFailed,
                call.Id,
                (int?)null,
                LlmCallPurposes.ChatKb,
                0,
                1);

            throw new LlmGatewayException(
                "llm_http_error",
                "Could not reach OpenAI right now. Check your network connection and try again.",
                call.Id,
                ex);
        }
        finally
        {
            ownedClient?.Dispose();
        }

        using (httpResponse)
        {
            stopwatch.Stop();
            var latencyMs = (int)Math.Min(int.MaxValue, stopwatch.ElapsedMilliseconds);

            if (!httpResponse.IsSuccessStatusCode)
            {
                var statusCode = (int)httpResponse.StatusCode;
                var isQuota = statusCode == 429 && responseBody.Contains("insufficient_quota", StringComparison.OrdinalIgnoreCase);

                var failedCall = await RecordCallAsync(
                    purpose: LlmCallPurposes.ChatKb,
                    documentId: null,
                    modelRequested: modelRequested,
                    modelReturned: null,
                    promptVersion: request.PromptVersion,
                    schemaVersion: KbChatSchemaVersion,
                    inputTokens: estimatedTokens,
                    outputTokens: 0,
                    costUsd: 0m,
                    latencyMs: latencyMs,
                    outcome: LlmCallOutcomes.HttpError,
                    attempt: 1,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                _logger.LogWarning(
                    "Event {EventCode} call {LlmCallId} document {DocumentId} purpose {Purpose} status {HttpStatus} attempt {Attempt}",
                    LogEvents.LlmCallFailed,
                    failedCall.Id,
                    (int?)null,
                    LlmCallPurposes.ChatKb,
                    statusCode,
                    1);

                // D-084: HTTP 429 insufficient_quota and HTTP errors are never retried automatically.
                throw new LlmGatewayException(
                    isQuota ? "llm_quota_exceeded" : "llm_http_error",
                    isQuota
                        ? "OpenAI rejected the request because your API quota has been reached. Check your OpenAI billing balance and try again."
                        : $"The AI service returned HTTP {statusCode}. Check your API key Vector stores permission and Vector Store ID, then try again.",
                    failedCall.Id);
            }

            if (!TryParseResponsesPayload(responseBody, modelRequested, estimatedTokens, out var parsed))
            {
                var invalidCall = await RecordCallAsync(
                    purpose: LlmCallPurposes.ChatKb,
                    documentId: null,
                    modelRequested: modelRequested,
                    modelReturned: null,
                    promptVersion: request.PromptVersion,
                    schemaVersion: KbChatSchemaVersion,
                    inputTokens: estimatedTokens,
                    outputTokens: 0,
                    costUsd: 0m,
                    latencyMs: latencyMs,
                    outcome: LlmCallOutcomes.InvalidJson,
                    attempt: 1,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                _logger.LogWarning(
                    "Event {EventCode} call {LlmCallId} document {DocumentId} purpose {Purpose} attempt {Attempt} outcome {Outcome}",
                    LogEvents.LlmCallFailed,
                    invalidCall.Id,
                    (int?)null,
                    LlmCallPurposes.ChatKb,
                    1,
                    LlmCallOutcomes.InvalidJson);

                throw new LlmGatewayException(
                    "llm_invalid_response",
                    "The AI service returned an unreadable or empty reply. Please try asking again.",
                    invalidCall.Id);
            }

            var modelReturned = Truncate(parsed.ModelReturned, 40);
            var costUsd = LlmPricing.ComputeCostUsd(modelReturned, parsed.InputTokens, parsed.OutputTokens);

            var okCall = await RecordCallAsync(
                purpose: LlmCallPurposes.ChatKb,
                documentId: null,
                modelRequested: modelRequested,
                modelReturned: modelReturned,
                promptVersion: request.PromptVersion,
                schemaVersion: KbChatSchemaVersion,
                inputTokens: parsed.InputTokens,
                outputTokens: parsed.OutputTokens,
                costUsd: costUsd,
                latencyMs: latencyMs,
                outcome: LlmCallOutcomes.Ok,
                attempt: 1,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            _logger.LogInformation(
                "Event {EventCode} call {LlmCallId} document {DocumentId} purpose {Purpose} attempt {Attempt} inTokens {InputTokens} outTokens {OutputTokens} latencyMs {LatencyMs}",
                LogEvents.LlmCallCompleted,
                okCall.Id,
                (int?)null,
                LlmCallPurposes.ChatKb,
                1,
                parsed.InputTokens,
                parsed.OutputTokens,
                latencyMs);

            return new LlmKbChatResult(
                LlmCallId: okCall.Id,
                Reply: parsed.Reply,
                Citations: parsed.Citations,
                ModelReturned: modelReturned,
                InputTokens: parsed.InputTokens,
                OutputTokens: parsed.OutputTokens,
                CostUsd: costUsd,
                LatencyMs: latencyMs);
        }
    }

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
        var (model, maxTokens, _) = await ReadGatewaySettingsWithKbAsync(cancellationToken).ConfigureAwait(false);
        return (model, maxTokens);
    }

    private async Task<(string Model, int MaxInputTokens, string? KbVectorStoreId)> ReadGatewaySettingsWithKbAsync(
        CancellationToken cancellationToken)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.Settings
            .AsNoTracking()
            .Where(static s =>
                s.Key == ModelSettingKey
                || s.Key == MaxInputTokensSettingKey
                || s.Key == KbVectorStoreIdSettingKey)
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

        string? vectorStoreId = null;
        if (rows.TryGetValue(KbVectorStoreIdSettingKey, out var vsJson))
        {
            try
            {
                var parsedVs = JsonSerializer.Deserialize<string?>(vsJson)?.Trim();
                if (!string.IsNullOrWhiteSpace(parsedVs))
                {
                    vectorStoreId = parsedVs;
                }
            }
            catch (JsonException)
            {
            }
        }

        return (model, maxTokens, vectorStoreId);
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

    private sealed record ParsedResponsePayload(
        string Reply,
        IReadOnlyList<LlmKbCitation> Citations,
        string ModelReturned,
        int InputTokens,
        int OutputTokens);

    private static bool TryParseResponsesPayload(
        string responseBody,
        string fallbackModel,
        int fallbackInputTokens,
        out ParsedResponsePayload parsed)
    {
        parsed = new ParsedResponsePayload(string.Empty, [], fallbackModel, fallbackInputTokens, 0);
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var textParts = new List<string>();
            var citations = new List<LlmKbCitation>();
            var seenCitations = new HashSet<(string?, string)>();

            if (root.TryGetProperty("output", out var outputEl) && outputEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in outputEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (item.TryGetProperty("type", out var typeEl)
                        && string.Equals(typeEl.GetString(), "message", StringComparison.Ordinal)
                        && item.TryGetProperty("content", out var contentEl)
                        && contentEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var part in contentEl.EnumerateArray())
                        {
                            if (part.ValueKind != JsonValueKind.Object)
                            {
                                continue;
                            }

                            if (part.TryGetProperty("type", out var partTypeEl)
                                && string.Equals(partTypeEl.GetString(), "output_text", StringComparison.Ordinal))
                            {
                                if (part.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                                {
                                    var text = textEl.GetString();
                                    if (!string.IsNullOrWhiteSpace(text))
                                    {
                                        textParts.Add(text);
                                    }
                                }

                                if (part.TryGetProperty("annotations", out var annEl) && annEl.ValueKind == JsonValueKind.Array)
                                {
                                    foreach (var ann in annEl.EnumerateArray())
                                    {
                                        if (ann.ValueKind != JsonValueKind.Object
                                            || !ann.TryGetProperty("type", out var annTypeEl)
                                            || !string.Equals(annTypeEl.GetString(), "file_citation", StringComparison.Ordinal))
                                        {
                                            continue;
                                        }

                                        var filename = ann.TryGetProperty("filename", out var fnEl) && fnEl.ValueKind == JsonValueKind.String
                                            ? fnEl.GetString()?.Trim()
                                            : null;
                                        if (string.IsNullOrWhiteSpace(filename))
                                        {
                                            continue;
                                        }

                                        var fileId = ann.TryGetProperty("file_id", out var fiEl) && fiEl.ValueKind == JsonValueKind.String
                                            ? fiEl.GetString()?.Trim()
                                            : null;

                                        if (seenCitations.Add((fileId, filename)))
                                        {
                                            citations.Add(new LlmKbCitation(fileId, filename));
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            var reply = textParts.Count > 0
                ? string.Join("\n\n", textParts)
                : root.TryGetProperty("output_text", out var topTextEl) && topTextEl.ValueKind == JsonValueKind.String
                    ? topTextEl.GetString() ?? string.Empty
                    : string.Empty;

            if (string.IsNullOrWhiteSpace(reply))
            {
                return false;
            }

            var modelReturned = root.TryGetProperty("model", out var modelEl) && modelEl.ValueKind == JsonValueKind.String
                ? modelEl.GetString() ?? fallbackModel
                : fallbackModel;

            var inputTokens = fallbackInputTokens;
            var outputTokens = 0;
            if (root.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object)
            {
                if (usageEl.TryGetProperty("input_tokens", out var inEl) && inEl.TryGetInt32(out var parsedIn))
                {
                    inputTokens = parsedIn;
                }

                if (usageEl.TryGetProperty("output_tokens", out var outEl) && outEl.TryGetInt32(out var parsedOut))
                {
                    outputTokens = parsedOut;
                }
            }

            parsed = new ParsedResponsePayload(reply.Trim(), citations, modelReturned, inputTokens, outputTokens);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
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
