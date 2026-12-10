using System.Text.Json;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;

namespace TrueTally.Api.Endpoints;

public static class MonthEndpoints
{
    public static IEndpointRouteBuilder MapMonthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/coverage", async (
            MonthCoverageService service,
            CancellationToken cancellationToken) =>
        {
            var items = await service.GetCoverageAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(items);
        });

        endpoints.MapGet("/api/months", async (
            MonthCoverageService service,
            CancellationToken cancellationToken) =>
        {
            var months = await service.ListMonthsAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(months);
        });

        endpoints.MapGet("/api/months/{yearMonth}/checklist", async (
            string yearMonth,
            MonthCoverageService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var checklist = await service.GetCloseChecklistAsync(yearMonth, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(checklist);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/months/{yearMonth}/close", async (
            string yearMonth,
            MonthCoverageService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var state = await service.CloseMonthAsync(yearMonth, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(state);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/months/{yearMonth}/exemptions", async (
            string yearMonth,
            HttpContext context,
            MonthCoverageService service,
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
                    await service.AddCoverageExemptionAsync(yearMonth, json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.NoContent();
                }
                catch (LineLabelProblemException ex)
                {
                    return LineEndpoints.ToProblemResult(ex);
                }
            }
        });

        endpoints.MapGet("/api/import-sessions", async (
            ImportSessionService service,
            CancellationToken cancellationToken) =>
        {
            var sessions = await service.ListSessionsAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(sessions);
        });

        endpoints.MapPost("/api/import-sessions", async (
            HttpContext context,
            ImportSessionService service,
            CancellationToken cancellationToken) =>
        {
            string? targetMonth = null;
            if (context.Request.ContentLength is > 0 || context.Request.ContentType is not null)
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
                    var root = json.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Body must be a JSON object.");
                    }

                    if (root.TryGetProperty("targetMonth", out var tmEl) && tmEl.ValueKind != JsonValueKind.Null)
                    {
                        if (tmEl.ValueKind != JsonValueKind.String)
                        {
                            return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "targetMonth must be a string.");
                        }

                        targetMonth = tmEl.GetString();
                    }
                }
            }

            try
            {
                var session = await service.StartSessionAsync(targetMonth, cancellationToken).ConfigureAwait(false);
                return Results.Created($"/api/import-sessions/{session.Id}", session);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/import-sessions/{sessionId:int}/end", async (
            int sessionId,
            ImportSessionService service,
            CancellationToken cancellationToken) =>
        {
            if (sessionId <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "sessionId must be positive.");
            }

            try
            {
                var session = await service.EndSessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
                return Results.Ok(session);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        return endpoints;
    }
}
