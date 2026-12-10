using System.Globalization;
using System.Text.Json;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;

namespace TrueTally.Api.Endpoints;

public static class LineEndpoints
{
    private static readonly HashSet<string> ValidLabelStates = new(StringComparer.Ordinal)
    {
        "any", "unlabelled", "ruled", "manual", "decide_later",
    };

    public static IEndpointRouteBuilder MapLineEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/lines", async (
            int? accountId,
            string? from,
            string? to,
            string? labelState,
            string? search,
            string? cursor,
            int? limit,
            LineLabelService service,
            CancellationToken cancellationToken) =>
        {
            if (accountId is <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "accountId must be positive.");
            }

            if (!TryParseOptionalDate(from, out var fromDate))
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "from must be yyyy-MM-dd.");
            }

            if (!TryParseOptionalDate(to, out var toDate))
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "to must be yyyy-MM-dd.");
            }

            var effectiveLabelState = string.IsNullOrEmpty(labelState) ? "any" : labelState;
            if (!ValidLabelStates.Contains(effectiveLabelState))
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "Invalid labelState.");
            }

            if (search is { Length: > 100 })
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "search cannot exceed 100 characters.");
            }

            var effectiveLimit = limit ?? 100;
            if (effectiveLimit is < 1 or > 500)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "limit must be between 1 and 500.");
            }

            try
            {
                var result = await service.ListLinesAsync(
                    new ListLinesQuery(accountId, fromDate, toDate, effectiveLabelState, search, cursor, effectiveLimit),
                    cancellationToken).ConfigureAwait(false);
                return Results.Ok(result);
            }
            catch (LineLabelProblemException ex)
            {
                return ToProblemResult(ex);
            }
        });

        endpoints.MapPut("/api/lines/{accountId:int}/{lineKey}/label", async (
            int accountId,
            string lineKey,
            HttpContext context,
            LineLabelService service,
            CancellationToken cancellationToken) =>
        {
            if (accountId <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "accountId must be positive.");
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
                    var line = await service.SetLabelAsync(accountId, lineKey, json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.Ok(line);
                }
                catch (LineLabelProblemException ex)
                {
                    return ToProblemResult(ex);
                }
            }
        });

        endpoints.MapDelete("/api/lines/{accountId:int}/{lineKey}/label", async (
            int accountId,
            string lineKey,
            LineLabelService service,
            CancellationToken cancellationToken) =>
        {
            if (accountId <= 0)
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "accountId must be positive.");
            }

            try
            {
                var line = await service.ClearLabelAsync(accountId, lineKey, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(line);
            }
            catch (LineLabelProblemException ex)
            {
                return ToProblemResult(ex);
            }
        });

        endpoints.MapPost("/api/labels/bulk", async (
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
                    var result = await service.BulkLabelAsync(json.RootElement, cancellationToken)
                        .ConfigureAwait(false);
                    return Results.Ok(result);
                }
                catch (LineLabelProblemException ex)
                {
                    return ToProblemResult(ex);
                }
            }
        });

        endpoints.MapGet("/api/review/unknown-payees", async (
            string? from,
            string? to,
            UnknownPayeesService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseOptionalDate(from, out var fromDate) || !TryParseOptionalDate(to, out var toDate))
            {
                return TrueTallyProblem.Result(StatusCodes.Status400BadRequest, "validation_failed", "Validation failed", "from and to must be yyyy-MM-dd.");
            }

            var groups = await service.ListUnknownPayeesAsync(fromDate, toDate, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(groups);
        });

        return endpoints;
    }

    internal static bool TryParseOptionalDate(string? value, out DateOnly? parsed)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsed = null;
            return true;
        }

        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            parsed = d;
            return true;
        }

        parsed = null;
        return false;
    }

    internal static IResult ToProblemResult(LineLabelProblemException ex) =>
        TrueTallyProblem.Result(ex.StatusCode, ex.Code, ex.Title, ex.Detail);
}
