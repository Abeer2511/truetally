using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;

namespace TrueTally.Api.Http;

public sealed class TrueTallyProblemPayload
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("status")]
    public required int Status { get; init; }

    [JsonPropertyName("detail")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Detail { get; init; }

    [JsonPropertyName("code")]
    public required string Code { get; init; }

    [JsonPropertyName("check")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Check { get; init; }

    [JsonPropertyName("location")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Location { get; init; }

    [JsonPropertyName("expected")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Expected { get; init; }

    [JsonPropertyName("found")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Found { get; init; }

    [JsonPropertyName("errors")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string[]>? Errors { get; init; }
}

/// <summary>
/// Produces RFC 9457 <c>application/problem+json</c> responses matching <c>docs/api/openapi.yaml</c>.
/// </summary>
public static class TrueTallyProblem
{
    public const string MediaType = "application/problem+json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static TrueTallyProblemPayload Create(
        int status,
        string code,
        string? title = null,
        string? detail = null,
        string? check = null,
        string? location = null,
        string? expected = null,
        string? found = null,
        IReadOnlyDictionary<string, string[]>? errors = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        return new TrueTallyProblemPayload
        {
            Type = TypeUriForStatus(status),
            Title = string.IsNullOrWhiteSpace(title) ? TitleForStatus(status) : title,
            Status = status,
            Detail = detail,
            Code = code,
            Check = check,
            Location = location,
            Expected = expected,
            Found = found,
            Errors = errors,
        };
    }

    public static Task WriteAsync(
        HttpContext context,
        int status,
        string code,
        string? title = null,
        string? detail = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var payload = Create(status, code, title, detail);
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(payload, JsonOptions, MediaType, cancellationToken);
    }

    public static IResult Result(
        int status,
        string code,
        string? title = null,
        string? detail = null,
        string? check = null,
        string? location = null,
        string? expected = null,
        string? found = null) =>
        Results.Json(
            Create(status, code, title, detail, check, location, expected, found),
            options: JsonOptions,
            contentType: MediaType,
            statusCode: status);

    public static string CodeForStatus(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "validation_failed",
        StatusCodes.Status401Unauthorized => "locked",
        StatusCodes.Status404NotFound => "not_found",
        StatusCodes.Status405MethodNotAllowed => "method_not_allowed",
        StatusCodes.Status409Conflict => "conflict",
        StatusCodes.Status413PayloadTooLarge => "payload_too_large",
        StatusCodes.Status429TooManyRequests => "too_many_attempts",
        StatusCodes.Status503ServiceUnavailable => "schema_behind",
        _ when status >= 500 => "internal_error",
        _ => "request_failed",
    };

    public static string TypeUriForStatus(int status) => status switch
    {
        400 => "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        401 => "https://tools.ietf.org/html/rfc9110#section-15.5.2",
        403 => "https://tools.ietf.org/html/rfc9110#section-15.5.4",
        404 => "https://tools.ietf.org/html/rfc9110#section-15.5.5",
        405 => "https://tools.ietf.org/html/rfc9110#section-15.5.6",
        409 => "https://tools.ietf.org/html/rfc9110#section-15.5.10",
        413 => "https://tools.ietf.org/html/rfc9110#section-15.5.14",
        415 => "https://tools.ietf.org/html/rfc9110#section-15.5.16",
        429 => "https://tools.ietf.org/html/rfc9110#section-15.5.29",
        500 => "https://tools.ietf.org/html/rfc9110#section-15.6.1",
        503 => "https://tools.ietf.org/html/rfc9110#section-15.6.4",
        _ => "about:blank",
    };

    private static string TitleForStatus(int status)
    {
        var phrase = ReasonPhrases.GetReasonPhrase(status);
        return string.IsNullOrEmpty(phrase) ? "Request error" : phrase;
    }

    internal static JsonSerializerOptions SerializerOptions => JsonOptions;
}

internal sealed class TrueTallyProblemDetailsWriter : IProblemDetailsWriter
{
    public bool CanWrite(ProblemDetailsContext context) => true;

    public ValueTask WriteAsync(ProblemDetailsContext context)
    {
        var details = context.ProblemDetails;
        var status = details.Status ?? context.HttpContext.Response.StatusCode;
        if (status < 400)
        {
            status = StatusCodes.Status500InternalServerError;
        }

        var code = details.Extensions.TryGetValue("code", out var rawCode)
            && rawCode is string codeText
            && !string.IsNullOrWhiteSpace(codeText)
                ? codeText
                : TrueTallyProblem.CodeForStatus(status);

        IReadOnlyDictionary<string, string[]>? errors = null;
        if (details is HttpValidationProblemDetails validationDetails)
        {
            errors = validationDetails.Errors.AsReadOnly();
        }

        var payload = new TrueTallyProblemPayload
        {
            Type = string.IsNullOrWhiteSpace(details.Type) ? TrueTallyProblem.TypeUriForStatus(status) : details.Type,
            Title = string.IsNullOrWhiteSpace(details.Title) ? ReasonPhrases.GetReasonPhrase(status) : details.Title,
            Status = status,
            Detail = details.Detail,
            Code = code,
            Check = details.Extensions.TryGetValue("check", out var check) ? check as string : null,
            Location = details.Extensions.TryGetValue("location", out var location) ? location as string : null,
            Expected = details.Extensions.TryGetValue("expected", out var expected) ? expected as string : null,
            Found = details.Extensions.TryGetValue("found", out var found) ? found as string : null,
            Errors = errors,
        };

        context.HttpContext.Response.StatusCode = status;
        return new ValueTask(
            context.HttpContext.Response.WriteAsJsonAsync(
                payload,
                TrueTallyProblem.SerializerOptions,
                TrueTallyProblem.MediaType,
                context.HttpContext.RequestAborted));
    }
}
