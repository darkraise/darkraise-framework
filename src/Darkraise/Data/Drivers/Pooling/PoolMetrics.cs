using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;

namespace Darkraise.Data.Drivers.Pooling;

// The pool's instruments under OpenTelemetry's database client names (spec §3.4). Each pool owns its Meter and disposes
// it with itself, so no static list of pools exists.
[Experimental("DRDATA001")]
internal sealed class PoolMetrics : IDisposable
{
    private const string PoolNameTag = "db.client.connection.pool.name";
    private const string StateTag = "db.client.connection.state";

    private readonly KeyValuePair<string, object?> _pool;
    private readonly Counter<long> _timeouts;
    private readonly Histogram<double> _waitTime;

    public PoolMetrics(string poolName, Func<(int Idle, int Used)> counts, Func<int> pending)
    {
        _pool = new KeyValuePair<string, object?>(PoolNameTag, poolName);
        KeyValuePair<string, object?> idle = new(StateTag, "idle");
        KeyValuePair<string, object?> used = new(StateTag, "used");
        Meter = new Meter("Darkraise.Data");
        Meter.CreateObservableUpDownCounter(
            "db.client.connection.count",
            () =>
            {
                (int idleCount, int usedCount) = counts();
                return new[] { new Measurement<long>(idleCount, _pool, idle), new Measurement<long>(usedCount, _pool, used) };
            },
            "{connection}",
            "The number of connections in each state."
        );
        Meter.CreateObservableUpDownCounter(
            "db.client.connection.pending_requests",
            () => new Measurement<long>(pending(), _pool),
            "{request}",
            "The number of callers waiting for a connection."
        );
        _timeouts = Meter.CreateCounter<long>(
            "db.client.connection.timeouts",
            "{timeout}",
            "The number of waits for a connection that timed out."
        );
        _waitTime = Meter.CreateHistogram<double>(
            "db.client.connection.wait_time",
            "s",
            "The time it took to obtain a connection from the pool."
        );
    }

    public Meter Meter { get; }

    public void TimedOut() => _timeouts.Add(1, _pool);

    public void Waited(TimeSpan elapsed) => _waitTime.Record(elapsed.TotalSeconds, _pool);

    public void Dispose() => Meter.Dispose();
}
