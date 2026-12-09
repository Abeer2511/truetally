using System.Globalization;
using Microsoft.Extensions.Primitives;
using TrueTally.Core;

namespace TrueTally.Api.Http;

/// <summary>
/// Rejects any request whose <c>Host</c> header is not <c>localhost</c> or <c>127.0.0.1</c> (D-032).
/// </summary>
public sealed class HostHeaderFilterMiddleware(RequestDelegate next, Serilog.ILogger logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsAllowedHostHeader(context.Request.Headers.Host))
        {
            logger.Warning("Event {EventCode}", LogEvents.HttpHostRejected);
            await TrueTallyProblem.WriteAsync(
                context,
                StatusCodes.Status400BadRequest,
                code: "invalid_host",
                title: "Invalid Host header",
                detail: "Only localhost and 127.0.0.1 hosts are permitted.",
                cancellationToken: context.RequestAborted);
            return;
        }

        await next(context);
    }

    public static bool IsAllowedHostHeader(StringValues hostHeaders)
    {
        if (hostHeaders.Count != 1)
        {
            return false;
        }

        var rawHost = hostHeaders[0];
        if (string.IsNullOrWhiteSpace(rawHost))
        {
            return false;
        }

        foreach (var ch in rawHost)
        {
            if (char.IsWhiteSpace(ch) || ch is '/' or '\\' or '@' or '?' or '#' or '[' or ']')
            {
                return false;
            }
        }

        var colonIndex = rawHost.IndexOf(':', StringComparison.Ordinal);
        string hostPart;
        if (colonIndex >= 0)
        {
            hostPart = rawHost[..colonIndex];
            var portPart = rawHost[(colonIndex + 1)..];
            if (portPart.Length == 0
                || portPart.Any(static c => c is < '0' or > '9')
                || !int.TryParse(portPart, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                || port is < 1 or > 65535)
            {
                return false;
            }
        }
        else
        {
            hostPart = rawHost;
        }

        return hostPart.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || hostPart.Equals("127.0.0.1", StringComparison.Ordinal);
    }
}
