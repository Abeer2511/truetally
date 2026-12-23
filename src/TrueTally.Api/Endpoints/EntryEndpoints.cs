using System.Text.Json;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;
using TrueTally.Core;

namespace TrueTally.Api.Endpoints;

public static class EntryEndpoints
{
    private static readonly HashSet<string> ValidOrigins = new(StringComparer.Ordinal)
    {
        "any", "derived", "manual",
    };

    private static readonly HashSet<string> ValidSortFields = new(StringComparer.Ordinal)
    {
        "date", "amount", "description", "kind",
    };

    private static readonly HashSet<string> ValidSortDirs = new(StringComparer.Ordinal)
    {
        "asc", "desc",
    };

    public static IEndpointRouteBuilder MapEntryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/entries", async (
            int? accountId,
            int? categoryId,
            string? kind,
            string? origin,
            string? from,
            string? to,
            string? search,
            string? sortBy,
            string? sortDir,
            int? page,
            string? cursor,
            int? limit,
            LineLabelService service,
            CancellationToken cancellationToken) =>
        {
            if (accountId is <= 0 || categoryId is <= 0)
            {
                return ApiMessages.ValidationProblem("Please select a valid account and category filter.");
            }

            if (kind is not null && !EntryKinds.All.Contains(kind))
            {
                return ApiMessages.ValidationProblem("Please select a valid entry kind filter.");
            }

            var effectiveOrigin = string.IsNullOrWhiteSpace(origin) ? "any" : origin.Trim();
            if (!ValidOrigins.Contains(effectiveOrigin))
            {
                return ApiMessages.ValidationProblem("Please select a valid entry origin filter.");
            }

            if (!LineEndpoints.TryParseOptionalDate(from, out var fromDate)
                || !LineEndpoints.TryParseOptionalDate(to, out var toDate))
            {
                return ApiMessages.ValidationProblem("Filter dates must be valid dates (YYYY-MM-DD).");
            }

            var effectiveSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
            if (effectiveSearch is { Length: > 500 })
            {
                return ApiMessages.ValidationProblem("Search filter cannot exceed 500 characters.");
            }

            var effectiveSortBy = string.IsNullOrWhiteSpace(sortBy) ? "date" : sortBy.Trim();
            if (!ValidSortFields.Contains(effectiveSortBy))
            {
                return ApiMessages.ValidationProblem("Please select a valid sort field.");
            }

            var effectiveSortDir = string.IsNullOrWhiteSpace(sortDir) ? "desc" : sortDir.Trim();
            if (!ValidSortDirs.Contains(effectiveSortDir))
            {
                return ApiMessages.ValidationProblem("Sort direction must be ascending or descending.");
            }

            if (page is < 1)
            {
                return ApiMessages.ValidationProblem("Page number must be at least 1.");
            }

            var effectiveLimit = limit ?? 100;
            if (effectiveLimit is < 1 or > 500)
            {
                return ApiMessages.ValidationProblem("Page size must be between 1 and 500.");
            }

            try
            {
                var result = await service.ListEntriesAsync(
                    new ListEntriesQuery(
                        accountId,
                        categoryId,
                        kind,
                        fromDate,
                        toDate,
                        cursor,
                        effectiveLimit,
                        effectiveOrigin == "any" ? null : effectiveOrigin,
                        effectiveSearch,
                        effectiveSortBy,
                        effectiveSortDir,
                        page),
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
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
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
                return ApiMessages.ValidationProblem("Invalid entry selection.");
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
