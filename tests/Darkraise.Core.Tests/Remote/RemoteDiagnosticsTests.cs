using Darkraise.Logging;
using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public sealed class RemoteDiagnosticsTests
{
    private static readonly RemoteEndpoint Endpoint = new("example.org", 22);

    [Fact]
    public void A_line_is_written_when_its_level_is_enabled()
    {
        var logger = new Logger(LogLevel.Information);
        var failure = new InvalidOperationException("cause");

        RemoteDiagnostics.Log(logger, LogLevel.Debug, "quiet");
        RemoteDiagnostics.Log(logger, LogLevel.Information, "opened");
        RemoteDiagnostics.Log(logger, LogLevel.Warning, "limit", failure);

        Assert.Equal([(LogLevel.Information, "opened", null), (LogLevel.Warning, "limit", failure)], logger.Lines);
        Assert.False(RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug));
        Assert.True(RemoteDiagnostics.IsEnabled(logger, LogLevel.Information));
    }

    [Fact]
    public void A_phase_is_reported_with_the_host_it_is_about()
    {
        var progress = new Progress();

        RemoteDiagnostics.Report(progress, RemotePhase.Resolving, Endpoint);
        RemoteDiagnostics.Report(progress, RemotePhase.Connecting, Endpoint);

        Assert.Equal(
            [new RemoteProgress(RemotePhase.Resolving, Endpoint), new RemoteProgress(RemotePhase.Connecting, Endpoint)],
            progress.Steps
        );
    }

    [Fact]
    public void An_application_that_gave_neither_hears_nothing()
    {
        Assert.False(RemoteDiagnostics.IsEnabled(null, LogLevel.Critical));
        RemoteDiagnostics.Log(null, LogLevel.Critical, "nobody");
        RemoteDiagnostics.Report(null, RemotePhase.Resolving, Endpoint);
    }

    // They run on the connection's own loops: a full disk under a sink would end the connection, a cancellation would look
    // like the caller's.
    [Fact]
    public void What_the_applications_logger_and_progress_throw_ends_nothing()
    {
        foreach (Exception failure in new Exception[] { new IOException("disk full"), new OperationCanceledException() })
        {
            var refusing = new Logger(LogLevel.Trace) { Failure = failure };
            RemoteDiagnostics.Log(refusing, LogLevel.Warning, "line");
            Assert.Single(refusing.Lines);

            var broken = new Logger(LogLevel.Trace) { LevelFailure = failure };
            Assert.False(RemoteDiagnostics.IsEnabled(broken, LogLevel.Warning));
            RemoteDiagnostics.Log(broken, LogLevel.Warning, "line");
            Assert.Empty(broken.Lines);

            var progress = new Progress { Failure = failure };
            RemoteDiagnostics.Report(progress, RemotePhase.KeyExchange, Endpoint);
            Assert.Single(progress.Steps);
        }
    }

    private sealed class Logger(LogLevel minimum) : ISimpleLogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Lines { get; } = [];

        public Exception? Failure { get; init; }

        public Exception? LevelFailure { get; init; }

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => LevelFailure is null ? level >= minimum : throw LevelFailure;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            Lines.Add((level, message, exception));
            if (Failure is not null)
            {
                throw Failure;
            }
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => throw new NotSupportedException();
    }

    private sealed class Progress : IProgress<RemoteProgress>
    {
        public List<RemoteProgress> Steps { get; } = [];

        public Exception? Failure { get; init; }

        public void Report(RemoteProgress value)
        {
            Steps.Add(value);
            if (Failure is not null)
            {
                throw Failure;
            }
        }
    }
}
