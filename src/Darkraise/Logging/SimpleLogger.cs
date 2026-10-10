namespace Darkraise.Logging;

/// <summary>
/// Simple logger implementation that routes log events to configured sinks.
/// </summary>
public class SimpleLogger : ISimpleLogger, IDisposable
{
    private volatile ILogSink[] _sinks;
    private volatile ILogEnricher[] _enrichers;
    private volatile ILogFilter[] _filters;
    private readonly object _configLock = new();
    private volatile int _minimumLevelValue;
    private int _disposed;

    /// <summary>
    /// Creates a new simple logger with the specified category name and sinks.
    /// </summary>
    public SimpleLogger(string categoryName, IEnumerable<ILogSink>? sinks = null)
    {
        CategoryName = categoryName ?? throw new ArgumentNullException(nameof(categoryName));
        _sinks = sinks?.ToArray() ?? [];
        _enrichers = [];
        _filters = [];
        _minimumLevelValue = (int)LogLevel.Information;
    }

    /// <summary>
    /// Creates a new simple logger with a single sink.
    /// </summary>
    public SimpleLogger(string categoryName, ILogSink sink)
        : this(categoryName, [sink]) { }

    /// <inheritdoc />
    public string CategoryName { get; }

    /// <summary>
    /// Gets or sets the minimum log level. Thread-safe via a volatile-backed field.
    /// </summary>
    public LogLevel MinimumLevel
    {
        get => (LogLevel)_minimumLevelValue;
        set => _minimumLevelValue = (int)value;
    }

    /// <summary>
    /// Gets the configured sinks.
    /// </summary>
    public IReadOnlyList<ILogSink> Sinks => _sinks;

    /// <summary>
    /// Gets the configured enrichers.
    /// </summary>
    public IReadOnlyList<ILogEnricher> Enrichers => _enrichers;

    /// <summary>
    /// Gets the configured filters.
    /// </summary>
    public IReadOnlyList<ILogFilter> Filters => _filters;

    /// <summary>
    /// Adds a sink to the logger.
    /// </summary>
    public SimpleLogger AddSink(ILogSink sink)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        lock (_configLock)
        {
            _sinks = [.. _sinks, sink];
        }
        return this;
    }

    /// <summary>
    /// Adds an enricher to the logger.
    /// </summary>
    public SimpleLogger AddEnricher(ILogEnricher enricher)
    {
        lock (_configLock)
        {
            _enrichers = [.. _enrichers, enricher];
        }
        return this;
    }

    /// <summary>
    /// Adds a filter to the logger.
    /// </summary>
    public SimpleLogger AddFilter(ILogFilter filter)
    {
        lock (_configLock)
        {
            _filters = [.. _filters, filter];
        }
        return this;
    }

    /// <inheritdoc />
    public bool IsEnabled(LogLevel level)
    {
        return level >= MinimumLevel && level != LogLevel.None;
    }

    /// <inheritdoc />
    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        Log(level, message, [], exception);
    }

    /// <inheritdoc />
    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null)
    {
        if (!IsEnabled(level))
            return;

        var logEvent = new LogEvent
        {
            Timestamp = DateTimeOffset.UtcNow,
            Level = level,
            MessageTemplate = message,
            RenderedMessage = message,
            Exception = exception,
            SourceContext = CategoryName,
            Properties = properties,
            TraceId = System.Diagnostics.Activity.Current?.TraceId.ToString(),
            SpanId = System.Diagnostics.Activity.Current?.SpanId.ToString(),
            ParentSpanId = System.Diagnostics.Activity.Current?.ParentSpanId.ToString(),
        };

        Log(logEvent);
    }

    /// <inheritdoc />
    public void Log(LogEvent logEvent)
    {
        if (Volatile.Read(ref _disposed) != 0 || !IsEnabled(logEvent.Level))
            return;

        // Snapshot volatile arrays for safe iteration
        var filters = _filters;
        var enrichers = _enrichers;
        var sinks = _sinks;

        // Apply filters
        foreach (var filter in filters)
        {
            if (!filter.IsEnabled(logEvent))
                return;
        }

        // Apply enrichers
        foreach (var enricher in enrichers)
        {
            if (enricher is IConditionalLogEnricher conditional && !conditional.ShouldEnrich(logEvent))
                continue;

            logEvent = enricher.Enrich(logEvent);
        }

        // Add scope properties
        var scopeProperties = LogScope.GetCurrentProperties().ToList();
        var contextProperties = LogContext.GetProperties().ToList();

        if (scopeProperties.Count > 0 || contextProperties.Count > 0)
        {
            var allProperties = new List<LogEventProperty>(
                logEvent.Properties.Count + scopeProperties.Count + contextProperties.Count
            );
            allProperties.AddRange(logEvent.Properties);
            allProperties.AddRange(scopeProperties);
            allProperties.AddRange(contextProperties);

            logEvent = new LogEvent
            {
                Timestamp = logEvent.Timestamp,
                Level = logEvent.Level,
                MessageTemplate = logEvent.MessageTemplate,
                RenderedMessage = logEvent.RenderedMessage,
                Exception = logEvent.Exception,
                SourceContext = logEvent.SourceContext,
                EventId = logEvent.EventId,
                EventName = logEvent.EventName,
                Properties = allProperties,
                TraceId = logEvent.TraceId,
                SpanId = logEvent.SpanId,
                ParentSpanId = logEvent.ParentSpanId,
            };
        }

        // Emit to all sinks
        foreach (var sink in sinks)
        {
            if (logEvent.Level >= sink.MinimumLevel)
            {
                sink.Emit(logEvent);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        lock (_configLock)
        {
            _sinks = [];
            _enrichers = [];
            _filters = [];
        }

        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Generic simple logger for typed logging.
/// </summary>
/// <typeparam name="T">The type to use as the logger category.</typeparam>
public class SimpleLogger<T> : SimpleLogger, ISimpleLogger<T>
{
    /// <summary>
    /// Creates a new simple logger using the type name as the category.
    /// </summary>
    public SimpleLogger(IEnumerable<ILogSink>? sinks = null)
        : base(typeof(T).FullName ?? typeof(T).Name, sinks) { }

    /// <summary>
    /// Creates a new simple logger with a single sink.
    /// </summary>
    public SimpleLogger(ILogSink sink)
        : base(typeof(T).FullName ?? typeof(T).Name, [sink]) { }
}
