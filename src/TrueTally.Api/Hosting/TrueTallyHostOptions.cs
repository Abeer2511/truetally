using Serilog.Core;
using TrueTally.Security;

namespace TrueTally.Api.Hosting;

/// <summary>
/// Optional overrides used by tests and custom host callers.
/// </summary>
public sealed class TrueTallyHostOptions
{
    public ILogEventSink? AdditionalLogSink { get; init; }

    public int? PortOverride { get; init; }

    public string? EnvironmentName { get; init; }

    public string? ContentRootPath { get; init; }

    public string? WebRootPathOverride { get; init; }

    public TimeProvider? TimeProvider { get; init; }

    public IConsolePrompt? ConsolePrompt { get; init; }

    public IKeyProtector? KeyProtector { get; init; }

    public bool RunBackgroundWorkers { get; init; } = true;

    public Action<IServiceCollection, IConfiguration>? ConfigureServices { get; init; }

    public Action<IEndpointRouteBuilder>? ConfigureAdditionalEndpoints { get; init; }
}
