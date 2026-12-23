using System.Globalization;
using System.Text.Json;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;
using TrueTally.Core;

namespace TrueTally.Api.Endpoints;

public static class LineEndpoints
{
    private static readonly HashSet<string> ValidLabelStates = new(StringComparer.Ordinal)
    {
        "any", "unlabelled", "ruled", "manual", "decide_later",
    };

    private static readonly HashSet<string> ValidSortFields = new(StringComparer.Ordinal)
    {
        "date", "account", "description", "amount", "classification",
    };

    private static readonly HashSet<string> ValidSortDirs = new(StringComparer.Ordinal)
    {
        "asc", "desc",
    };

    private static readonly HashSet<string> ValidEntryKinds = new(EntryKinds.All, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidBuckets = new(Buckets.All, StringComparer.Ordinal);

    public static IEndpointRouteBuilder MapLineEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/lines", async (
            int? accountId,
            string? accountIds,
            string? from,
            string? to,
            string? minAmount,
            string? maxAmount,
            string? direction,
            string? labelState,
            string? entryKind,
            int? categoryId,
            string? bucket,
            string? search,
            string? searchClauses,
            string? sortBy,
            string? sortDir,
            int? page,
            string? cursor,
            int? limit,
            LineLabelService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseOptionalDate(from, out var fromDate))
            {
                return ApiMessages.ValidationProblem("From date must be a valid date (YYYY-MM-DD).");
            }

            if (!TryParseOptionalDate(to, out var toDate))
            {
                return ApiMessages.ValidationProblem("To date must be a valid date (YYYY-MM-DD).");
            }

            var effectiveLabelState = string.IsNullOrEmpty(labelState) ? "any" : labelState;
            if (!ValidLabelStates.Contains(effectiveLabelState))
            {
                return ApiMessages.ValidationProblem("Please select a valid label state filter.");
            }

            var effectiveEntryKind = string.IsNullOrWhiteSpace(entryKind) ? null : entryKind.Trim();
            if (effectiveEntryKind is not null && !ValidEntryKinds.Contains(effectiveEntryKind))
            {
                return ApiMessages.ValidationProblem("Please select a valid classification entry kind.");
            }

            if (categoryId is <= 0)
            {
                return ApiMessages.ValidationProblem("Please select a valid category.");
            }

            var effectiveBucket = string.IsNullOrWhiteSpace(bucket) ? null : bucket.Trim();
            if (effectiveBucket is not null && !ValidBuckets.Contains(effectiveBucket))
            {
                return ApiMessages.ValidationProblem("Please select a valid bucket filter.");
            }

            var effectiveSortBy = string.IsNullOrEmpty(sortBy) ? "date" : sortBy;
            if (!ValidSortFields.Contains(effectiveSortBy))
            {
                return ApiMessages.ValidationProblem("Please select a valid sort column.");
            }

            var effectiveSortDir = string.IsNullOrEmpty(sortDir) ? "desc" : sortDir;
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
                var (minAmt, maxAmt) = StatementLineFilterHelper.ParseAmountRange(minAmount, maxAmount);
                var filter = new StatementLineFilter(
                    AccountIds: StatementLineFilterHelper.ParseAccountIds(accountId, accountIds),
                    From: fromDate,
                    To: toDate,
                    MinAmount: minAmt,
                    MaxAmount: maxAmt,
                    Direction: StatementLineFilterHelper.ParseDirection(direction),
                    SearchClauses: StatementLineFilterHelper.ParseSearchClauses(search, searchClauses));

                var result = await service.ListLinesAsync(
                    new ListLinesQuery(
                        filter,
                        effectiveLabelState,
                        effectiveSortBy,
                        effectiveSortDir,
                        cursor,
                        effectiveLimit,
                        effectiveEntryKind,
                        categoryId,
                        effectiveBucket,
                        page),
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
                return ApiMessages.ValidationProblem("Please select a valid account.");
            }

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
                return ApiMessages.ValidationProblem("Please select a valid account.");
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
                return ApiMessages.ValidationProblem(ApiMessages.InvalidRequestFormat);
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
            string? accountIds,
            string? from,
            string? to,
            string? minAmount,
            string? maxAmount,
            string? direction,
            string? search,
            string? searchClauses,
            UnknownPayeesService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryParseOptionalDate(from, out var fromDate) || !TryParseOptionalDate(to, out var toDate))
            {
                return ApiMessages.ValidationProblem("Filter dates must be valid dates (YYYY-MM-DD).");
            }

            try
            {
                var (minAmt, maxAmt) = StatementLineFilterHelper.ParseAmountRange(minAmount, maxAmount);
                var filter = new StatementLineFilter(
                    AccountIds: StatementLineFilterHelper.ParseAccountIds(null, accountIds),
                    From: fromDate,
                    To: toDate,
                    MinAmount: minAmt,
                    MaxAmount: maxAmt,
                    Direction: StatementLineFilterHelper.ParseDirection(direction),
                    SearchClauses: StatementLineFilterHelper.ParseSearchClauses(search, searchClauses));

                var groups = await service.ListUnknownPayeesAsync(filter, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(groups);
            }
            catch (LineLabelProblemException ex)
            {
                return ToProblemResult(ex);
            }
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
