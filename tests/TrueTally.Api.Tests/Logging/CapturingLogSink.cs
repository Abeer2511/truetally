using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting;
using TrueTally.Api.Logging;

namespace TrueTally.Api.Tests.Logging;

public sealed record CapturedLogEntry(
    string JsonLine,
    string RawText,
    string? EventCode);

public sealed class CapturingLogSink : ILogEventSink
{
    private readonly ITextFormatter _formatter = TrueTallyLogging.CreateCompactFormatter();
    private readonly ConcurrentQueue<CapturedLogEntry> _entries = new();

    public IReadOnlyList<CapturedLogEntry> Entries => _entries.ToArray();

    public IReadOnlyList<string> JsonLines =>
        _entries.Select(static e => e.JsonLine).ToArray();

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        _formatter.Format(logEvent, writer);
        var jsonLine = writer.ToString().TrimEnd('\r', '\n');

        var raw = new StringBuilder();
        raw.AppendLine(logEvent.RenderMessage(CultureInfo.InvariantCulture));
        foreach (var (key, value) in logEvent.Properties)
        {
            raw.Append(key).Append('=').AppendLine(value.ToString(null, CultureInfo.InvariantCulture));
        }

        if (logEvent.Exception is not null)
        {
            raw.AppendLine(logEvent.Exception.ToString());
        }

        string? eventCode = null;
        if (logEvent.Properties.TryGetValue("EventCode", out var codeProp)
            && codeProp is ScalarValue { Value: string codeText })
        {
            eventCode = codeText;
        }

        _entries.Enqueue(new CapturedLogEntry(jsonLine, raw.ToString(), eventCode));
    }

    public void Clear()
    {
        while (_entries.TryDequeue(out _))
        {
        }
    }
}
