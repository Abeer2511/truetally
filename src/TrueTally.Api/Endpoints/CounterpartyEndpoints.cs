using System.Text.Json;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;

namespace TrueTally.Api.Endpoints;

public static class CounterpartyEndpoints
{
    public static IEndpointRouteBuilder MapCounterpartyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/counterparties", async (
            CounterpartyService service,
            CancellationToken cancellationToken) =>
        {
            var items = await service.ListCounterpartiesAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(items);
        });

        endpoints.MapPost("/api/counterparties", async (
            HttpContext context,
            CounterpartyService service,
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
                    var created = await service.CreateCounterpartyAsync(json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.Created($"/api/counterparties/{created.Id}", created);
                }
                catch (LineLabelProblemException ex)
                {
                    return LineEndpoints.ToProblemResult(ex);
                }
            }
        });

        endpoints.MapPatch("/api/counterparties/{counterpartyId:int}", async (
            int counterpartyId,
            HttpContext context,
            CounterpartyService service,
            CancellationToken cancellationToken) =>
        {
            if (counterpartyId <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "counterpartyId must be positive.");
            }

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
                    var updated = await service.UpdateCounterpartyAsync(counterpartyId, json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.Ok(updated);
                }
                catch (LineLabelProblemException ex)
                {
                    return LineEndpoints.ToProblemResult(ex);
                }
            }
        });

        endpoints.MapGet("/api/counterparty-rules", async (
            int? counterpartyId,
            CounterpartyService service,
            CancellationToken cancellationToken) =>
        {
            if (counterpartyId is <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "counterpartyId must be positive.");
            }

            var rules = await service.ListRulesAsync(counterpartyId, cancellationToken).ConfigureAwait(false);
            return Results.Ok(rules);
        });

        endpoints.MapPost("/api/counterparty-rules", async (
            HttpContext context,
            CounterpartyService service,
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
                    var created = await service.CreateRuleAsync(json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.Created($"/api/counterparty-rules/{created.Id}", created);
                }
                catch (LineLabelProblemException ex)
                {
                    return LineEndpoints.ToProblemResult(ex);
                }
            }
        });

        endpoints.MapPost("/api/counterparty-rules/preview", async (
            HttpContext context,
            CounterpartyService service,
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
                    var preview = await service.PreviewRuleAsync(json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.Ok(preview);
                }
                catch (LineLabelProblemException ex)
                {
                    return LineEndpoints.ToProblemResult(ex);
                }
            }
        });

        endpoints.MapPatch("/api/counterparty-rules/{ruleId:int}", async (
            int ruleId,
            HttpContext context,
            CounterpartyService service,
            CancellationToken cancellationToken) =>
        {
            if (ruleId <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "ruleId must be positive.");
            }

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
                    var updated = await service.UpdateRuleAsync(ruleId, json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.Ok(updated);
                }
                catch (LineLabelProblemException ex)
                {
                    return LineEndpoints.ToProblemResult(ex);
                }
            }
        });

        endpoints.MapDelete("/api/counterparty-rules/{ruleId:int}", async (
            int ruleId,
            CounterpartyService service,
            CancellationToken cancellationToken) =>
        {
            if (ruleId <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "ruleId must be positive.");
            }

            try
            {
                await service.RetireRuleAsync(ruleId, cancellationToken).ConfigureAwait(false);
                return Results.NoContent();
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        return endpoints;
    }
}
