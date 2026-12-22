using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using TrueTally.Api.Http;
using TrueTally.Llm;

namespace TrueTally.Api.Endpoints;

public sealed record KbChatMessageDto(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);

public sealed record KbChatCitationDto(
    [property: JsonPropertyName("fileId")] string? FileId,
    [property: JsonPropertyName("filename")] string Filename);

public sealed record KbChatResponseDto(
    [property: JsonPropertyName("reply")] string Reply,
    [property: JsonPropertyName("citations")] IReadOnlyList<KbChatCitationDto> Citations,
    [property: JsonPropertyName("modelReturned")] string ModelReturned,
    [property: JsonPropertyName("inputTokens")] int InputTokens,
    [property: JsonPropertyName("outputTokens")] int OutputTokens,
    [property: JsonPropertyName("costUsd")] string CostUsd,
    [property: JsonPropertyName("llmCallId")] long LlmCallId);

public static class KbChatEndpoints
{
    public const int MaxMessages = 20;
    public const int MaxMessageLength = 8_000;

    public static IEndpointRouteBuilder MapKbChatEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/kb/chat", async (
            HttpContext context,
            ILlmGateway llmGateway) =>
        {
            JsonDocument doc;
            try
            {
                doc = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
            }

            List<LlmChatMessage> messages;
            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object
                    || !doc.RootElement.TryGetProperty("messages", out var messagesEl)
                    || messagesEl.ValueKind != JsonValueKind.Array)
                {
                    return ApiMessages.ValidationProblem("Provide a messages array with at least one message.");
                }

                var count = messagesEl.GetArrayLength();
                if (count is < 1 or > MaxMessages)
                {
                    return ApiMessages.ValidationProblem($"Send between 1 and {MaxMessages} chat messages per request.");
                }

                messages = new List<LlmChatMessage>(count);
                foreach (var item in messagesEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGetProperty("role", out var roleEl)
                        || roleEl.ValueKind != JsonValueKind.String
                        || !item.TryGetProperty("content", out var contentEl)
                        || contentEl.ValueKind != JsonValueKind.String)
                    {
                        return ApiMessages.ValidationProblem("Each chat message needs a role and text content.");
                    }

                    var role = roleEl.GetString();
                    var content = contentEl.GetString()?.Trim();
                    if (role is not ("user" or "assistant"))
                    {
                        return ApiMessages.ValidationProblem("Chat message role must be user or assistant.");
                    }

                    if (string.IsNullOrEmpty(content) || content.Length > MaxMessageLength)
                    {
                        return ApiMessages.ValidationProblem($"Each chat message must be between 1 and {MaxMessageLength:N0} characters.");
                    }

                    messages.Add(new LlmChatMessage(role, content));
                }

                if (messages[^1].Role != "user")
                {
                    return ApiMessages.ValidationProblem("The latest chat message must be from the user.");
                }
            }

            try
            {
                var result = await llmGateway.AskKnowledgeBaseAsync(
                    new LlmKbChatRequest(messages),
                    context.RequestAborted).ConfigureAwait(false);

                var citations = result.Citations
                    .Select(static c => new KbChatCitationDto(c.FileId, c.Filename))
                    .ToList();

                return Results.Ok(new KbChatResponseDto(
                    Reply: result.Reply,
                    Citations: citations,
                    ModelReturned: result.ModelReturned,
                    InputTokens: result.InputTokens,
                    OutputTokens: result.OutputTokens,
                    CostUsd: result.CostUsd.ToString("0.000000", CultureInfo.InvariantCulture),
                    LlmCallId: result.LlmCallId));
            }
            catch (LlmGatewayException ex)
            {
                return ex.Code switch
                {
                    "kb_vector_store_missing" or "openai_key_missing" =>
                        TrueTallyProblem.Result(StatusCodes.Status503ServiceUnavailable, ex.Code, "Knowledge base chat not configured", ex.Detail ?? "Knowledge base chat is not configured."),
                    "refused_size" =>
                        TrueTallyProblem.Result(StatusCodes.Status400BadRequest, ex.Code, "Conversation too long", ex.Detail ?? "Conversation exceeds the token limit."),
                    "llm_quota_exceeded" =>
                        TrueTallyProblem.Result(StatusCodes.Status429TooManyRequests, ex.Code, "OpenAI quota reached", ex.Detail ?? "OpenAI quota reached."),
                    _ =>
                        TrueTallyProblem.Result(StatusCodes.Status502BadGateway, ex.Code, "AI request failed", ex.Detail ?? "The AI service could not answer right now."),
                };
            }
        });

        return endpoints;
    }
}
