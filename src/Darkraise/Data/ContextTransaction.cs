using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data;

/// <summary>A user transaction: it holds its rented connection until it is committed, rolled back or disposed.</summary>
[Experimental("DRDATA001")]
internal sealed class ContextTransaction(ContextConnection owner, DatabaseConnection connection, DatabaseTransaction transaction)
    : IDbContextTransaction
{
    public DatabaseConnection Connection => connection;

    public DatabaseTransaction Transaction => transaction;

    public int SavepointCounter { get; set; }

    public string? PendingRelease { get; set; }

    public Exception? FailedCause { get; set; }

    public bool Ended { get; private set; }

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfEnded();
        try
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await EndAsync().ConfigureAwait(false);
        }
    }

    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfEnded();
        try
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await EndAsync().ConfigureAwait(false);
        }
    }

    // The driver's disposal rolls an open transaction back, or forgets one its broken connection already ended.
    public async ValueTask DisposeAsync()
    {
        if (Ended)
            return;
        try
        {
            await transaction.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await EndAsync().ConfigureAwait(false);
        }
    }

    private void ThrowIfEnded()
    {
        if (Ended)
            throw new InvalidOperationException("The transaction has already been committed, rolled back or disposed.");
    }

    private async ValueTask EndAsync()
    {
        Ended = true;
        await owner.EndTransactionAsync(this).ConfigureAwait(false);
    }
}
