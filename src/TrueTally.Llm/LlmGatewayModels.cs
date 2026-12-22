using System.Text.Json;

namespace TrueTally.Llm;

public interface ILlmGateway
{
    Task<LlmStructuredResult> ExtractCardStatementAsync(
        LlmStructuredRequest request,
        CancellationToken cancellationToken);

    Task<LlmStructuredResult> ExtractPayslipAsync(
        LlmStructuredRequest request,
        CancellationToken cancellationToken);

    Task<LlmStructuredResult> ExtractForm16Async(
        LlmStructuredRequest request,
        CancellationToken cancellationToken);

    Task<LlmStructuredResult> ExtractEpfPassbookAsync(
        LlmStructuredRequest request,
        CancellationToken cancellationToken);

    Task<LlmStructuredResult> ExtractPpfStatementAsync(
        LlmStructuredRequest request,
        CancellationToken cancellationToken);

    Task<LlmKbChatResult> AskKnowledgeBaseAsync(
        LlmKbChatRequest request,
        CancellationToken cancellationToken);
}

public sealed record LlmChatMessage(
    string Role,
    string Content);

public sealed record LlmKbChatRequest(
    IReadOnlyList<LlmChatMessage> Messages,
    string PromptVersion = "kb-chat-v1");

public sealed record LlmKbCitation(
    string? FileId,
    string Filename);

public sealed record LlmKbChatResult(
    long LlmCallId,
    string Reply,
    IReadOnlyList<LlmKbCitation> Citations,
    string ModelReturned,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd,
    int LatencyMs);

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
