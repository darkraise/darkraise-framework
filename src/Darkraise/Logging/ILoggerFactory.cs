namespace Darkraise.Logging;

/// <summary>
/// Factory for creating simple loggers.
/// </summary>
public interface ISimpleLoggerFactory
{
    /// <summary>
    /// Creates a logger with the specified category name.
    /// </summary>
    /// <param name="categoryName">The category name for the logger.</param>
    /// <returns>A new logger instance.</returns>
    ISimpleLogger CreateLogger(string categoryName);

    /// <summary>
    /// Creates a logger for the specified type.
    /// </summary>
    /// <typeparam name="T">The type to use as the category.</typeparam>
    /// <returns>A new typed logger instance.</returns>
    ISimpleLogger<T> CreateLogger<T>();
}

/// <summary>
/// Default implementation of ISimpleLoggerFactory.
/// <para>
/// Disposing the factory disposes the sinks it was built with. File sinks buffer by default,
/// so without this the last entries before shutdown are lost. Registering the factory as a
/// container singleton is enough for this to happen automatically.
/// </para>
/// </summary>
public class SimpleLoggerFactory : ISimpleLoggerFactory, IDisposable
{
    private bool _disposed;

    // Immutable arrays after construction — no lock needed on read paths.
    private readonly ILogSink[] _sinks;
    private readonly ILogEnricher[] _enrichers;
    private readonly ILogFilter[] _filters;
    private readonly LogLevel _minimumLevel;

    // Cached default sink: created once so every logger shares the same console sink instance.
    private readonly SimpleConsoleSink? _defaultConsoleSink;

    /// <summary>
    /// Creates a new logger factory with default settings.
    /// </summary>
    public SimpleLoggerFactory()
    {
        _minimumLevel = LogLevel.Information;
        _sinks = [];
        _enrichers = [];
        _filters = [];
        // No explicit sinks — cache the default console sink now rather than allocating on every call.
        _defaultConsoleSink = new SimpleConsoleSink(_minimumLevel);
    }

    /// <summary>
    /// Creates a new logger factory with the specified configuration.
    /// </summary>
    /// <param name="minimumLevel">The minimum log level.</param>
    /// <param name="sinks">The log sinks to use.</param>
    /// <param name="enrichers">The log enrichers to use.</param>
    /// <param name="filters">The log filters to use.</param>
    public SimpleLoggerFactory(
        LogLevel minimumLevel,
        IEnumerable<ILogSink>? sinks = null,
        IEnumerable<ILogEnricher>? enrichers = null,
        IEnumerable<ILogFilter>? filters = null
    )
    {
        _minimumLevel = minimumLevel;
        _sinks = sinks?.ToArray() ?? [];
        _enrichers = enrichers?.ToArray() ?? [];
        _filters = filters?.ToArray() ?? [];

        // Only pre-create the default sink when no explicit sinks were provided.
        if (_sinks.Length == 0)
            _defaultConsoleSink = new SimpleConsoleSink(_minimumLevel);
    }

    /// <summary>
    /// Returns the configured sinks, falling back to the cached default console sink.
    /// </summary>
    private ILogSink[] GetEffectiveSinks() => _sinks.Length > 0 ? _sinks : [_defaultConsoleSink!];

    /// <inheritdoc />
    public ISimpleLogger CreateLogger(string categoryName)
    {
        var logger = new SimpleLogger(categoryName, GetEffectiveSinks()) { MinimumLevel = _minimumLevel };

        foreach (var enricher in _enrichers)
            logger.AddEnricher(enricher);

        foreach (var filter in _filters)
            logger.AddFilter(filter);

        return logger;
    }

    /// <inheritdoc />
    public ISimpleLogger<T> CreateLogger<T>()
    {
        var logger = new SimpleLogger<T>(GetEffectiveSinks()) { MinimumLevel = _minimumLevel };

        foreach (var enricher in _enrichers)
            logger.AddEnricher(enricher);

        foreach (var filter in _filters)
            logger.AddFilter(filter);

        return logger;
    }

    /// <summary>
    /// Flushes and disposes every sink this factory owns.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        foreach (var sink in _sinks)
            DisposeSink(sink);

        if (_defaultConsoleSink is not null)
            DisposeSink(_defaultConsoleSink);

