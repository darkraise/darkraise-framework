namespace Darkraise.Logging;

/// <summary>
/// Simple logger interface independent of Microsoft.Extensions.Logging.
/// Use this when you want logging without any external dependencies.
/// </summary>
public interface ISimpleLogger
{
    /// <summary>
    /// Gets the logger category name (source context).
    /// </summary>
    string CategoryName { get; }

    /// <summary>
    /// Checks if the given log level is enabled.
    /// </summary>
    bool IsEnabled(LogLevel level);

    /// <summary>
    /// Logs a message at the specified level.
    /// </summary>
    void Log(LogLevel level, string message, Exception? exception = null);

    /// <summary>
    /// Logs a message with properties at the specified level.
    /// </summary>
    void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null);

    /// <summary>
    /// Logs a log event directly.
    /// </summary>
    void Log(LogEvent logEvent);
}

/// <summary>
/// Generic logger interface for typed logging.
/// </summary>
/// <typeparam name="T">The type to use as the logger category.</typeparam>
public interface ISimpleLogger<T> : ISimpleLogger;

/// <summary>
/// Extension methods for ISimpleLogger.
/// </summary>
public static class SimpleLoggerExtensions
{
    public static void Trace(this ISimpleLogger logger, string message, Exception? exception = null)
        => logger.Log(LogLevel.Trace, message, exception);

    public static void Debug(this ISimpleLogger logger, string message, Exception? exception = null)
        => logger.Log(LogLevel.Debug, message, exception);

    public static void Information(this ISimpleLogger logger, string message, Exception? exception = null)
        => logger.Log(LogLevel.Information, message, exception);

    public static void Warning(this ISimpleLogger logger, string message, Exception? exception = null)
        => logger.Log(LogLevel.Warning, message, exception);

    public static void Error(this ISimpleLogger logger, string message, Exception? exception = null)
        => logger.Log(LogLevel.Error, message, exception);

    public static void Critical(this ISimpleLogger logger, string message, Exception? exception = null)
        => logger.Log(LogLevel.Critical, message, exception);
}
