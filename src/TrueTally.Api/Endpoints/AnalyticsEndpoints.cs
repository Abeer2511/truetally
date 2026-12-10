using TrueTally.Api.Ledger;

namespace TrueTally.Api.Endpoints;

public static class AnalyticsEndpoints
{
    public static IEndpointRouteBuilder MapAnalyticsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/analytics/spending", async (
            string? month,
            SpendingAnalyticsService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await service.GetMonthlySpendingAsync(month ?? string.Empty, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(result);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        endpoints.MapGet("/api/analytics/spending/aggregate", async (
            string? months,
            SpendingAnalyticsService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await service.GetAggregateSpendingAsync(months ?? string.Empty, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(result);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        endpoints.MapGet("/api/analytics/spending/trend", async (
            string? from,
            string? to,
            SpendingAnalyticsService service,
            CancellationToken cancellationToken) =>
        {
            try
            {
                var result = await service.GetSpendingTrendAsync(from ?? string.Empty, to ?? string.Empty, cancellationToken)
                    .ConfigureAwait(false);
                return Results.Ok(result);
            }
            catch (LineLabelProblemException ex)
            {
                return LineEndpoints.ToProblemResult(ex);
            }
        });

        return endpoints;
    }
}
