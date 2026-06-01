using Serilog.Core;
using Serilog.Events;
using DkLogEvent = Darkraise.Logging.LogEvent;
using DkLogLevel = Darkraise.Logging.LogLevel;
using SerilogLogEvent = Serilog.Events.LogEvent;

namespace Darkraise.Logging.Serilog;

/// <summary>
/// Adapts a Darkraise ILogEnricher to work as a Serilog ILogEventEnricher.
/// </summary>
public sealed class SerilogEnricherAdapter : ILogEventEnricher
{
    private readonly ILogEnricher _darkraiseEnricher;

    public SerilogEnricherAdapter(ILogEnricher darkraiseEnricher)
    {
        _darkraiseEnricher = darkraiseEnricher ?? throw new ArgumentNullException(nameof(darkraiseEnricher));
    }

    public void Enrich(SerilogLogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        // Create a temporary Darkraise LogEvent to get enriched properties
        var dkEvent = new DkLogEvent
        {
            Timestamp = logEvent.Timestamp,
            Level = ConvertLevel(logEvent.Level),
            RenderedMessage = logEvent.RenderMessage(),
            Exception = logEvent.Exception,
        };

        var enrichedEvent = _darkraiseEnricher.Enrich(dkEvent);

        // Add the enriched properties to the Serilog event
        foreach (var prop in enrichedEvent.Properties)
        {
            var serilogProp = propertyFactory.CreateProperty(prop.Name, prop.Value);
            logEvent.AddPropertyIfAbsent(serilogProp);
        }
    }

    private static DkLogLevel ConvertLevel(LogEventLevel level) =>
        level switch
        {
            LogEventLevel.Verbose => DkLogLevel.Trace,
            LogEventLevel.Debug => DkLogLevel.Debug,
            LogEventLevel.Information => DkLogLevel.Information,
            LogEventLevel.Warning => DkLogLevel.Warning,
            LogEventLevel.Error => DkLogLevel.Error,
            LogEventLevel.Fatal => DkLogLevel.Critical,
            _ => DkLogLevel.Information,
        };
}
