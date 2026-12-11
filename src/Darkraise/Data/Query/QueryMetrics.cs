using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;

namespace Darkraise.Data.Query;

// The query cache's counters (spec §3.4). Each cache owns its Meter, as each pool does; the model that holds the cache
// lives for the process, so the Meter is never disposed.
[Experimental("DRDATA001")]
internal sealed class QueryMetrics
{
    private const string ContextTag = "db.context.type";

    public QueryMetrics(string contextTypeName, Func<long> hits, Func<long> misses, Func<long> evictions)
    {
        KeyValuePair<string, object?> context = new(ContextTag, contextTypeName);
        Meter = new Meter("Darkraise.Data");
        Meter.CreateObservableCounter(
            "darkraise.data.query.cache_hits",
            () => new Measurement<long>(hits(), context),
            "{query}",
            "The number of queries whose SQL text was found in the cache."
        );
        Meter.CreateObservableCounter(
            "darkraise.data.query.cache_misses",
            () => new Measurement<long>(misses(), context),
            "{query}",
            "The number of queries whose SQL text was translated."
        );
        Meter.CreateObservableCounter(
            "darkraise.data.query.cache_evictions",
            () => new Measurement<long>(evictions(), context),
            "{text}",
            "The number of entries (SQL texts and splice shapes) evicted from the cache."
        );
    }

    public Meter Meter { get; }
}
