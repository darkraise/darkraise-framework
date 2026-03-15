using Serilog;
using Serilog.Events;
using SerilogLogLevel = Serilog.Events.LogEventLevel;
using SerilogLogEvent = Serilog.Events.LogEvent;
using SerilogLogEventProperty = Serilog.Events.LogEventProperty;
using DkLogEvent = Darkraise.Logging.LogEvent;
using DkLogLevel = Darkraise.Logging.LogLevel;
using DkLogEventProperty = Darkraise.Logging.LogEventProperty;

namespace Darkraise.Logging.Serilog;

/// <summary>
/// A Darkraise log sink that forwards events to Serilog.
/// </summary>
public sealed class SerilogSink : ILogSink
{
    private readonly ILogger _serilogLogger;
    private readonly bool _disposeLogger;

    public SerilogSink(ILogger serilogLogger, DkLogLevel minimumLevel = DkLogLevel.Trace, bool disposeLogger = false)
    {
        _serilogLogger = serilogLogger ?? throw new ArgumentNullException(nameof(serilogLogger));
        _disposeLogger = disposeLogger;
        MinimumLevel = minimumLevel;
    }

    public string Name => "Serilog";
    public DkLogLevel MinimumLevel { get; }

    public void Emit(DkLogEvent logEvent)
    {
        var serilogLevel = ConvertLevel(logEvent.Level);
        var serilogEvent = CreateSerilogEvent(logEvent, serilogLevel);
        _serilogLogger.Write(serilogEvent);
    }

    public ValueTask EmitAsync(DkLogEvent logEvent, CancellationToken cancellationToken = default)
    {
        Emit(logEvent);
        return ValueTask.CompletedTask;
    }

    public void Flush()
    {
        // Serilog flushes automatically
    }

    public ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        if (_disposeLogger && _serilogLogger is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private static SerilogLogLevel ConvertLevel(DkLogLevel level) => level switch
    {
        DkLogLevel.Trace => SerilogLogLevel.Verbose,
        DkLogLevel.Debug => SerilogLogLevel.Debug,
        DkLogLevel.Information => SerilogLogLevel.Information,
        DkLogLevel.Warning => SerilogLogLevel.Warning,
        DkLogLevel.Error => SerilogLogLevel.Error,
        DkLogLevel.Critical => SerilogLogLevel.Fatal,
        _ => SerilogLogLevel.Information
    };

    private static readonly global::Serilog.Parsing.MessageTemplateParser TemplateParser = new();

    private static SerilogLogEvent CreateSerilogEvent(DkLogEvent logEvent, SerilogLogLevel level)
    {
        var properties = new List<SerilogLogEventProperty>();

        // Add source context
        if (!string.IsNullOrEmpty(logEvent.SourceContext))
        {
            properties.Add(new SerilogLogEventProperty("SourceContext", new ScalarValue(logEvent.SourceContext)));
        }

        // Add trace context
        if (!string.IsNullOrEmpty(logEvent.TraceId))
        {
            properties.Add(new SerilogLogEventProperty("TraceId", new ScalarValue(logEvent.TraceId)));
        }
        if (!string.IsNullOrEmpty(logEvent.SpanId))
        {
            properties.Add(new SerilogLogEventProperty("SpanId", new ScalarValue(logEvent.SpanId)));
        }

        // Add custom properties
        foreach (var prop in logEvent.Properties)
        {
            properties.Add(new SerilogLogEventProperty(prop.Name, CreateScalarValue(prop.Value)));
        }

        var messageTemplate = TemplateParser.Parse(logEvent.MessageTemplate ?? logEvent.RenderedMessage ?? "");

        return new SerilogLogEvent(
            logEvent.Timestamp,
            level,
            logEvent.Exception,
            messageTemplate,
            properties);
    }

    private static LogEventPropertyValue CreateScalarValue(object? value)
    {
        return new ScalarValue(value);
    }
}
