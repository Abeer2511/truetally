using System.Text.Json;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;
using TrueTally.Core;

namespace TrueTally.Api.Endpoints;

public static class EntryEndpoints
{
    public static IEndpointRouteBuilder MapEntryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/entries", async (
            int? accountId,
            int? categoryId,
            string? kind,
            string? from,
            string? to,
            string? cursor,
            int? limit,
            LineLabelService service,
            CancellationToken cancellationToken) =>
        {
            if (accountId is <= 0 || categoryId is <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "accountId and categoryId must be positive.");
            }

            if (kind is not null && !EntryKinds.All.Contains(kind))
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Invalid entry kind.");
            }

            if (!LineEndpoints.TryParseOptionalDate(from, out var fromDate)
                || !LineEndpoints.TryParseOptionalDate(to, out var toDate))
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "from and to must be yyyy-MM-dd.");
            }

            var effectiveLimit = limit ?? 100;
            if (effectiveLimit is < 1 or > 500)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "limit must be between 1 and 500.");
            }

            try
            {
                var result = await service.ListEntriesAsync(
                    new ListEntriesQuery(accountId, categoryId, kind, fromDate, toDate, cursor, effectiveLimit),
                    cancellationToken).ConfigureAwait(false);
                return Results.Ok(result);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/entries", async (
            HttpContext context,
            LineLabelService service,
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
                    var created = await service.CreateManualEntryAsync(json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.Created($"/api/entries/{created.Id}", created);
                }
                catch (LineLabelProblemException ex)
                {
                    return LineEndpoints.ToProblemResult(ex);
                }
            }
        });

        endpoints.MapGet("/api/entries/{entryId:long}", async (
            long entryId,
            LineLabelService service,
            CancellationToken cancellationToken) =>
        {
            if (entryId <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "entryId must be positive.");
            }

            var entry = await service.GetEntryAsync(entryId, cancellationToken).ConfigureAwait(false);
            if (entry is null)
            {
                return TrueTallyProblem.Result(StatusCodes.Status404NotFound, "not_found", "Entry not found");
            }

            return Results.Ok(entry);
        });

        return endpoints;
    }
}
