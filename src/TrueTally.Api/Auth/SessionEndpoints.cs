using TrueTally.Api.Http;

namespace TrueTally.Api.Auth;

public static class SessionEndpoints
{
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/session", static (HttpContext context, SessionService sessionService) =>
        {
            context.Request.Cookies.TryGetValue(SessionService.SessionCookieName, out var token);
            var state = sessionService.GetState(token);
            return Results.Ok(state);
        });

        endpoints.MapPost("/api/session/unlock", async (
            HttpContext context,
            UnlockAttemptRequest? request,
            SessionService sessionService) =>
        {
            if (request is null
                || string.IsNullOrEmpty(request.Passphrase)
                || request.Passphrase.Length > 200)
            {
                return TrueTallyProblem.Result(
                    StatusCodes.Status400BadRequest,
                    code: "validation_failed",
                    title: "Validation failed",
                    detail: "Passphrase must be 1 to 200 characters.");
            }

            var result = await sessionService.UnlockAsync(request.Passphrase, context.RequestAborted)
                .ConfigureAwait(false);

            return result.Outcome switch
            {
                UnlockOutcome.Unlocked => WriteUnlockedResponse(context, result.SessionToken!),
                UnlockOutcome.TooManyAttempts => TrueTallyProblem.Result(
                    StatusCodes.Status429TooManyRequests,
                    code: "too_many_attempts",
                    title: "Too many attempts",
                    detail: "Unlocking is temporarily locked after 5 wrong passphrases."),
                _ => TrueTallyProblem.Result(
                    StatusCodes.Status401Unauthorized,
                    code: "wrong_passphrase",
                    title: "Wrong passphrase",
                    detail: "The passphrase did not match."),
            };
        });

        endpoints.MapPost("/api/session/lock", static (HttpContext context, SessionService sessionService) =>
        {
            context.Request.Cookies.TryGetValue(SessionService.SessionCookieName, out var token);
            sessionService.Lock(token);
            context.Response.Cookies.Delete(SessionService.SessionCookieName, SessionService.BuildSessionCookieOptions());
            return Results.NoContent();
        });

        return endpoints;
    }

    private static IResult WriteUnlockedResponse(HttpContext context, string token)
    {
        context.Response.Cookies.Append(
            SessionService.SessionCookieName,
            token,
            SessionService.BuildSessionCookieOptions());
        return Results.NoContent();
    }
}
