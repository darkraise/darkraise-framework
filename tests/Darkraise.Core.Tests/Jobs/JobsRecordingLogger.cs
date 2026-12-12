using Darkraise.Logging;

namespace Darkraise.Tests.Jobs;

internal sealed class JobsRecordingLogger : ISimpleLogger
{
    private readonly Lock _gate = new();
    private readonly List<(LogLevel Level, string Message)> _entries = [];
    private readonly Dictionary<string, TaskCompletionSource> _waiters = new(StringComparer.Ordinal);

    public string CategoryName => "Jobs.Test";

    public IReadOnlyList<(LogLevel Level, string Message)> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public IReadOnlyList<string> Warnings
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message)];
            }
        }
    }

    public Task WarningLogged(string text)
    {
        lock (_gate)
        {
            if (_entries.Any(entry => entry.Level == LogLevel.Warning && entry.Message == text))
            {
                return Task.CompletedTask;
            }

            if (!_waiters.TryGetValue(text, out var waiter))
            {
                waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waiters[text] = waiter;
            }

            return waiter.Task;
        }
    }

    // The next entry with this message throws instead of being recorded, once.
    public string? ThrowOnce { get; set; }

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null) => Record(level, message);

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Record(level, message);

    public void Log(LogEvent logEvent) => Record(logEvent.Level, logEvent.RenderedMessage);

    private void Record(LogLevel level, string message)
    {
        if (ThrowOnce is { } failing && failing == message)
        {
            ThrowOnce = null;
            throw new InvalidOperationException("The log sink failed.");
        }

        TaskCompletionSource? waiter = null;
        lock (_gate)
        {
            _entries.Add((level, message));
            if (level == LogLevel.Warning)
            {
                _waiters.Remove(message, out waiter);
            }
        }

        waiter?.TrySetResult();
    }
}
