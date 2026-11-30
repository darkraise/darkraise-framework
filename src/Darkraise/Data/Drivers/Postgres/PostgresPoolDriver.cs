using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Pooling;

namespace Darkraise.Data.Drivers.Postgres;

// How the pool opens, brings to idle, checks and closes a PostgreSQL connection (architecture §3.9, spec §3.4). The
// state reset is not a round trip here: a return marks the connection, and its next command carries the reset.
[Experimental("DRDATA001")]
internal sealed class PostgresPoolDriver(PostgresSource source, string poolName) : PooledConnectionDriver<PostgresConnection>
{
    public override string PoolName => poolName;

    public override async ValueTask<PostgresConnection> OpenAsync(CancellationToken cancellationToken) =>
        await PostgresConnection.OpenAsync(source.Options, source.Resolver, cancellationToken).ConfigureAwait(false);

    public override bool IsIdle(PostgresConnection connection) => connection.IsIdle;

    public override ValueTask<bool> ResetAsync(PostgresConnection connection) => connection.ReturnToIdleAsync();

    public override bool IsBroken(PostgresConnection connection, [NotNullWhen(true)] out string? reason) =>
        connection.Unusable(out reason);

    public override ValueTask CloseAsync(PostgresConnection connection) => connection.DisposeAsync();
}
