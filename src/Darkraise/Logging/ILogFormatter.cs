namespace Darkraise.Logging;

/// <summary>
/// Defines a formatter that converts log events to a specific output format.
/// </summary>
public interface ILogFormatter
{
    /// <summary>
    /// Gets the content type produced by this formatter (e.g., "text/plain", "application/json").
    /// </summary>
    string ContentType { get; }

    /// <summary>
    /// Formats a log event to a string representation.
    /// </summary>
    /// <param name="logEvent">The log event to format.</param>
    /// <returns>The formatted string.</returns>
    string Format(LogEvent logEvent);

    /// <summary>
    /// Formats a log event and writes it to a TextWriter.
    /// </summary>
    /// <param name="logEvent">The log event to format.</param>
    /// <param name="output">The output writer.</param>
    void Format(LogEvent logEvent, TextWriter output);
}
