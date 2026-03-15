namespace Darkraise.Logging;

/// <summary>
/// Defines an enricher that adds properties to log events.
/// Implement this interface to automatically add contextual data (machine name, thread ID, etc.).
/// </summary>
public interface ILogEnricher
{
    /// <summary>
    /// Enriches a log event by adding properties.
    /// </summary>
    /// <param name="logEvent">The log event to enrich.</param>
    /// <returns>The enriched log event (may be the same instance or a new one).</returns>
    LogEvent Enrich(LogEvent logEvent);
}

/// <summary>
/// An enricher that conditionally enriches based on log level or other criteria.
/// </summary>
public interface IConditionalLogEnricher : ILogEnricher
{
    /// <summary>
    /// Determines whether this enricher should process the given log event.
    /// </summary>
    /// <param name="logEvent">The log event to check.</param>
    /// <returns>True if this enricher should process the event; otherwise false.</returns>
    bool ShouldEnrich(LogEvent logEvent);
}
