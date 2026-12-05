using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>A user transaction: it holds its rented connection until it is committed, rolled back or disposed.</summary>
[Experimental("DRDATA001")]
internal sealed class ContextTransaction(ContextConnection owner, DatabaseConnection connection, DatabaseTransaction transaction)
    : IDbContextTransaction
{
    public ContextConnection Owner => owner;

    public DatabaseConnection Connection => connection;

    public DatabaseTransaction Transaction => transaction;

    public int SavepointCounter { get; set; }

    public string? PendingRelease { get; set; }

    public Exception? FailedCause { get; set; }

    public Exception? FailedRollback { get; set; }

    public bool Ended { get; private set; }

    public bool Committed { get; private set; }

    // 1 while a disposal is deferred; the disposer and the stream's end each take it with an exchange (see DeferDisposal).
    private int deferred;

    /// <summary>Records in the current attempt of the retrying strategy that a save of this transaction was accepted.</summary>
    public void RecordAcceptedSave()
    {
        if (ExecutionAttempt.Current.Value is { Ended: false } attempt)
            attempt.Accepted(this);
    }

    /// <summary>Takes the next save's savepoint name, <c>darkraise_save_&lt;n&gt;</c>, n from 1.</summary>
    public string NextSavepoint() => $"darkraise_save_{++SavepointCounter}";

    /// <summary>Refuses an operation once a save's savepoint rollback failed (spec §3.6).</summary>
    /// <exception cref="InvalidOperationException">The transaction is marked failed.</exception>
    public void ThrowIfFailed()
    {
        if (FailedCause is { } cause)
        {
            string rollback = FailedRollback is { } failed ? $" ({failed.GetType().Name}: {failed.Message})" : "";
            throw new InvalidOperationException(
                $"The transaction can only be rolled back or disposed: a save in it failed ({cause.GetType().Name}: "
                    + $"{cause.Message}), and rolling that save back to its savepoint failed too{rollback}, so what the "
                    + "transaction holds is unknown.",
                cause
            );
        }
    }

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        ConcurrencyDetector.Scope scope = owner.Context.StateManager.EnterAsyncOperation(nameof(CommitAsync));
        try
        {
            ThrowIfEnded();
            ThrowIfFailed();
            owner.Context.Hold.ThrowIfHeld(nameof(CommitAsync));
            try
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                Committed = true;
            }
            finally
            {
                await EndAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            scope.Dispose();
            await owner.Context.LeaveAsync().ConfigureAwait(false);
        }
    }

    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        ConcurrencyDetector.Scope scope = owner.Context.StateManager.EnterAsyncOperation(nameof(RollbackAsync));
        try
        {
            ThrowIfEnded();
            owner.Context.Hold.ThrowIfHeld(nameof(RollbackAsync));
            try
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await EndAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            scope.Dispose();
            await owner.Context.LeaveAsync().ConfigureAwait(false);
        }
    }

    // The driver's disposal rolls an open transaction back, or forgets one its broken connection already ended.
    public async ValueTask DisposeAsync()
    {
        if (Ended || DeferDisposal())
            return;
        await DisposeCoreAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Defers the disposal while an open stream holds the context's connection, rather than sending ROLLBACK under its
    /// reader (spec §3.9, R15): logs W2 once, records the deferral and returns true; returns false when no stream holds it.
    /// </summary>
    internal bool DeferDisposal()
    {
        if (!owner.Context.Hold.IsHeld)
            return false;
        if (Interlocked.Exchange(ref deferred, 1) == 0)
            owner.Context.Options.Logger?.Warning(DbContext.StreamHoldsConnection("the transaction"));
        // The stream releases the hold before it takes the deferral, as the context's disposal is ordered: when the hold
        // is gone now, either the stream's end has taken the deferral, or this disposer takes it back and disposes.
        return owner.Context.Hold.IsHeld || Interlocked.Exchange(ref deferred, 0) == 0;
    }

    /// <summary>
    /// Completes a deferred disposal once the stream has released the connection: rolls back and ends the transaction,
    /// returning its connection. A failed rollback is logged at Warning and not thrown: the caller disposed the transaction
    /// earlier and is ending a stream now. Does nothing when no disposal was deferred.
    /// </summary>
    internal async ValueTask CompleteDeferredDisposalAsync()
    {
        if (Ended || Interlocked.Exchange(ref deferred, 0) == 0)
            return;
        try
        {
            await DisposeCoreAsync().ConfigureAwait(false);
        }
        catch (DatabaseException error)
        {
            owner.Context.Options.Logger?.Warning(
                $"Disposing the transaction after the stream that held its connection ended rolled it back, and the rollback "
                    + $"failed ({error.GetType().Name}); the connection was returned, and PostgreSQL rolls back a transaction "
                    + "whose connection ends.",
                error
            );
        }
    }

    private async ValueTask DisposeCoreAsync()
    {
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
        PendingRelease = null;
        await owner.EndTransactionAsync(this).ConfigureAwait(false);
    }
}
