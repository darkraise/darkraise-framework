namespace Darkraise.Logging;

/// <summary>
/// Defines a filter that determines whether a log event should be processed.
/// </summary>
public interface ILogFilter
{
    /// <summary>
    /// Determines whether the specified log event should be logged.
    /// </summary>
    /// <param name="logEvent">The log event to evaluate.</param>
    /// <returns>True if the event should be logged; otherwise false.</returns>
    bool IsEnabled(LogEvent logEvent);
}

/// <summary>
/// A filter based on log level.
/// </summary>
public interface ILogLevelFilter : ILogFilter
{
    /// <summary>
    /// Gets the minimum log level.
    /// </summary>
    LogLevel MinimumLevel { get; }

    /// <summary>
    /// Gets the maximum log level (optional, defaults to Critical).
    /// </summary>
    LogLevel MaximumLevel { get; }
}

/// <summary>
/// A filter based on source context (category name).
/// </summary>
public interface ISourceContextFilter : ILogFilter
{
    /// <summary>
    /// Gets the source context patterns to include or exclude.
    /// </summary>
    IReadOnlyList<string> Patterns { get; }

    /// <summary>
    /// Gets whether matching patterns should be included (true) or excluded (false).
    /// </summary>
    bool Include { get; }
}
