using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Postgres;

// A transaction is open exactly while it is its connection's current transaction; the connection does the work.
[Experimental("DRDATA001")]
internal sealed class PostgresTransaction(PostgresConnection connection) : DatabaseTransaction
{
    public override ValueTask CommitAsync(CancellationToken cancellationToken = default) =>
        connection.EndTransactionAsync(this, commit: true, cancellationToken);

    public override ValueTask RollbackAsync(CancellationToken cancellationToken = default) =>
        connection.EndTransactionAsync(this, commit: false, cancellationToken);

    // A broken or closed connection has nothing left to roll back: the server ends the transaction with the session.
    public override ValueTask DisposeAsync()
    {
        if (!ReferenceEquals(connection.Transaction, this))
        {
            return ValueTask.CompletedTask;
        }

        if (connection.IsBroken || connection.IsClosed)
        {
            connection.ForgetTransaction();
            return ValueTask.CompletedTask;
        }

        return connection.EndTransactionAsync(this, commit: false, CancellationToken.None);
    }
}
