using System.Globalization;
using System.Text;

namespace Darkraise.Logging;

/// <summary>
/// Simple text formatter for log events.
/// </summary>
public sealed class SimpleTextFormatter : ILogFormatter
{
    /// <summary>
    /// Gets or sets the timestamp format.
    /// </summary>
    public string TimestampFormat { get; set; } = "yyyy-MM-dd HH:mm:ss.fff";

    /// <summary>
    /// Gets or sets whether to include the source context.
    /// </summary>
    public bool IncludeSourceContext { get; set; } = true;

    /// <summary>
    /// Gets or sets whether to include properties.
    /// </summary>
    public bool IncludeProperties { get; set; }

    /// <summary>
    /// Gets or sets whether to include exception details.
    /// </summary>
    public bool IncludeException { get; set; } = true;

    /// <inheritdoc />
    public string ContentType => "text/plain";

    /// <inheritdoc />
    public string Format(LogEvent logEvent)
    {
        var sb = new StringBuilder();
        using var writer = new StringWriter(sb);
        Format(logEvent, writer);
        return sb.ToString();
    }

    /// <inheritdoc />
    public void Format(LogEvent logEvent, TextWriter output)
    {
        // Timestamp
        output.Write(logEvent.Timestamp.ToString(TimestampFormat, CultureInfo.InvariantCulture));
        output.Write(' ');

        // Level
        output.Write('[');
        output.Write(GetLevelString(logEvent.Level));
        output.Write(']');
        output.Write(' ');

        // Source context
        if (IncludeSourceContext && !string.IsNullOrEmpty(logEvent.SourceContext))
        {
            output.Write(logEvent.SourceContext);
            output.Write(": ");
        }

        // Message
        output.Write(logEvent.RenderedMessage);

        // Properties
        if (IncludeProperties && logEvent.Properties.Count > 0)
        {
            output.Write(" {");
            var first = true;
            foreach (var prop in logEvent.Properties)
            {
                if (!first)
                    output.Write(", ");
                first = false;
                output.Write(prop.Name);
                output.Write('=');
                output.Write(prop.Value?.ToString() ?? "null");
            }
            output.Write('}');
        }

        // Exception
        if (IncludeException && logEvent.Exception != null)
        {
            output.WriteLine();
            output.Write(logEvent.Exception);
        }
    }

    private static string GetLevelString(LogLevel level) =>
        level switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            LogLevel.Critical => "CRT",
            _ => "???",
        };
}
