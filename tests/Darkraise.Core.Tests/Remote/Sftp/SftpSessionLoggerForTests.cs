using Darkraise.Logging;

namespace Darkraise.Tests.Remote.Sftp;

// Hands each line to the test in the moment in which it is written, and on that thread. Every level is on.
internal sealed class SftpSessionLoggerForTests(Action<string> onLine) : ISimpleLogger
{
    public string CategoryName => "Remote.Test";

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null) => onLine(message);

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        onLine(message);

    public void Log(LogEvent logEvent) => onLine(logEvent.RenderedMessage);
}
