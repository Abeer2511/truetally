using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting.WindowsServices;
using Serilog;
using TrueTally.Api.Auth;
using TrueTally.Api.Backups;
using TrueTally.Api.Documents;
using TrueTally.Api.Endpoints;
using TrueTally.Api.Http;
using TrueTally.Api.Ledger;
using TrueTally.Api.Logging;
using TrueTally.Api.Tasks;
using TrueTally.Core;
using TrueTally.Data;
using TrueTally.Data.Backups;
using TrueTally.Data.Jobs;
using TrueTally.Jobs;
using TrueTally.Llm;
using TrueTally.Security;

namespace TrueTally.Api.Hosting;

public sealed record LivenessResponse(
    [property: JsonPropertyName("status")] string Status);

public static class TrueTallyApiHost
{
    public const int DevelopmentDefaultPort = 5080;
    public const int ProductionDefaultPort = 7410;
    public const string SpaContentSecurityPolicy =
        "default-src 'self'; connect-src 'self'; img-src 'self' data:; font-src 'self'; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

    public static async Task<int> RunAsync(
        string[] args,
        TrueTallyHostOptions? hostOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);

        var parsedTask = TaskCommandParser.Parse(args);
        if (parsedTask.IsTaskMode)
        {
            return await RunTaskModeAsync(parsedTask, hostOptions, cancellationToken).ConfigureAwait(false);
        }

