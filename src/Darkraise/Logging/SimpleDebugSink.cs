using System.Diagnostics;

namespace Darkraise.Logging;

/// <summary>
/// Writes log events to System.Diagnostics.Debug.
/// Useful for debugging in IDEs that capture debug output.
/// </summary>
public sealed class SimpleDebugSink : ILogSink
{
    private readonly ILogFormatter _formatter;

    /// <summary>
    /// Creates a new debug sink.
    /// </summary>
    /// <param name="minimumLevel">The minimum log level to emit.</param>
    /// <param name="formatter">Optional formatter (defaults to SimpleTextFormatter).</param>
    public SimpleDebugSink(LogLevel minimumLevel = LogLevel.Debug, ILogFormatter? formatter = null)
    {
        MinimumLevel = minimumLevel;
        _formatter = formatter ?? new SimpleTextFormatter();
    }

    /// <inheritdoc />
    public string Name => "Debug";

    /// <inheritdoc />
    public LogLevel MinimumLevel { get; }

    /// <inheritdoc />
    public void Emit(LogEvent logEvent)
    {
        var output = _formatter.Format(logEvent);
        Debug.WriteLine(output);
    }

    /// <inheritdoc />
    public ValueTask EmitAsync(LogEvent logEvent, CancellationToken cancellationToken = default)
    {
        Emit(logEvent);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Flush() { }

    /// <inheritdoc />
    public ValueTask FlushAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public void Dispose() { }
}
