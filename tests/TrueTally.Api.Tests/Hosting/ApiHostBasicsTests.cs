using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Shouldly;
using TrueTally.Api.Hosting;
using TrueTally.Api.Http;
using TrueTally.Api.Tests.Logging;
using TrueTally.Core;

namespace TrueTally.Api.Tests.Hosting;

public sealed class ApiHostBasicsTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "truetally_api_host_tests",
        Guid.NewGuid().ToString("N"));

    private readonly string _logDir;

    public ApiHostBasicsTests()
    {
        _logDir = Path.Combine(_tempRoot, "logs");
        Directory.CreateDirectory(_logDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Configuration_resolves_port_5080_in_development_and_7410_in_production()
    {
        var apiProjectDir = LocateApiProjectDirectory();

        var devConfig = new ConfigurationBuilder()
            .SetBasePath(apiProjectDir)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile("appsettings.Development.json", optional: false)
            .Build();

        var prodConfig = new ConfigurationBuilder()
            .SetBasePath(apiProjectDir)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile("appsettings.Production.json", optional: false)
            .Build();

        TrueTallyApiHost.ResolvePort(devConfig, new StubHostEnvironment(Environments.Development))
            .ShouldBe(5080);

        TrueTallyApiHost.ResolvePort(prodConfig, new StubHostEnvironment(Environments.Production))
            .ShouldBe(7410);

        var emptyConfig = new ConfigurationBuilder().Build();
        TrueTallyApiHost.ResolvePort(emptyConfig, new StubHostEnvironment(Environments.Development)).ShouldBe(5080);
        TrueTallyApiHost.ResolvePort(emptyConfig, new StubHostEnvironment(Environments.Production)).ShouldBe(7410);
    }

    [Fact]
    public async Task Host_binds_to_loopback_only_and_liveness_returns_ok_with_no_store()
    {
        var sink = new CapturingLogSink();
        await using var harness = await StartHostAsync(sink);

        harness.Address.Host.ShouldBe("127.0.0.1");

        using var response = await harness.Client.GetAsync("/api/health/live");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertHasNoStore(response);
        response.Headers.Server.ShouldBeEmpty();
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/json");

        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        doc.RootElement.ValueKind.ShouldBe(JsonValueKind.Object);
        doc.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["status"]);
        doc.RootElement.GetProperty("status").GetString().ShouldBe("ok");

        LogScan.AssertClean(sink);
    }

    [Theory]
    [InlineData("localhost", true)]
    [InlineData("localhost:5080", true)]
    [InlineData("LOCALHOST:5173", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.0.0.1:7410", true)]
    [InlineData("evil.com", false)]
    [InlineData("evil.com:5080", false)]
    [InlineData("localhost.evil.com", false)]
    [InlineData("sub.localhost", false)]
    [InlineData("127.0.0.2", false)]
    [InlineData("[::1]:5080", false)]
    [InlineData("localhost.", false)]
    [InlineData("localhost:0", false)]
    [InlineData("localhost:99999", false)]
    [InlineData("user@localhost", false)]
    [InlineData("", false)]
    public void Host_header_validator_accepts_only_localhost_or_loopback_ipv4(string hostHeader, bool expectedAllowed)
    {
        HostHeaderFilterMiddleware.IsAllowedHostHeader(hostHeader).ShouldBe(expectedAllowed);
    }

    [Theory]
    [InlineData("evil.com")]
    [InlineData("localhost.evil.com:5080")]
    [InlineData("127.0.0.2:5080")]
    [InlineData("[::1]:5080")]
    public async Task Wrong_host_header_gets_400_problem_json_and_api_still_gets_no_store(string badHost)
    {
        var sink = new CapturingLogSink();
        await using var harness = await StartHostAsync(sink);

        using var apiRequest = new HttpRequestMessage(HttpMethod.Get, "/api/health/live");
        apiRequest.Headers.Host = badHost;

        using var apiResponse = await harness.Client.SendAsync(apiRequest);
        apiResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        AssertHasNoStore(apiResponse);

        using var problem = await ReadAndAssertProblemJsonAsync(apiResponse, 400, "invalid_host");

        using var pageRequest = new HttpRequestMessage(HttpMethod.Get, "/");
        pageRequest.Headers.Host = badHost;
        using var pageResponse = await harness.Client.SendAsync(pageRequest);
        pageResponse.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var pageProblem = await ReadAndAssertProblemJsonAsync(pageResponse, 400, "invalid_host");

        sink.Entries.ShouldContain(e => e.EventCode == LogEvents.HttpHostRejected);
        LogScan.AssertClean(sink, [badHost]);
    }

    [Fact]
    public async Task Localhost_host_header_is_accepted()
    {
        var sink = new CapturingLogSink();
        await using var harness = await StartHostAsync(sink);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health/live");
        request.Headers.Host = $"localhost:{harness.Address.Port}";

        using var response = await harness.Client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertHasNoStore(response);

        LogScan.AssertClean(sink);
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/api/does-not-exist")]
    [InlineData("/api/accounts/999/unknown")]
    public async Task Unknown_api_paths_return_404_problem_json_with_no_store(string path)
    {
        var sink = new CapturingLogSink();
        await using var harness = await StartHostAsync(sink);

        using var response = await harness.Client.GetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        AssertHasNoStore(response);
        using var _ = await ReadAndAssertProblemJsonAsync(response, 404, "not_found");

        LogScan.AssertClean(sink);
    }

    [Fact]
    public async Task Wrong_method_on_api_endpoint_returns_405_problem_json_with_no_store()
    {
        var sink = new CapturingLogSink();
        await using var harness = await StartHostAsync(sink);

        using var response = await harness.Client.PostAsync("/api/health/live", content: null);
        response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        AssertHasNoStore(response);
        using var _ = await ReadAndAssertProblemJsonAsync(response, 405, "method_not_allowed");

        LogScan.AssertClean(sink);
    }

    [Fact]
    public async Task Unhandled_api_exception_returns_500_problem_json_with_no_store_and_logs_no_pii()
    {
        var sink = new CapturingLogSink();
        const string secretMessageLeak = "alice.leak@okaxis";

        await using var harness = await StartHostAsync(
            sink,
            configureEndpoints: endpoints =>
            {
                endpoints.MapGet("/api/test-boom", () =>
                {
                    throw new InvalidOperationException(secretMessageLeak);
                });
            });

        using var response = await harness.Client.GetAsync("/api/test-boom");
        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        AssertHasNoStore(response);

        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain(secretMessageLeak);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

        using var doc = JsonDocument.Parse(body);
        AssertProblemShape(doc.RootElement, 500, "internal_error");

        sink.Entries.ShouldContain(e => e.EventCode == LogEvents.HttpUnhandledError);
        LogScan.AssertClean(sink, [secretMessageLeak]);
    }

    [Fact]
    public async Task Static_files_from_wwwroot_and_spa_fallback_work_without_catching_api_paths()
    {
        var wwwroot = Path.Combine(_tempRoot, "wwwroot");
        Directory.CreateDirectory(Path.Combine(wwwroot, "assets"));
        await File.WriteAllTextAsync(
            Path.Combine(wwwroot, "index.html"),
            "<!doctype html><html><body>TrueTally SPA</body></html>");
        await File.WriteAllTextAsync(
            Path.Combine(wwwroot, "assets", "app.js"),
            "console.log('truetally');");

        var sink = new CapturingLogSink();
        await using var harness = await StartHostAsync(sink, webRootPath: wwwroot);

        using var rootResponse = await harness.Client.GetAsync("/");
        rootResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        rootResponse.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
        (await rootResponse.Content.ReadAsStringAsync()).ShouldContain("TrueTally SPA");
        AssertDoesNotHaveNoStore(rootResponse);

        using var assetResponse = await harness.Client.GetAsync("/assets/app.js");
        assetResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await assetResponse.Content.ReadAsStringAsync()).ShouldContain("truetally");

        using var spaRouteResponse = await harness.Client.GetAsync("/accounts/42");
        spaRouteResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        spaRouteResponse.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
        (await spaRouteResponse.Content.ReadAsStringAsync()).ShouldContain("TrueTally SPA");

        using var missingAssetResponse = await harness.Client.GetAsync("/assets/missing.js");
        missingAssetResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using var unknownApiResponse = await harness.Client.GetAsync("/api/not-found-here");
        unknownApiResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        AssertHasNoStore(unknownApiResponse);
        using var _ = await ReadAndAssertProblemJsonAsync(unknownApiResponse, 404, "not_found");

        LogScan.AssertClean(sink);
    }

    [Fact]
    public async Task Missing_wwwroot_does_not_fail_api_or_root_requests()
    {
        var sink = new CapturingLogSink();
        var nonexistentWwwRoot = Path.Combine(_tempRoot, "no_wwwroot");
        await using var harness = await StartHostAsync(sink, webRootPath: nonexistentWwwRoot);

        using var liveResponse = await harness.Client.GetAsync("/api/health/live");
        liveResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var rootResponse = await harness.Client.GetAsync("/");
        rootResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        LogScan.AssertClean(sink);
    }

    [Fact]
    public async Task Task_mode_unknown_exits_non_zero_without_starting_kestrel()
    {
        var sink = new CapturingLogSink();
        var options = new TrueTallyHostOptions
        {
            AdditionalLogSink = sink,
            EnvironmentName = Environments.Development,
            PortOverride = 65535,
        };

        var exitCode = await TrueTallyApiHost.RunAsync(
            ["--task", "unknown", $"--TrueTally:LogDirectory={_logDir}"],
            options);

        exitCode.ShouldNotBe(0);
        sink.Entries.ShouldContain(e => e.EventCode == LogEvents.HostTaskFailed);
        sink.Entries.ShouldNotContain(e => e.EventCode == LogEvents.HostStarted);
        LogScan.AssertClean(sink);
    }

    [Fact]
    public async Task Task_mode_missing_task_name_exits_non_zero()
    {
        var sink = new CapturingLogSink();
        var options = new TrueTallyHostOptions
        {
            AdditionalLogSink = sink,
            EnvironmentName = Environments.Development,
        };

        var exitCode = await TrueTallyApiHost.RunAsync(
            ["--task", $"--TrueTally:LogDirectory={_logDir}"],
            options);

        exitCode.ShouldNotBe(0);
        sink.Entries.ShouldContain(e => e.EventCode == LogEvents.HostTaskFailed);
        LogScan.AssertClean(sink);
    }

    [Fact]
    public async Task Task_mode_runs_registered_task_with_args_and_exits_zero_without_starting_kestrel()
    {
        var sink = new CapturingLogSink();
        var probeTask = new RecordingTask("sample-task");
        var options = new TrueTallyHostOptions
        {
            AdditionalLogSink = sink,
            EnvironmentName = Environments.Development,
            ConfigureServices = (services, _) => services.AddSingleton<ITrueTallyTask>(probeTask),
        };

        var exitCode = await TrueTallyApiHost.RunAsync(
            ["--task", "sample-task", "--out", "sample.json", $"--TrueTally:LogDirectory={_logDir}"],
            options);

        exitCode.ShouldBe(0);
        probeTask.Executed.ShouldBeTrue();
        probeTask.ReceivedArgs.ShouldBe(["--out", "sample.json"]);
        sink.Entries.ShouldContain(e => e.EventCode == LogEvents.HostTaskStarted);
        sink.Entries.ShouldContain(e => e.EventCode == LogEvents.HostTaskCompleted);
        sink.Entries.ShouldNotContain(e => e.EventCode == LogEvents.HostStarted);
        LogScan.AssertClean(sink);
    }

    [Fact]
    public async Task Cli_process_with_task_unknown_exits_non_zero()
    {
        var apiAssemblyPath = LocateBuiltApiAssemblyPath();
        File.Exists(apiAssemblyPath).ShouldBeTrue();

        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(apiAssemblyPath);
        startInfo.ArgumentList.Add("--task");
        startInfo.ArgumentList.Add("unknown");
        startInfo.ArgumentList.Add($"--TrueTally:LogDirectory={_logDir}");
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = Environments.Development;

        using var process = Process.Start(startInfo);
        process.ShouldNotBeNull();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await process.WaitForExitAsync(cts.Token);

        process.ExitCode.ShouldNotBe(0);

        var logFiles = Directory.GetFiles(_logDir, "truetally-*.jsonl");
        logFiles.Length.ShouldBeGreaterThan(0);
        var lines = await File.ReadAllLinesAsync(logFiles[0], cts.Token);
        LogScan.AssertClean(lines);
    }

    private async Task<TestHostHarness> StartHostAsync(
        CapturingLogSink sink,
        string? webRootPath = null,
        Action<Microsoft.AspNetCore.Routing.IEndpointRouteBuilder>? configureEndpoints = null)
    {
        var options = new TrueTallyHostOptions
        {
            AdditionalLogSink = sink,
            PortOverride = 0,
            EnvironmentName = Environments.Development,
            ContentRootPath = _tempRoot,
            WebRootPathOverride = webRootPath,
            ConfigureAdditionalEndpoints = configureEndpoints,
        };

        var app = TrueTallyApiHost.BuildWebApplication(
            [$"--TrueTally:LogDirectory={_logDir}"],
            options);

        await app.StartAsync();

        var addresses = app.Services.GetRequiredService<IServer>()
            .Features
            .Get<IServerAddressesFeature>()?
            .Addresses;

        addresses.ShouldNotBeNull();
        addresses.Count.ShouldBe(1);

        var address = new Uri(addresses.Single(), UriKind.Absolute);
        var client = new HttpClient { BaseAddress = address };
        return new TestHostHarness(app, client, address);
    }

    private static string LocateBuiltApiAssemblyPath()
    {
        var tfmDir = new DirectoryInfo(Path.GetDirectoryName(typeof(ApiHostBasicsTests).Assembly.Location)!);
        var configName = tfmDir.Parent!.Name;
        var apiProjectDir = LocateApiProjectDirectory();
        return Path.Combine(apiProjectDir, "bin", configName, tfmDir.Name, "TrueTally.Api.dll");
    }

    private static string LocateApiProjectDirectory()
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

    private static void AssertHasNoStore(HttpResponseMessage response)
    {
        response.Headers.CacheControl.ShouldNotBeNull();
        response.Headers.CacheControl.NoStore.ShouldBeTrue();
    }

    private static void AssertDoesNotHaveNoStore(HttpResponseMessage response)
    {
        if (response.Headers.CacheControl is { } cacheControl)
        {
            cacheControl.NoStore.ShouldBeFalse();
        }
    }

    private static async Task<JsonDocument> ReadAndAssertProblemJsonAsync(
        HttpResponseMessage response,
        int expectedStatus,
        string expectedCode)
    {
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var body = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(body);
        AssertProblemShape(doc.RootElement, expectedStatus, expectedCode);
        return doc;
    }

    private static void AssertProblemShape(JsonElement root, int expectedStatus, string expectedCode)
    {
        root.ValueKind.ShouldBe(JsonValueKind.Object);

        string[] allowedProblemKeys =
        [
            "type", "title", "status", "detail", "code", "check", "location", "expected", "found", "errors"
        ];

        var keys = root.EnumerateObject().Select(static p => p.Name).ToArray();
        foreach (var key in keys)
        {
            allowedProblemKeys.ShouldContain(key);
        }

        root.GetProperty("type").GetString().ShouldNotBeNullOrWhiteSpace();
        root.GetProperty("title").GetString().ShouldNotBeNullOrWhiteSpace();
        root.GetProperty("status").GetInt32().ShouldBe(expectedStatus);
        root.GetProperty("code").GetString().ShouldBe(expectedCode);
    }

    private sealed class TestHostHarness(WebApplication app, HttpClient client, Uri address) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public Uri Address { get; } = address;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class RecordingTask(string name) : ITrueTallyTask
    {
        public string Name { get; } = name;

        public bool Executed { get; private set; }

        public string[] ReceivedArgs { get; private set; } = [];

        public Task<int> ExecuteAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
        {
            Executed = true;
            ReceivedArgs = [.. args];
            return Task.FromResult(0);
        }
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;

        public string ApplicationName { get; set; } = "TrueTally.Api";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
