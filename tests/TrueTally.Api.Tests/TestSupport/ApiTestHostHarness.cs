using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using TrueTally.Api.Hosting;
using TrueTally.Api.Tests.Logging;
using TrueTally.Security;

namespace TrueTally.Api.Tests.TestSupport;

public sealed class ApiTestHostHarness : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly HttpClientHandler _handler;
    private readonly bool _ownsTempRoot;

    public string TempRoot { get; }

    public string LogDirectory { get; }

    public string DataDirectory { get; }

    public CapturingLogSink LogSink { get; }

    public HttpClient Client { get; }

    public Uri Address { get; }

    public CookieContainer Cookies => _handler.CookieContainer;

    public IServiceProvider Services => _app.Services;

    private ApiTestHostHarness(
        WebApplication app,
        HttpClientHandler handler,
        HttpClient client,
        Uri address,
        string tempRoot,
        string logDirectory,
        string dataDirectory,
        CapturingLogSink logSink,
        bool ownsTempRoot)
    {
        _app = app;
        _handler = handler;
        Client = client;
        Address = address;
        TempRoot = tempRoot;
        LogDirectory = logDirectory;
        DataDirectory = dataDirectory;
        LogSink = logSink;
        _ownsTempRoot = ownsTempRoot;
    }

    public static async Task<ApiTestHostHarness> StartAsync(
        string? connectionString = null,
        TimeProvider? timeProvider = null,
        IConsolePrompt? consolePrompt = null,
        string? webRootPath = null,
        string? existingTempRoot = null,
        bool runBackgroundWorkers = false,
        Action<IServiceCollection, IConfiguration>? configureServices = null,
        Action<IEndpointRouteBuilder>? configureEndpoints = null)
    {
        var ownsTempRoot = existingTempRoot is null;
        var tempRoot = existingTempRoot ?? Path.Combine(
            Path.GetTempPath(),
            "truetally_api_tests",
            Guid.NewGuid().ToString("N"));
        var logDir = Path.Combine(tempRoot, "logs");
        var dataDir = Path.Combine(tempRoot, "data");
        Directory.CreateDirectory(logDir);
        Directory.CreateDirectory(dataDir);

        var sink = new CapturingLogSink();
        var options = new TrueTallyHostOptions
        {
            AdditionalLogSink = sink,
            PortOverride = 0,
            EnvironmentName = Environments.Development,
            ContentRootPath = LocateApiProjectDirectory(),
            WebRootPathOverride = webRootPath,
            TimeProvider = timeProvider,
            ConsolePrompt = consolePrompt,
            RunBackgroundWorkers = runBackgroundWorkers,
            ConfigureServices = configureServices,
            ConfigureAdditionalEndpoints = configureEndpoints,
        };

        var args = new List<string>
        {
            $"--TrueTally:LogDirectory={logDir}",
            $"--TrueTally:DataDirectory={dataDir}",
            $"--ConnectionStrings:Default={connectionString ?? string.Empty}",
        };

        var app = TrueTallyApiHost.BuildWebApplication([.. args], options);
        await app.StartAsync();

        var addresses = app.Services.GetRequiredService<IServer>()
            .Features
            .Get<IServerAddressesFeature>()?
            .Addresses;

        addresses.ShouldNotBeNull();
        addresses.Count.ShouldBe(1);

        var address = new Uri(addresses.Single(), UriKind.Absolute);
        var handler = new HttpClientHandler
        {
            UseCookies = true,
            CookieContainer = new CookieContainer(),
        };
        var client = new HttpClient(handler) { BaseAddress = address };

        return new ApiTestHostHarness(app, handler, client, address, tempRoot, logDir, dataDir, sink, ownsTempRoot);
    }

    public HttpClient CreateAnonymousClient() => new(new HttpClientHandler { UseCookies = false })
    {
        BaseAddress = Address,
    };

    public async Task UnlockAsync(string passphrase = "dev")
    {
        using var response = await Client.PostAsJsonAsync("/api/session/unlock", new { passphrase });
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        _handler.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();

        if (_ownsTempRoot && Directory.Exists(TempRoot))
        {
            Directory.Delete(TempRoot, recursive: true);
        }
    }

    public static string LocateApiProjectDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "src", "TrueTally.Api");
            if (File.Exists(Path.Combine(candidate, "TrueTally.Api.csproj")))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate src/TrueTally.Api from test output directory.");
    }
}
