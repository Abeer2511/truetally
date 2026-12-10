using System.Text.Json;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;
using TrueTally.Core;

namespace TrueTally.Api.Endpoints;

public static class TransferEndpoints
{
    public static IEndpointRouteBuilder MapTransferEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/transfers", async (
            string? state,
            TransferMatchingService service,
            CancellationToken cancellationToken) =>
        {
            if (!string.IsNullOrWhiteSpace(state) && !TransferStates.All.Contains(state))
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Invalid transfer state.");
            }

            var items = await service.ListTransfersAsync(
                string.IsNullOrWhiteSpace(state) ? null : state,
                cancellationToken).ConfigureAwait(false);
            return Results.Ok(items);
        });

        endpoints.MapPost("/api/transfers", async (
            HttpContext context,
            TransferMatchingService service,
            CancellationToken cancellationToken) =>
        {
            JsonDocument json;
            try
            {
                json = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Request body must be valid JSON.");
            }

            using (json)
            {
                try
                {
                    var created = await service.CreateTransferLinkAsync(json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.Created($"/api/transfers/{created.Id}", created);
                }
                catch (LineLabelProblemException ex)
                {
                    return LineEndpoints.ToProblemResult(ex);
                }
            }
        });

        endpoints.MapPost("/api/transfers/{transferId:int}/confirm", async (
            int transferId,
            TransferMatchingService service,
            CancellationToken cancellationToken) =>
        {
            if (transferId <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "transferId must be positive.");
            }

            try
            {
                var updated = await service.ConfirmTransferAsync(transferId, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(updated);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/transfers/{transferId:int}/reject", async (
            int transferId,
            TransferMatchingService service,
            CancellationToken cancellationToken) =>
        {
            if (transferId <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "transferId must be positive.");
            }

            try
            {
                var updated = await service.RejectTransferAsync(transferId, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(updated);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        return endpoints;
    }
}
