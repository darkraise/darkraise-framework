using System.Text;
using System.Text.Json;

namespace Darkraise.Logging;

/// <summary>
/// Formats log events as JSON (CLEF - Compact Log Event Format compatible).
/// </summary>
public sealed class SimpleJsonFormatter : ILogFormatter
{
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = false };

    /// <summary>
    /// Gets or sets whether to include exception details.
    /// </summary>
    public bool IncludeException { get; set; } = true;

    /// <summary>
    /// Gets or sets whether to include trace context.
    /// </summary>
    public bool IncludeTraceContext { get; set; } = true;

    public string ContentType => "application/json";

    public string Format(LogEvent logEvent)
    {
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream, WriterOptions);

        WriteLogEvent(writer, logEvent);

        writer.Flush();
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public void Format(LogEvent logEvent, TextWriter output)
    {
        output.Write(Format(logEvent));
    }

    private void WriteLogEvent(Utf8JsonWriter writer, LogEvent logEvent)
    {
        writer.WriteStartObject();

        // Standard CLEF fields
        writer.WriteString("@t", logEvent.Timestamp.ToString("O"));
        writer.WriteString("@l", GetLevelString(logEvent.Level));
        writer.WriteString("@m", logEvent.RenderedMessage);

        if (!string.IsNullOrEmpty(logEvent.MessageTemplate) && logEvent.MessageTemplate != logEvent.RenderedMessage)
        {
            writer.WriteString("@mt", logEvent.MessageTemplate);
        }

        if (logEvent.EventId != 0)
        {
            writer.WriteNumber("@i", logEvent.EventId);
        }

        if (!string.IsNullOrEmpty(logEvent.EventName))
        {
            writer.WriteString("@n", logEvent.EventName);
        }

        // Source context
        if (!string.IsNullOrEmpty(logEvent.SourceContext))
        {
            writer.WriteString("SourceContext", logEvent.SourceContext);
        }

        // Trace context
        if (IncludeTraceContext)
        {
            if (!string.IsNullOrEmpty(logEvent.TraceId))
            {
                writer.WriteString("TraceId", logEvent.TraceId);
            }
            if (!string.IsNullOrEmpty(logEvent.SpanId))
            {
                writer.WriteString("SpanId", logEvent.SpanId);
            }
            if (!string.IsNullOrEmpty(logEvent.ParentSpanId))
            {
                writer.WriteString("ParentSpanId", logEvent.ParentSpanId);
            }
        }

        // Properties
        foreach (var prop in logEvent.Properties)
        {
            WriteProperty(writer, prop);
        }

        // Exception
        if (IncludeException && logEvent.Exception is not null)
        {
            writer.WriteString("@x", logEvent.Exception.ToString());
        }

        writer.WriteEndObject();
    }

    private static void WriteProperty(Utf8JsonWriter writer, LogEventProperty prop)
    {
        if (prop.Value is null)
        {
            writer.WriteNull(prop.Name);
            return;
        }

        var value = prop.Value;
        switch (value)
        {
            case string s:
                writer.WriteString(prop.Name, s);
                break;
            case int i:
                writer.WriteNumber(prop.Name, i);
                break;
            case long l:
                writer.WriteNumber(prop.Name, l);
                break;
            case double d:
                writer.WriteNumber(prop.Name, d);
                break;
            case decimal dec:
                writer.WriteNumber(prop.Name, dec);
                break;
            case bool b:
                writer.WriteBoolean(prop.Name, b);
                break;
            case DateTime dt:
                writer.WriteString(prop.Name, dt.ToString("O"));
                break;
            case DateTimeOffset dto:
                writer.WriteString(prop.Name, dto.ToString("O"));
                break;
            case Guid g:
                writer.WriteString(prop.Name, g.ToString());
                break;
            default:
                writer.WriteString(prop.Name, value.ToString());
                break;
        }
    }

    private static string GetLevelString(LogLevel level) =>
        level switch
        {
            LogLevel.Trace => "Verbose",
            LogLevel.Debug => "Debug",
            LogLevel.Information => "Information",
            LogLevel.Warning => "Warning",
            LogLevel.Error => "Error",
            LogLevel.Critical => "Fatal",
            _ => "Information",
        };
}
