using System.Text.Json;

namespace TrueTally.Llm;

public sealed record LlmStructuredRequest(
    string Purpose,
    int? DocumentId,
    string SystemPrompt,
    string DocumentText,
    string SchemaName,
    string SchemaDescription,
    JsonElement JsonSchema,
    string PromptVersion,
    string SchemaVersion,
    int? PageCount = null);

public sealed record LlmStructuredResult(
    long LlmCallId,
    string JsonPayload,
    string ModelReturned,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd,
    int LatencyMs,
    byte Attempts);

public sealed class LlmGatewayException : Exception
{
    public string Code { get; }
    public string? Detail { get; }
    public long? LlmCallId { get; }

    public LlmGatewayException(string code, string detail, long? llmCallId = null, Exception? inner = null)
        : base(code, inner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
        Detail = detail;
        LlmCallId = llmCallId;
    }
}
