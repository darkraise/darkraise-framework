using System.Collections.Concurrent;
using Darkraise.Logging;

namespace Darkraise.Tests.Remote.Ssh;

// Keeps every line of a connection, whose loops log beside one another.
internal sealed class SessionLog : ISimpleLogger
{
    private readonly ConcurrentQueue<(LogLevel Level, string Message)> _lines = new();

    public string CategoryName => "Remote.Test";

    public IEnumerable<(LogLevel Level, string Message)> Lines => _lines;

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null) =>
        _lines.Enqueue((level, exception is null ? message : $"{message} {exception}"));

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage);
}
