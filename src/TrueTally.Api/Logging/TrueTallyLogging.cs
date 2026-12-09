using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Compact;

namespace TrueTally.Api.Logging;

public static class TrueTallyLogging
{
    public const int RetainedLogDays = 30;
    public const string DefaultLogFileName = "truetally-.jsonl";

    public static ITextFormatter CreateCompactFormatter() => new TrueTallyCompactJsonFormatter();

    public static string ResolveLogDirectory(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var configured = configuration["TrueTally:LogDirectory"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return Path.Combine(AppContext.BaseDirectory, "logs");
    }

    public static LoggerConfiguration Configure(
        LoggerConfiguration configuration,
        string logDirectory,
        ILogEventSink? additionalSink = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(logDirectory))
        {
            throw new ArgumentException("Log directory cannot be empty.", nameof(logDirectory));
        }

        Directory.CreateDirectory(logDirectory);
        var logFilePath = Path.Combine(logDirectory, DefaultLogFileName);

        // File sink only with CompactJsonFormatter (D-022): no console sink in the service.
        configuration
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .WriteTo.File(
                formatter: CreateCompactFormatter(),
                path: logFilePath,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: RetainedLogDays,
                shared: true);

        if (additionalSink is not null)
        {
            configuration.WriteTo.Sink(additionalSink);
        }

        return configuration;
    }

    public static Logger CreateLogger(
        string logDirectory,
        ILogEventSink? additionalSink = null) =>
        Configure(new LoggerConfiguration(), logDirectory, additionalSink).CreateLogger();

    private sealed class TrueTallyCompactJsonFormatter : ITextFormatter
    {
        private readonly CompactJsonFormatter _inner = new();

        public void Format(LogEvent logEvent, TextWriter output)
        {
            ArgumentNullException.ThrowIfNull(logEvent);
            ArgumentNullException.ThrowIfNull(output);

            if (logEvent.TraceId is null && logEvent.SpanId is null)
            {
                _inner.Format(logEvent, output);
                return;
            }

            // Omit W3C TraceId/SpanId (@tr/@sp) from single-host logs so random 16-hex SpanIds
            // cannot emit all-decimal strings matching card/account patterns in diagnostic scans.
            var props = logEvent.Properties.Select(static kv => new LogEventProperty(kv.Key, kv.Value));
            var sanitized = new LogEvent(
                logEvent.Timestamp,
                logEvent.Level,
                logEvent.Exception,
                logEvent.MessageTemplate,
                props);
            _inner.Format(sanitized, output);
        }
    }
}
