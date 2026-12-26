using System.Data;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Pooling;

namespace Darkraise.Data.Drivers.Postgres;

// One rent of a pooled connection: what OpenConnectionAsync returns with Pooling on. Disposing it brings the connection
// to idle and gives it back, once: a second dispose, or one after the pool handed the connection to another renter,
// does nothing, and commands created on it no longer run (PostgresConnection.CheckLease).
[Experimental("DRDATA001")]
internal sealed class PostgresLease(PostgresConnection connection, ConnectionPool<PostgresConnection> pool) : DatabaseConnection
{
    private int _returned;

    internal PostgresConnection Connection => connection;

    internal override bool IsBroken => connection.IsBroken;

    public override DatabaseCommand CreateCommand(string sql)
    {
        CheckOpen();
        return connection.CreateCommand(sql);
    }

    public override DatabaseBatch CreateBatch()
    {
        CheckOpen();
        return connection.CreateBatch();
    }

    public override ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    )
    {
        CheckOpen();
        return connection.BeginTransactionAsync(isolationLevel, cancellationToken);
    }

    internal override ValueTask<long> ExecuteScriptAsync(string sql, bool mayCommitUnseen, CancellationToken cancellationToken)
    {
        CheckOpen();
        return connection.ExecuteScriptAsync(sql, mayCommitUnseen, cancellationToken);
    }

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _returned, 1) != 0)
        {
            return;
        }

        try
        {
            await connection.ReturnToIdleAsync().ConfigureAwait(false);
        }
        finally
        {
            // The pool evicts a broken connection and brings any other that is not idle to idle again.
            pool.Return(connection);
        }
    }

    private void CheckOpen() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _returned) != 0, this);
}
