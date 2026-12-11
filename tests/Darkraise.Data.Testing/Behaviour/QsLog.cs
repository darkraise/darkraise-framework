using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour;

internal sealed class QsLog : ISimpleLogger
{
    private readonly List<(LogLevel Level, string Message)> entries = [];

    public string CategoryName => "qs";

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        lock (entries)
            entries.Add((level, message));
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);

    public string[] Lines(LogLevel level)
    {
        lock (entries)
            return [.. entries.Where(entry => entry.Level == level).Select(entry => entry.Message)];
    }
}
