using System.Diagnostics;
using DkLogEvent = Darkraise.Logging.LogEvent;
using DkLogEventProperty = Darkraise.Logging.LogEventProperty;

namespace Darkraise.Logging.OpenTelemetry;

/// <summary>
/// Enriches log events with OpenTelemetry trace context (TraceId, SpanId).
/// </summary>
public sealed class TraceContextEnricher : ILogEnricher
{
    public DkLogEvent Enrich(DkLogEvent logEvent)
    {
        var activity = Activity.Current;
        if (activity == null)
        {
            return logEvent;
        }

        var properties = new List<DkLogEventProperty>(logEvent.Properties);

        // Add W3C trace context
        if (!string.IsNullOrEmpty(logEvent.TraceId))
        {
            // Already has trace context from the logger
            return logEvent;
        }

        return new DkLogEvent
        {
            Timestamp = logEvent.Timestamp,
            Level = logEvent.Level,
            MessageTemplate = logEvent.MessageTemplate,
            RenderedMessage = logEvent.RenderedMessage,
            Exception = logEvent.Exception,
            SourceContext = logEvent.SourceContext,
            EventId = logEvent.EventId,
            EventName = logEvent.EventName,
            Properties = properties,
            TraceId = activity.TraceId.ToString(),
            SpanId = activity.SpanId.ToString(),
            ParentSpanId = activity.ParentSpanId.ToString(),
        };
    }
}
