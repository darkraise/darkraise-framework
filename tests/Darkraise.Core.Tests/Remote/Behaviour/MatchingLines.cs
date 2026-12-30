using System.Threading.Channels;
using Darkraise.Logging;

namespace Darkraise.Tests.Remote.Behaviour;

// A logger that keeps the lines with a certain text in them, and lets a test wait for the next one.
internal sealed class MatchingLines(LogLevel lowest, string text) : ISimpleLogger
{
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();

    public string CategoryName => "Remote.Test";

    // Those that nobody has taken yet.
    public int Count => _lines.Reader.Count;

    public async Task<string> NextAsync() => await _lines.Reader.ReadAsync(TestContext.Current.CancellationToken);

    public bool IsEnabled(LogLevel level) => level >= lowest;

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        if (message.Contains(text, StringComparison.Ordinal))
        {
            _lines.Writer.TryWrite(message);
        }
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage);
}
