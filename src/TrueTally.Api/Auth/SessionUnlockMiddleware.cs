using TrueTally.Api.Http;

namespace TrueTally.Api.Auth;

/// <summary>
/// Rejects unauthenticated calls to protected <c>/api</c> endpoints with 401 <c>locked</c> (D-031).
/// </summary>
public sealed class SessionUnlockMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, SessionService sessionService)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(sessionService);

        if (!context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || IsPublicApiPath(context.Request.Path))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        context.Request.Cookies.TryGetValue(SessionService.SessionCookieName, out var token);
        var isUnlocked = await sessionService.ValidateAndRefreshAsync(token, context.RequestAborted)
            .ConfigureAwait(false);

        if (!isUnlocked)
        {
            await TrueTallyProblem.WriteAsync(
                context,
                StatusCodes.Status401Unauthorized,
                code: "locked",
                title: "Locked",
                detail: "Unlock TrueTally with your passphrase.",
                cancellationToken: context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    }

    public static bool IsPublicApiPath(PathString path) =>
        path.Equals("/api/health/live", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/session", StringComparison.OrdinalIgnoreCase);
}
