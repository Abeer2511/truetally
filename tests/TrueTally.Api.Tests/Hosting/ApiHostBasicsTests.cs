using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Shouldly;
using TrueTally.Api.Hosting;
using TrueTally.Api.Http;
using TrueTally.Api.Tests.Logging;
using TrueTally.Api.Tests.TestSupport;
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
        var apiProjectDir = ApiTestHostHarness.LocateApiProjectDirectory();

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
        await using var harness = await ApiTestHostHarness.StartAsync();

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

        LogScan.AssertClean(harness.LogSink);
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
        await using var harness = await ApiTestHostHarness.StartAsync();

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

        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.HttpHostRejected);
        LogScan.AssertClean(harness.LogSink, [badHost]);
    }

    [Fact]
    public async Task Localhost_host_header_is_accepted()
    {
        await using var harness = await ApiTestHostHarness.StartAsync();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health/live");
        request.Headers.Host = $"localhost:{harness.Address.Port}";

        using var response = await harness.Client.SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AssertHasNoStore(response);

        LogScan.AssertClean(harness.LogSink);
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/api/does-not-exist")]
    [InlineData("/api/accounts/999/unknown")]
    public async Task Unknown_api_paths_return_404_problem_json_with_no_store_when_unlocked(string path)
    {
        await using var harness = await ApiTestHostHarness.StartAsync();
        await harness.UnlockAsync();

        using var response = await harness.Client.GetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        AssertHasNoStore(response);
        using var _ = await ReadAndAssertProblemJsonAsync(response, 404, "not_found");

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Wrong_method_on_api_endpoint_returns_405_problem_json_with_no_store()
    {
        await using var harness = await ApiTestHostHarness.StartAsync();

        using var response = await harness.Client.PostAsync("/api/health/live", content: null);
        response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        AssertHasNoStore(response);
        using var _ = await ReadAndAssertProblemJsonAsync(response, 405, "method_not_allowed");

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Unhandled_api_exception_returns_500_problem_json_with_no_store_and_logs_no_pii()
    {
        const string secretMessageLeak = "alice.leak@okaxis";

        await using var harness = await ApiTestHostHarness.StartAsync(
            configureEndpoints: endpoints =>
            {
                endpoints.MapGet("/api/test-boom", () =>
                {
                    throw new InvalidOperationException(secretMessageLeak);
                });
            });
        await harness.UnlockAsync();

        using var response = await harness.Client.GetAsync("/api/test-boom");
        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        AssertHasNoStore(response);

        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain(secretMessageLeak);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

        using var doc = JsonDocument.Parse(body);
        AssertProblemShape(doc.RootElement, 500, "internal_error");

        harness.LogSink.Entries.ShouldContain(e => e.EventCode == LogEvents.HttpUnhandledError);
        LogScan.AssertClean(harness.LogSink, [secretMessageLeak]);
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

        await using var harness = await ApiTestHostHarness.StartAsync(webRootPath: wwwroot);

        using var rootResponse = await harness.Client.GetAsync("/");
        rootResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        rootResponse.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
        (await rootResponse.Content.ReadAsStringAsync()).ShouldContain("TrueTally SPA");
        AssertDoesNotHaveNoStore(rootResponse);
        rootResponse.Headers.CacheControl?.NoCache.ShouldBeTrue();

        using var assetResponse = await harness.Client.GetAsync("/assets/app.js");
        assetResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await assetResponse.Content.ReadAsStringAsync()).ShouldContain("truetally");
        (assetResponse.Headers.CacheControl?.NoCache ?? false).ShouldBeFalse();

        using var spaRouteResponse = await harness.Client.GetAsync("/accounts/42");
        spaRouteResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        spaRouteResponse.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
        (await spaRouteResponse.Content.ReadAsStringAsync()).ShouldContain("TrueTally SPA");
        AssertDoesNotHaveNoStore(spaRouteResponse);
        spaRouteResponse.Headers.CacheControl?.NoCache.ShouldBeTrue();

        using var missingAssetResponse = await harness.Client.GetAsync("/assets/missing.js");
        missingAssetResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await harness.UnlockAsync();
        using var unknownApiResponse = await harness.Client.GetAsync("/api/not-found-here");
        unknownApiResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        AssertHasNoStore(unknownApiResponse);
        using var _ = await ReadAndAssertProblemJsonAsync(unknownApiResponse, 404, "not_found");

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Missing_wwwroot_does_not_fail_api_or_root_requests()
    {
        var nonexistentWwwRoot = Path.Combine(_tempRoot, "no_wwwroot");
        await using var harness = await ApiTestHostHarness.StartAsync(webRootPath: nonexistentWwwRoot);

        using var liveResponse = await harness.Client.GetAsync("/api/health/live");
        liveResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var rootResponse = await harness.Client.GetAsync("/");
        rootResponse.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        LogScan.AssertClean(harness.LogSink);
    }

    [Fact]
    public async Task Spa_responses_carry_exact_csp_and_nosniff_while_api_responses_carry_no_store_without_csp()
    {
        const string expectedCsp =
            "default-src 'self'; connect-src 'self'; img-src 'self' data:; font-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

        var wwwroot = Path.Combine(_tempRoot, "csp_wwwroot");
        Directory.CreateDirectory(Path.Combine(wwwroot, "assets"));
        await File.WriteAllTextAsync(
            Path.Combine(wwwroot, "index.html"),
            "<!doctype html><html><body>TrueTally SPA</body></html>");
        await File.WriteAllTextAsync(
            Path.Combine(wwwroot, "assets", "app.js"),
            "console.log('truetally');");

        await using var harness = await ApiTestHostHarness.StartAsync(webRootPath: wwwroot);

        foreach (var nonApiPath in new[] { "/", "/assets/app.js", "/accounts/42", "/assets/missing.js" })
        {
            using var response = await harness.Client.GetAsync(nonApiPath);
            response.Headers.TryGetValues("Content-Security-Policy", out var cspValues).ShouldBeTrue();
            cspValues.ShouldBe([expectedCsp]);
            response.Headers.TryGetValues("X-Content-Type-Options", out var nosniffValues).ShouldBeTrue();
            nosniffValues.ShouldBe(["nosniff"]);
            AssertDoesNotHaveNoStore(response);
        }

        foreach (var apiPath in new[] { "/api/health/live", "/api/accounts" })
        {
            using var response = await harness.Client.GetAsync(apiPath);
            AssertHasNoStore(response);
            response.Headers.Contains("Content-Security-Policy").ShouldBeFalse();
        }

        LogScan.AssertClean(harness.LogSink);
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

    [Fact]
    public void Task_resolution_defaults_to_app_base_directory_and_production_when_unset()
    {
        TrueTallyApiHost.ResolveTaskContentRoot(null, []).ShouldBe(AppContext.BaseDirectory);
        TrueTallyApiHost.ResolveTaskContentRoot(null, ["--contentRoot", @"C:\Custom"]).ShouldBeNull();
        TrueTallyApiHost.ResolveTaskContentRoot(@"C:\Forced", []).ShouldBe(@"C:\Forced");

        var prevDotnet = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        var prevAsp = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        try
        {
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", null);
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", null);
            TrueTallyApiHost.ResolveTaskEnvironmentName(null, []).ShouldBe(Environments.Production);
            TrueTallyApiHost.ResolveTaskEnvironmentName(null, ["--environment", Environments.Staging]).ShouldBeNull();

            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", Environments.Development);
            TrueTallyApiHost.ResolveTaskEnvironmentName(null, []).ShouldBe(Environments.Development);
            TrueTallyApiHost.ResolveTaskEnvironmentName(Environments.Production, []).ShouldBe(Environments.Production);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", prevDotnet);
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", prevAsp);
        }
    }

    [Fact]
    public async Task Admin_task_launched_outside_app_folder_loads_production_config_and_data_directory()
    {
        var apiAssemblyPath = LocateBuiltApiAssemblyPath();
        var sourceAppDir = Path.GetDirectoryName(apiAssemblyPath)!;

        var fakeAppDir = Path.Combine(_tempRoot, "fake_app");
        var outsideCwd = Path.Combine(_tempRoot, "outside_cwd");
        var prodDataDir = Path.Combine(_tempRoot, "prod_data");
        var prodLogDir = Path.Combine(_tempRoot, "prod_logs");
        Directory.CreateDirectory(fakeAppDir);
        Directory.CreateDirectory(outsideCwd);

        foreach (var file in Directory.EnumerateFiles(sourceAppDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceAppDir, file);
            if (relative.StartsWith("dev-data" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("logs" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var targetPath = Path.Combine(fakeAppDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(file, targetPath, overwrite: true);
        }

        // Write Production config in the fake app directory (never pointing at C:\TrueTally).
        var prodConfigJson = JsonSerializer.Serialize(new
        {
            TrueTally = new
            {
                Port = 7410,
                DataDirectory = prodDataDir,
                LogDirectory = prodLogDir,
            },
        });
        await File.WriteAllTextAsync(Path.Combine(fakeAppDir, "appsettings.Production.json"), prodConfigJson);

        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = outsideCwd,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(Path.Combine(fakeAppDir, "TrueTally.Api.dll"));
        startInfo.ArgumentList.Add("--task");
        startInfo.ArgumentList.Add("set-passphrase");
        startInfo.Environment.Remove("ASPNETCORE_ENVIRONMENT");
        startInfo.Environment.Remove("DOTNET_ENVIRONMENT");

        using var process = Process.Start(startInfo);
        process.ShouldNotBeNull();

        await process.StandardInput.WriteLineAsync("amber river cedar mountain lamp");
        await process.StandardInput.WriteLineAsync("amber river cedar mountain lamp");
        process.StandardInput.Close();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await process.WaitForExitAsync(cts.Token);

        var stderr = await process.StandardError.ReadToEndAsync(cts.Token);
        process.ExitCode.ShouldBe(0, stderr);

        var expectedUnlockFile = Path.Combine(prodDataDir, "keys", "unlock.json");
        File.Exists(expectedUnlockFile).ShouldBeTrue();
        Directory.Exists(Path.Combine(outsideCwd, "dev-data")).ShouldBeFalse();
        Directory.Exists(Path.Combine(fakeAppDir, "dev-data")).ShouldBeFalse();

        var logFiles = Directory.GetFiles(prodLogDir, "truetally-*.jsonl");
        logFiles.Length.ShouldBeGreaterThan(0);
        var lines = await File.ReadAllLinesAsync(logFiles[0], cts.Token);
        LogScan.AssertClean(lines, ["amber river cedar mountain lamp"]);
    }

    [Fact]
    public async Task Logger_omits_all_decimal_activity_span_id_so_logs_remain_scan_clean()
    {
        var sink = new CapturingLogSink();
        var logDir = Path.Combine(_tempRoot, "span_test_logs");
        using var logger = TrueTally.Api.Logging.TrueTallyLogging.CreateLogger(logDir, sink);

        // 1) Deterministically feed a LogEvent carrying an all-decimal 16-digit ActivitySpanId.
        var traceId = ActivityTraceId.CreateFromString("01234567890123456789012345678901".AsSpan());
        var spanId = ActivitySpanId.CreateFromString("1234567890123456".AsSpan());
        var template = new Serilog.Parsing.MessageTemplateParser().Parse("Event {EventCode}");
        var syntheticEvent = new Serilog.Events.LogEvent(
            DateTimeOffset.UtcNow,
            Serilog.Events.LogEventLevel.Information,
            exception: null,
            template,
            [new Serilog.Events.LogEventProperty("EventCode", new Serilog.Events.ScalarValue(LogEvents.AuthUnlocked))],
            traceId,
            spanId);
        sink.Emit(syntheticEvent);

        // 2) Also log under a live W3C Activity.
        using var activity = new Activity("span-id-regression-test");
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.Start();
        logger.Information("Event {EventCode}", LogEvents.AuthUnlocked);
        logger.Dispose();

        sink.Entries.Count.ShouldBe(2);
        foreach (var entry in sink.Entries)
        {
            entry.JsonLine.ShouldNotContain("@sp");
            entry.JsonLine.ShouldNotContain("@tr");
        }

        LogScan.AssertClean(sink);

        var logFiles = Directory.GetFiles(logDir, "truetally-*.jsonl");
        logFiles.Length.ShouldBeGreaterThan(0);
        var lines = await File.ReadAllLinesAsync(logFiles[0]);
        foreach (var line in lines)
        {
            line.ShouldNotContain("@sp");
            line.ShouldNotContain("@tr");
        }

        LogScan.AssertClean(lines);
    }

    private static string LocateBuiltApiAssemblyPath()
    {
        var tfmDir = new DirectoryInfo(Path.GetDirectoryName(typeof(ApiHostBasicsTests).Assembly.Location)!);
        var configName = tfmDir.Parent!.Name;
        var apiProjectDir = ApiTestHostHarness.LocateApiProjectDirectory();
        return Path.Combine(apiProjectDir, "bin", configName, tfmDir.Name, "TrueTally.Api.dll");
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
