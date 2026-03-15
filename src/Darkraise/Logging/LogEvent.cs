namespace Darkraise.Logging;

/// <summary>
/// Represents a single log event with all associated data.
/// </summary>
public sealed class LogEvent
{
    /// <summary>
    /// Gets the time at which the event occurred.
    /// </summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Gets the severity level of the event.
    /// </summary>
    public LogLevel Level { get; init; }

    /// <summary>
    /// Gets the message template describing the event.
    /// </summary>
    public string MessageTemplate { get; init; } = string.Empty;

    /// <summary>
    /// Gets the rendered message.
    /// </summary>
    public string RenderedMessage { get; init; } = string.Empty;

    /// <summary>
    /// Gets the exception associated with the event, if any.
    /// </summary>
    public Exception? Exception { get; init; }

    /// <summary>
    /// Gets the source context (typically the logger category name).
    /// </summary>
    public string? SourceContext { get; init; }

    /// <summary>
    /// Gets the event ID.
    /// </summary>
    public int EventId { get; init; }

    /// <summary>
    /// Gets the event name.
    /// </summary>
    public string? EventName { get; init; }

    /// <summary>
    /// Gets the properties attached to this event.
    /// </summary>
    public IReadOnlyList<LogEventProperty> Properties { get; init; } = [];

    /// <summary>
    /// Gets the trace ID for distributed tracing correlation.
    /// </summary>
    public string? TraceId { get; init; }

    /// <summary>
    /// Gets the span ID for distributed tracing correlation.
    /// </summary>
    public string? SpanId { get; init; }

    /// <summary>
    /// Gets the parent span ID for distributed tracing correlation.
    /// </summary>
    public string? ParentSpanId { get; init; }

    /// <summary>
    /// Creates a new LogEvent with an additional property.
    /// </summary>
    /// <param name="name">The property name.</param>
    /// <param name="value">The property value.</param>
    /// <returns>A new LogEvent with the added property.</returns>
    public LogEvent WithProperty(string name, object? value)
    {
        var properties = new List<LogEventProperty>(Properties)
        {
            new(name, value)
        };

        return new LogEvent
        {
            Timestamp = Timestamp,
            Level = Level,
            MessageTemplate = MessageTemplate,
            RenderedMessage = RenderedMessage,
            Exception = Exception,
            SourceContext = SourceContext,
            EventId = EventId,
            EventName = EventName,
            Properties = properties,
            TraceId = TraceId,
            SpanId = SpanId,
            ParentSpanId = ParentSpanId
        };
    }

    /// <summary>
    /// Creates a new LogEvent with additional properties.
    /// </summary>
    /// <param name="additionalProperties">The properties to add.</param>
    /// <returns>A new LogEvent with the added properties.</returns>
    public LogEvent WithProperties(IEnumerable<LogEventProperty> additionalProperties)
    {
        var properties = new List<LogEventProperty>(Properties);
        properties.AddRange(additionalProperties);

        return new LogEvent
        {
            Timestamp = Timestamp,
            Level = Level,
            MessageTemplate = MessageTemplate,
            RenderedMessage = RenderedMessage,
            Exception = Exception,
            SourceContext = SourceContext,
            EventId = EventId,
            EventName = EventName,
            Properties = properties,
            TraceId = TraceId,
            SpanId = SpanId,
            ParentSpanId = ParentSpanId
        };
    }
}
