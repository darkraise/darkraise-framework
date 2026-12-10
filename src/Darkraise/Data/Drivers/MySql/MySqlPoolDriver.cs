using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using Darkraise.Data.Drivers.Pooling;

namespace Darkraise.Data.Drivers.MySql;

// How the pool opens, brings to idle, checks and closes a MySQL connection (architecture §3.9, spec §3.5). The state
// reset is not a round trip at return: a return marks the connection, and its next command carries the reset.
[Experimental("DRDATA001")]
internal sealed class MySqlPoolDriver(MySqlSource source, string poolName) : PooledConnectionDriver<MySqlConnection>
{
    private const string PoolNameTag = "db.client.connection.pool.name";
    private const string KindTag = "kind";

    private Counter<long>? _resets;

    public override string PoolName => poolName;

    // C-11: the reset counter lives on the pool's own meter, which exists only once the pool does.
    internal void UseMeter(Meter meter) =>
        _resets = meter.CreateCounter<long>(
            "darkraise.data.connection.resets",
            "{reset}",
            "The number of session state resets, by kind (clean or full)."
        );

    // Counts one state reset. Under spec §3.5's fallback every reset sends COM_RESET_CONNECTION, so the kind is always
    // full; the clean kind has no reset left to count.
    internal void CountReset() =>
        _resets?.Add(
            1,
            new KeyValuePair<string, object?>(PoolNameTag, poolName),
            new KeyValuePair<string, object?>(KindTag, "full")
        );

    public override async ValueTask<MySqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        MySqlConnection connection = await MySqlConnection
            .OpenAsync(source.Options, source.Resolver, cancellationToken)
            .ConfigureAwait(false);
        connection.PoolDriver = this;
        return connection;
    }

    public override bool IsIdle(MySqlConnection connection) => connection.IsIdle;

    public override ValueTask<bool> ResetAsync(MySqlConnection connection) => connection.ReturnToIdleAsync();

    public override bool IsBroken(MySqlConnection connection, [NotNullWhen(true)] out string? reason) =>
        connection.Unusable(out reason);

    public override ValueTask CloseAsync(MySqlConnection connection) => connection.DisposeAsync();
}
