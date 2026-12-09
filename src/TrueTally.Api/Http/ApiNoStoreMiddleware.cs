namespace TrueTally.Api.Http;

/// <summary>
/// Enforces <c>Cache-Control: no-store</c> on every <c>/api</c> response (D-032).
/// </summary>
public sealed class ApiNoStoreMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.OnStarting(static state =>
            {
                var httpContext = (HttpContext)state;
                httpContext.Response.Headers.CacheControl = "no-store";
                return Task.CompletedTask;
            }, context);
        }

        return next(context);
    }
}
