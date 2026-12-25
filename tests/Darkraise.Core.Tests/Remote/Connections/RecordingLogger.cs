using System.Collections.Concurrent;
using Darkraise.Logging;
using Darkraise.Remote;

namespace Darkraise.Tests.Remote.Connections;

// Keeps what a route logs, from whatever thread. Debug is the only level that the routes write at, so a line at another one
// shows its level.
internal sealed class RecordingLogger : ISimpleLogger
{
    private readonly ConcurrentQueue<string> _lines = new();
    private readonly AsyncSignal _logged = new();

    public string CategoryName => "Remote.Test";

    // Those of this moment.
    public IEnumerable<string> Lines => _lines.ToArray();

    public bool IsEnabled(LogLevel level) => true;

    // Returns when a line holds the text, be it one that was there before the call. One caller at a time.
    public async Task WaitForAsync(string text, CancellationToken cancellationToken)
    {
        while (!Lines.Any(line => line.Contains(text, StringComparison.Ordinal)))
        {
            await _logged.WaitAsync().AsTask().WaitAsync(cancellationToken);
        }
    }

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        _lines.Enqueue($"{Prefix(level)}{message}");
        _logged.Set();
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage);

    private static string Prefix(LogLevel level) => level == LogLevel.Debug ? "" : $"{level}: ";
}
