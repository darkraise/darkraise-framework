using System.Data;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Pooling;

namespace Darkraise.Data.Drivers.SqlServer;

// How the pool opens and closes a SQL Server connection (architecture §3.9). Every returned connection counts as idle
// and none as broken unless its socket broke.
[Experimental("DRDATA001")]
internal sealed class SqlServerPoolDriver(SqlServerSourceOptions options, string poolName)
    : PooledConnectionDriver<SqlServerConnection>
{
    public override string PoolName => poolName;

    public override async ValueTask<SqlServerConnection> OpenAsync(CancellationToken cancellationToken) =>
        await SqlServerConnection.OpenAsync(options, cancellationToken).ConfigureAwait(false);

    public override bool IsIdle(SqlServerConnection connection) => true;

    public override ValueTask<bool> ResetAsync(SqlServerConnection connection) => ValueTask.FromResult(true);

    public override bool IsBroken(SqlServerConnection connection, [NotNullWhen(true)] out string? reason)
    {
        reason = connection.IsBroken ? "the connection broke" : null;
        return reason is not null;
    }

    public override ValueTask CloseAsync(SqlServerConnection connection) => connection.DisposeAsync();
}

// One rent of a pooled connection: what OpenConnectionAsync returns with Pooling on. Disposing it gives the connection
// back once; a second dispose does nothing, and the lease refuses further use.
[Experimental("DRDATA001")]
internal sealed class SqlServerLease(SqlServerConnection connection, ConnectionPool<SqlServerConnection> pool)
    : DatabaseConnection
{
    private int _returned;

    internal SqlServerConnection Connection => connection;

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

    internal override ValueTask<long> ExecuteScriptAsync(string sql, CancellationToken cancellationToken)
    {
        CheckOpen();
        return connection.ExecuteScriptAsync(sql, cancellationToken);
    }

    public override ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _returned, 1) == 0)
        {
            pool.Return(connection);
        }

        return ValueTask.CompletedTask;
    }

    private void CheckOpen() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _returned) != 0, this);
}
