namespace Darkraise.Logging;

/// <summary>
/// A simple log sink that writes to the console with optional color support.
/// For advanced console logging with Microsoft.Extensions.Logging integration, use Darkraise.Logging.
/// </summary>
public sealed class SimpleConsoleSink : ILogSink
{
    private readonly ILogFormatter _formatter;
    private readonly object _lock = new();

    /// <summary>
    /// Creates a new simple console sink with the specified minimum level.
    /// </summary>
    public SimpleConsoleSink(LogLevel minimumLevel = LogLevel.Information, ILogFormatter? formatter = null)
    {
        MinimumLevel = minimumLevel;
        _formatter = formatter ?? new SimpleTextFormatter();
    }

    /// <inheritdoc />
    public string Name => "Console";

    /// <inheritdoc />
    public LogLevel MinimumLevel { get; set; }

    /// <summary>
    /// Gets or sets whether to use colors in console output.
    /// </summary>
    public bool UseColors { get; set; } = true;

    /// <inheritdoc />
    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Level < MinimumLevel)
            return;

        var message = _formatter.Format(logEvent);

        lock (_lock)
        {
            if (UseColors)
            {
                var originalColor = Console.ForegroundColor;
                Console.ForegroundColor = GetLevelColor(logEvent.Level);
                Console.WriteLine(message);
                Console.ForegroundColor = originalColor;
            }
            else
            {
                Console.WriteLine(message);
            }
        }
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

    private static ConsoleColor GetLevelColor(LogLevel level) =>
        level switch
        {
            LogLevel.Trace => ConsoleColor.DarkGray,
            LogLevel.Debug => ConsoleColor.Gray,
            LogLevel.Information => ConsoleColor.White,
            LogLevel.Warning => ConsoleColor.Yellow,
            LogLevel.Error => ConsoleColor.Red,
            LogLevel.Critical => ConsoleColor.DarkRed,
            _ => ConsoleColor.White,
        };
}