        await using var app = BuildWebApplication(args, hostOptions);
        await app.RunAsync(cancellationToken).ConfigureAwait(false);
        return 0;
    }

    public static WebApplication BuildWebApplication(
        string[] args,
        TrueTallyHostOptions? hostOptions = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        var contentRoot = ResolveWebContentRoot(hostOptions?.ContentRootPath, args);

        var webOptions = new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(TrueTallyApiHost).Assembly.GetName().Name,
            EnvironmentName = hostOptions?.EnvironmentName,
            ContentRootPath = contentRoot,
            WebRootPath = hostOptions?.WebRootPathOverride,
        };

        var builder = WebApplication.CreateBuilder(webOptions);
        builder.Host.UseWindowsService(static options =>
        {
            options.ServiceName = "TrueTally";
        });

        var logDirectory = TrueTallyLogging.ResolveLogDirectory(builder.Configuration);
        var serilogLogger = TrueTallyLogging.CreateLogger(logDirectory, hostOptions?.AdditionalLogSink);
        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(serilogLogger, dispose: true);
        builder.Services.AddSingleton<Serilog.ILogger>(serilogLogger);

        var port = ResolvePort(builder.Configuration, builder.Environment, hostOptions?.PortOverride);
        builder.WebHost.UseUrls($"http://{IPAddress.Loopback}:{port}");
        builder.WebHost.ConfigureKestrel(static kestrel =>
        {
            kestrel.AddServerHeader = false;
        });

        RegisterCommonServices(builder.Services, builder.Configuration, builder.Environment, hostOptions);
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IProblemDetailsWriter, TrueTallyProblemDetailsWriter>());
        builder.Services.AddProblemDetails();

        hostOptions?.ConfigureServices?.Invoke(builder.Services, builder.Configuration);

        var app = builder.Build();
        _ = app.Services.GetRequiredService<DataKeyStore>().GetOrCreateDataKey();
        ConfigureLifetimeLogging(app);
        ConfigurePipeline(app, hostOptions);

        return app;
    }

    public static int ResolvePort(
        IConfiguration configuration,
        IHostEnvironment environment,
        int? portOverride = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (portOverride is int forcedPort)
        {
            if (forcedPort is < 0 or > 65535)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(portOverride),
                    forcedPort,
                    "Port must be between 0 and 65535.");
            }

            return forcedPort;
        }

        var configured = configuration["TrueTally:Port"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (!int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                || parsed is < 0 or > 65535)
            {
                throw new InvalidOperationException(
                    "Configuration value 'TrueTally:Port' must be an integer between 0 and 65535.");
            }

            return parsed;
        }

        return environment.IsDevelopment() ? DevelopmentDefaultPort : ProductionDefaultPort;
    }

    private static void RegisterCommonServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        TrueTallyHostOptions? hostOptions)
    {
        services.TryAddSingleton(hostOptions?.TimeProvider ?? TimeProvider.System);
        services.TryAddSingleton(hostOptions?.ConsolePrompt ?? new SystemConsolePrompt());
        services.TryAddSingleton<IKeyProtector>(_ => hostOptions?.KeyProtector ?? CreateDefaultKeyProtector());

        var keysDirectory = TrueTallyPaths.ResolveKeysDirectory(configuration);
        services.TryAddSingleton(sp => new UnlockPassphraseStore(
            keysDirectory,
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(sp => new DataKeyStore(
            keysDirectory,
            sp.GetRequiredService<IKeyProtector>(),
            sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(sp => new OpenAiKeyStore(
            keysDirectory,
            sp.GetRequiredService<IKeyProtector>()));

        var connectionString = configuration.GetConnectionString("Default");
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            if (environment.IsDevelopment()
                || string.Equals(environment.EnvironmentName, "Test", StringComparison.OrdinalIgnoreCase))
            {
                LocalDbGuard.EnsureLocalDb(connectionString);
            }

            services.AddDbContextFactory<TrueTallyDbContext>(options =>
                options.UseSqlServer(connectionString));
            services.AddScoped(static sp =>
                sp.GetRequiredService<IDbContextFactory<TrueTallyDbContext>>().CreateDbContext());
            services.TryAddSingleton<IJobStore, EfJobStore>();
            services.TryAddSingleton<ISqlBackupOperations, SqlBackupOperations>();
            services.TryAddSingleton<BackupService>();
            services.TryAddSingleton<LlmGateway>();
            services.TryAddSingleton<ILlmGateway>(static sp => sp.GetRequiredService<LlmGateway>());
            services.TryAddSingleton<ICasparserRunner, CasparserRunner>();
            services.TryAddSingleton<DocumentImportService>();
            services.TryAddSingleton<ExtractionReviewService>();
            services.TryAddSingleton<LineLabelService>();
            services.TryAddSingleton<CounterpartyService>();
            services.TryAddSingleton<UnknownPayeesService>();
            services.TryAddSingleton<TransferMatchingService>();
            services.TryAddSingleton<ImportSessionService>();
            services.TryAddSingleton<MonthCoverageService>();
            services.TryAddSingleton<SpendingAnalyticsService>();
            services.TryAddSingleton<SchemaGuardService>();
            services.TryAddSingleton<ISchemaReadiness>(static sp => sp.GetRequiredService<SchemaGuardService>());
            services.AddHostedService<SchemaGuardStartupHostedService>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IJobHandler, BackupJobHandler>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IJobHandler, ParseDocumentJobHandler>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IJobHandler, LlmExtractJobHandler>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IJobHandler, CasParseJobHandler>());
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IJobHandler, RederiveJobHandler>());
            services.TryAddSingleton<JobRunner>();
            services.TryAddSingleton<BackupScheduler>();
            if (hostOptions?.RunBackgroundWorkers ?? true)
            {
                services.AddHostedService(static sp => sp.GetRequiredService<JobRunner>());
                services.AddHostedService(static sp => sp.GetRequiredService<BackupScheduler>());
            }
        }
        else
        {
            services.TryAddSingleton<SchemaGuardService>();
            services.TryAddSingleton<ISchemaReadiness>(static sp => sp.GetRequiredService<SchemaGuardService>());
        }

        services.TryAddSingleton<DatabaseIdleTimeoutProvider>();
        services.TryAddSingleton<IIdleTimeoutProvider>(static sp =>
            sp.GetRequiredService<DatabaseIdleTimeoutProvider>());
        services.TryAddSingleton<SessionService>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITrueTallyTask, SetPassphraseTask>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITrueTallyTask, SetOpenAiKeyTask>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITrueTallyTask, CreateRecoveryKeyTask>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITrueTallyTask, RecoverKeyTask>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITrueTallyTask, RestoreTestTask>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITrueTallyTask, DecryptBackupTask>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITrueTallyTask, SeedDevTask>());
    }

    private static IKeyProtector CreateDefaultKeyProtector() =>
        OperatingSystem.IsWindows()
            ? new DpapiKeyProtector()
            : throw new PlatformNotSupportedException("Default DPAPI key protector requires Windows.");

    private static async Task<int> RunTaskModeAsync(
        ParsedTaskCommand parsedTask,
        TrueTallyHostOptions? hostOptions,
        CancellationToken cancellationToken)
    {
        var contentRoot = ResolveTaskContentRoot(hostOptions?.ContentRootPath, parsedTask.HostArguments);
        var environmentName = ResolveTaskEnvironmentName(hostOptions?.EnvironmentName, parsedTask.HostArguments);

        var settings = new HostApplicationBuilderSettings
        {
            Args = parsedTask.HostArguments,
            ApplicationName = typeof(TrueTallyApiHost).Assembly.GetName().Name,
            EnvironmentName = environmentName,
            ContentRootPath = contentRoot,
        };

        var builder = Host.CreateApplicationBuilder(settings);
        var logDirectory = TrueTallyLogging.ResolveLogDirectory(builder.Configuration);
        var serilogLogger = TrueTallyLogging.CreateLogger(logDirectory, hostOptions?.AdditionalLogSink);

        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(serilogLogger, dispose: true);
        builder.Services.AddSingleton<Serilog.ILogger>(serilogLogger);

        try
        {
            RegisterCommonServices(builder.Services, builder.Configuration, builder.Environment, hostOptions);
            hostOptions?.ConfigureServices?.Invoke(builder.Services, builder.Configuration);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            serilogLogger.Error(
                "Event {EventCode} task {TaskName} error {ErrorType}",
                LogEvents.HostTaskFailed,
                parsedTask.TaskName ?? "unknown",
                ex.GetType().Name);
            await Console.Error.WriteLineAsync($"Task host configuration failed ({ex.GetType().Name}).")
                .ConfigureAwait(false);
            serilogLogger.Dispose();
            return 1;
        }

        using var host = builder.Build();
        var logger = host.Services.GetRequiredService<Serilog.ILogger>();

        if (!parsedTask.IsValid || string.IsNullOrWhiteSpace(parsedTask.TaskName))
        {
            logger.Warning("Event {EventCode} reason {Reason}", LogEvents.HostTaskFailed, "missing_task_name");
            await Console.Error.WriteLineAsync("Missing or invalid --task name.").ConfigureAwait(false);
            return 1;
        }

        var tasks = host.Services.GetServices<ITrueTallyTask>();
        var task = tasks.FirstOrDefault(
            t => t.Name.Equals(parsedTask.TaskName, StringComparison.OrdinalIgnoreCase));

        if (task is null)
        {
            logger.Warning("Event {EventCode} reason {Reason}", LogEvents.HostTaskFailed, "unknown_task");
            await Console.Error.WriteLineAsync("Unknown task.").ConfigureAwait(false);
            return 1;
        }

        logger.Information("Event {EventCode} task {TaskName}", LogEvents.HostTaskStarted, task.Name);

        try
        {
            var exitCode = await task.ExecuteAsync(parsedTask.TaskArguments, cancellationToken).ConfigureAwait(false);
            if (exitCode == 0)
            {
                logger.Information(
                    "Event {EventCode} task {TaskName} exitCode {ExitCode}",
                    LogEvents.HostTaskCompleted,
                    task.Name,
                    exitCode);
            }
            else
            {
                logger.Warning(
                    "Event {EventCode} task {TaskName} exitCode {ExitCode}",
                    LogEvents.HostTaskFailed,
                    task.Name,
                    exitCode);
            }

            return exitCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.Warning("Event {EventCode} task {TaskName} reason {Reason}", LogEvents.HostTaskFailed, task.Name, "cancelled");
            return 1;
        }
        catch (Exception ex)
        {
            logger.Error(
                "Event {EventCode} task {TaskName} error {ErrorType}",
                LogEvents.HostTaskFailed,
                task.Name,
                ex.GetType().Name);
            await Console.Error.WriteLineAsync($"Task '{task.Name}' failed ({ex.GetType().Name}).").ConfigureAwait(false);
            return 1;
        }
    }

    private static void ConfigureLifetimeLogging(WebApplication app)
    {
        var logger = app.Services.GetRequiredService<Serilog.ILogger>();
        var environmentName = app.Environment.EnvironmentName;

        app.Lifetime.ApplicationStarted.Register(() =>
            logger.Information("Event {EventCode} environment {Environment}", LogEvents.HostStarted, environmentName));

        app.Lifetime.ApplicationStopped.Register(() =>
            logger.Information("Event {EventCode}", LogEvents.HostStopped));
    }

    private static void ConfigurePipeline(WebApplication app, TrueTallyHostOptions? hostOptions)
    {
        // Guarantee Cache-Control: no-store on every /api response, including early 400/401/500 errors.
        app.UseMiddleware<ApiNoStoreMiddleware>();

        // Capture unhandled exceptions without logging raw exception messages or stack data (D-063).
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var logger = context.RequestServices.GetRequiredService<Serilog.ILogger>();
                logger.Error("Event {EventCode} error {ErrorType}", LogEvents.HttpUnhandledError, ex.GetType().Name);

                if (context.Response.HasStarted)
                {
                    return;
                }

                context.Response.Clear();
                if (IsApiPath(context.Request.Path))
                {
                    context.Response.Headers.CacheControl = "no-store";
                    await TrueTallyProblem.WriteAsync(
                        context,
                        StatusCodes.Status500InternalServerError,
                        code: "internal_error",
                        title: "Something went wrong",
                        detail: ApiMessages.DefaultStatusDetail(StatusCodes.Status500InternalServerError),
                        cancellationToken: context.RequestAborted).ConfigureAwait(false);
                }
                else
                {
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                }
            }
        });

        app.UseMiddleware<HostHeaderFilterMiddleware>();
        app.UseMiddleware<SessionUnlockMiddleware>();
        app.UseMiddleware<SchemaGuardMiddleware>();

        app.UseStatusCodePages(async (StatusCodeContext statusContext) =>
        {
            var httpContext = statusContext.HttpContext;
            if (!IsApiPath(httpContext.Request.Path) || httpContext.Response.HasStarted)
            {
                return;
            }

            var status = httpContext.Response.StatusCode;
            if (status >= 400)
            {
                await TrueTallyProblem.WriteAsync(
                    httpContext,
                    status,
                    code: TrueTallyProblem.CodeForStatus(status),
                    detail: ApiMessages.DefaultStatusDetail(status),
                    cancellationToken: httpContext.RequestAborted).ConfigureAwait(false);
            }
        });

        app.UseWhen(
            static context => !IsApiPath(context.Request.Path),
            static spaBranch =>
            {
                spaBranch.Use(static (context, next) =>
                {
                    ApplySpaSecurityHeaders(context.Response.Headers);
                    context.Response.OnStarting(static state =>
                    {
                        ApplySpaSecurityHeaders(((HttpContext)state).Response.Headers);
                        return Task.CompletedTask;
                    }, context);
                    return next(context);
                });
                spaBranch.UseDefaultFiles();
                spaBranch.UseStaticFiles(new StaticFileOptions
                {
                    OnPrepareResponse = static ctx =>
                    {
                        if (ctx.File.Name.Equals("index.html", StringComparison.OrdinalIgnoreCase))
                        {
                            ctx.Context.Response.Headers.CacheControl = "no-cache";
                        }
                    },
                });
                spaBranch.Use(async (context, next) =>
                {
                    await next(context).ConfigureAwait(false);

                    if (!context.Response.HasStarted
                        && context.Response.StatusCode == StatusCodes.Status404NotFound
                        && context.GetEndpoint() is null
                        && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                        && !Path.HasExtension(context.Request.Path.Value))
                    {
                        var env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
                        var indexFile = env.WebRootFileProvider.GetFileInfo("index.html");
                        if (indexFile.Exists)
                        {
                            context.Response.StatusCode = StatusCodes.Status200OK;
                            context.Response.ContentType = "text/html; charset=utf-8";
                            context.Response.Headers.CacheControl = "no-cache";
                            context.Response.ContentLength = indexFile.Length;
                            if (HttpMethods.IsGet(context.Request.Method))
                            {
                                await using var stream = indexFile.CreateReadStream();
                                await stream.CopyToAsync(context.Response.Body, context.RequestAborted).ConfigureAwait(false);
                            }
                        }
                    }
                });
            });

        app.MapSessionEndpoints();
        app.MapGet("/api/health/live", static () => Results.Ok(new LivenessResponse("ok")));

        if (app.Services.GetService<IDbContextFactory<TrueTallyDbContext>>() is not null)
        {
            app.MapHealthEndpoints();
            app.MapDiagnosticsEndpoints();
            app.MapSettingsEndpoints();
            app.MapAccountEndpoints();
            app.MapCategoryEndpoints();
            app.MapDocumentEndpoints();
            app.MapLineEndpoints();
            app.MapCounterpartyEndpoints();
            app.MapTransferEndpoints();
            app.MapMonthEndpoints();
            app.MapEntryEndpoints();
            app.MapAnalyticsEndpoints();
            app.MapJobEndpoints();
            app.MapBackupEndpoints();
            app.MapLlmEndpoints();
            app.MapKbChatEndpoints();
            app.MapExtractionReviewEndpoints();
            app.MapPortfolioManualEndpoints();
            app.MapInvestmentEndpoints();
            app.MapNetWorthEndpoints();
        }

        hostOptions?.ConfigureAdditionalEndpoints?.Invoke(app);
    }

    private static void ApplySpaSecurityHeaders(IHeaderDictionary headers)
    {
        headers.ContentSecurityPolicy = SpaContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
    }

    private static bool IsApiPath(PathString path) =>
        path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);

    public static string? ResolveWebContentRoot(string? explicitContentRoot, IReadOnlyList<string> args)
    {
        if (!string.IsNullOrWhiteSpace(explicitContentRoot))
        {
            return explicitContentRoot;
        }

        if (HasHostFlag(args, "--contentRoot"))
        {
            return null;
        }

        if (WindowsServiceHelpers.IsWindowsService())
        {
            return AppContext.BaseDirectory;
        }

        if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json"))
            && File.Exists(Path.Combine(AppContext.BaseDirectory, "appsettings.json")))
        {
            return AppContext.BaseDirectory;
        }

        return null;
    }

    public static string? ResolveTaskContentRoot(string? explicitContentRoot, IReadOnlyList<string> hostArguments)
    {
        if (!string.IsNullOrWhiteSpace(explicitContentRoot))
        {
            return explicitContentRoot;
        }

        return HasHostFlag(hostArguments, "--contentRoot")
            ? null
            : AppContext.BaseDirectory;
    }

    public static string? ResolveTaskEnvironmentName(string? explicitEnvironmentName, IReadOnlyList<string> hostArguments)
    {
        if (!string.IsNullOrWhiteSpace(explicitEnvironmentName))
        {
            return explicitEnvironmentName;
        }

        if (HasHostFlag(hostArguments, "--environment"))
        {
            return null;
        }

        var dotnetEnv = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        if (!string.IsNullOrWhiteSpace(dotnetEnv))
        {
            return dotnetEnv;
        }

        var aspNetEnv = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        if (!string.IsNullOrWhiteSpace(aspNetEnv))
        {
            return aspNetEnv;
        }

        return Environments.Production;
    }

    private static bool HasHostFlag(IReadOnlyList<string> args, string flagName)
    {
        var prefix = flagName + "=";
        foreach (var arg in args)
        {
            if (arg.Equals(flagName, StringComparison.OrdinalIgnoreCase)
                || arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
