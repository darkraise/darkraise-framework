namespace Darkraise.Logging;

/// <summary>
/// Defines a destination for log events.
/// Implement this interface to create custom log outputs (console, file, database, etc.).
/// </summary>
public interface ILogSink : IDisposable
{
    /// <summary>
    /// Gets the unique name of this sink.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Gets the minimum log level this sink will process.
    /// </summary>
    LogLevel MinimumLevel { get; }

    /// <summary>
    /// Emits a log event to the sink.
    /// </summary>
    /// <param name="logEvent">The log event to emit.</param>
    void Emit(LogEvent logEvent);

    /// <summary>
    /// Emits a log event to the sink asynchronously.
    /// </summary>
    /// <param name="logEvent">The log event to emit.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask EmitAsync(LogEvent logEvent, CancellationToken cancellationToken = default);

    /// <summary>
    /// Flushes any buffered log events.
    /// </summary>
    void Flush();

    /// <summary>
    /// Flushes any buffered log events asynchronously.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask FlushAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// A sink that supports batch processing of log events.
/// </summary>
public interface IBatchLogSink : ILogSink
{
    /// <summary>
    /// Emits multiple log events in a single batch.
    /// </summary>
    /// <param name="logEvents">The log events to emit.</param>
    void EmitBatch(IReadOnlyList<LogEvent> logEvents);

    /// <summary>
    /// Emits multiple log events in a single batch asynchronously.
    /// </summary>
    /// <param name="logEvents">The log events to emit.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    ValueTask EmitBatchAsync(IReadOnlyList<LogEvent> logEvents, CancellationToken cancellationToken = default);
}
