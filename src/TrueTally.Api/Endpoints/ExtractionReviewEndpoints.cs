using System.Text.Json.Serialization;
using TrueTally.Api.Documents;
using TrueTally.Api.Http;
using TrueTally.Core;

namespace TrueTally.Api.Endpoints;

public sealed record ExtractionReviewPageTextDto(
    [property: JsonPropertyName("pageNumber")] int PageNumber,
    [property: JsonPropertyName("lines")] IReadOnlyList<string> Lines);

public sealed record ExtractionReviewDto(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("documentId")] int DocumentId,
    [property: JsonPropertyName("docType")] string DocType,
    [property: JsonPropertyName("llmCallId")] long? LlmCallId,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("failedCheck")] string? FailedCheck,
    [property: JsonPropertyName("failedDetail")] string? FailedDetail,
    [property: JsonPropertyName("extractedJson")] string ExtractedJson,
    [property: JsonPropertyName("sourcePages")] IReadOnlyList<ExtractionReviewPageTextDto> SourcePages,
    [property: JsonPropertyName("createdAt")] string CreatedAt,
    [property: JsonPropertyName("updatedAt")] string UpdatedAt);

public sealed record ExtractionReviewUpdateDto(
    [property: JsonPropertyName("extractedJson")] string? ExtractedJson,
    [property: JsonPropertyName("acceptReconciliationGap")] bool? AcceptReconciliationGap = null);

public static class ExtractionReviewEndpoints
{
    public static IEndpointRouteBuilder MapExtractionReviewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/extraction-reviews", async (
            string? state,
            ExtractionReviewService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var items = await service.ListReviewsAsync(state, cancellationToken).ConfigureAwait(false);
                return Results.Ok(items);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblem(ex);
            }
        });

        endpoints.MapGet("/api/extraction-reviews/{reviewId:int}", async (
            int reviewId,
            ExtractionReviewService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var item = await service.GetReviewAsync(reviewId, cancellationToken).ConfigureAwait(false);
                return Results.Ok(item);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblem(ex);
            }
        });

        endpoints.MapPut("/api/extraction-reviews/{reviewId:int}", async (
            int reviewId,
            ExtractionReviewUpdateDto body,
            ExtractionReviewService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var item = await service.UpdateReviewAsync(
                        reviewId,
                        body.ExtractedJson ?? string.Empty,
                        body.AcceptReconciliationGap ?? false,
                        cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(item);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblem(ex);
            }
        });

        endpoints.MapPost("/api/extraction-reviews/{reviewId:int}/discard", async (
            int reviewId,
            ExtractionReviewService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var item = await service.DiscardReviewAsync(reviewId, cancellationToken).ConfigureAwait(false);
                return Results.Ok(item);
            }
            catch (DocumentImportProblemException ex)
            {
                return ToProblem(ex);
            }
        });

        return endpoints;
    }

    private static IResult ToProblem(DocumentImportProblemException ex) =>
        Results.Problem(
            statusCode: ex.StatusCode,
            title: ex.Title,
            detail: ex.Message,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = ex.Code,
            });
}