        GC.SuppressFinalize(this);
    }

    private static void DisposeSink(ILogSink sink)
    {
        try
        {
            sink.Flush();
            sink.Dispose();
        }
        catch (Exception ex)
        {
            // A failing sink must not stop the others from flushing.
            System.Diagnostics.Trace.TraceWarning($"Error disposing log sink '{sink.Name}': {ex.Message}");
        }
    }
}

/// <summary>
/// Builder for configuring SimpleLoggerFactory.
/// </summary>
public class SimpleLoggerFactoryBuilder
{
    private LogLevel _minimumLevel = LogLevel.Information;
    private readonly List<ILogSink> _sinks = [];
    private readonly List<ILogEnricher> _enrichers = [];
    private readonly List<ILogFilter> _filters = [];

    /// <summary>
    /// Sets the minimum log level.
    /// </summary>
    public SimpleLoggerFactoryBuilder MinimumLevel(LogLevel level)
    {
        _minimumLevel = level;
        return this;
    }

    /// <summary>
    /// Adds a console sink.
    /// </summary>
    public SimpleLoggerFactoryBuilder AddConsoleSink(LogLevel? minimumLevel = null)
    {
        _sinks.Add(new SimpleConsoleSink(minimumLevel ?? _minimumLevel));
        return this;
    }

    /// <summary>
    /// Adds a file sink.
    /// </summary>
    public SimpleLoggerFactoryBuilder AddFileSink(
        string path,
        LogLevel? minimumLevel = null,
        long? fileSizeLimitBytes = null,
        int? retainedFileCountLimit = null
    )
    {
        _sinks.Add(
            new SimpleFileSink(
                path,
                minimumLevel ?? _minimumLevel,
                fileSizeLimitBytes: fileSizeLimitBytes ?? 10 * 1024 * 1024,
                retainedFileCountLimit: retainedFileCountLimit ?? 5
            )
        );
        return this;
    }

    /// <summary>
    /// Adds a debug sink (System.Diagnostics.Debug output).
    /// </summary>
    public SimpleLoggerFactoryBuilder AddDebugSink(LogLevel? minimumLevel = null)
    {
        _sinks.Add(new SimpleDebugSink(minimumLevel ?? _minimumLevel));
        return this;
    }

    /// <summary>
    /// Adds machine name to all log events.
    /// </summary>
    public SimpleLoggerFactoryBuilder EnrichWithMachineName()
    {
        _enrichers.Add(new MachineNameEnricher());
        return this;
    }

    /// <summary>
    /// Adds thread ID to all log events.
    /// </summary>
    public SimpleLoggerFactoryBuilder EnrichWithThreadId()
    {
        _enrichers.Add(new ThreadIdEnricher());
        return this;
    }

    /// <summary>
    /// Adds process ID to all log events.
    /// </summary>
    public SimpleLoggerFactoryBuilder EnrichWithProcessId()
    {
        _enrichers.Add(new ProcessIdEnricher());
        return this;
    }

    /// <summary>
    /// Adds environment information to all log events.
    /// </summary>
    public SimpleLoggerFactoryBuilder EnrichWithEnvironment(
        string? applicationName = null,
        string? environmentName = null,
        string? version = null
    )
    {
        _enrichers.Add(new EnvironmentEnricher(applicationName, environmentName, version));
        return this;
    }

    /// <summary>
    /// Adds a custom sink.
    /// </summary>
    public SimpleLoggerFactoryBuilder AddSink(ILogSink sink)
    {
        _sinks.Add(sink);
        return this;
    }

    /// <summary>
    /// Adds an enricher.
    /// </summary>
    public SimpleLoggerFactoryBuilder AddEnricher(ILogEnricher enricher)
    {
        _enrichers.Add(enricher);
        return this;
    }

    /// <summary>
    /// Adds a filter.
    /// </summary>
    public SimpleLoggerFactoryBuilder AddFilter(ILogFilter filter)
    {
        _filters.Add(filter);
        return this;
    }

    /// <summary>
    /// Builds the logger factory.
    /// </summary>
    public SimpleLoggerFactory Build()
    {
        return new SimpleLoggerFactory(_minimumLevel, _sinks, _enrichers, _filters);
    }
}
