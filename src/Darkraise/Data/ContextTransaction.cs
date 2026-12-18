using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>A user transaction: it holds its rented connection until it is committed, rolled back or disposed.</summary>
[Experimental("DRDATA001")]
internal sealed class ContextTransaction(ContextConnection owner, DatabaseConnection connection, DatabaseTransaction transaction)
    : IDbContextTransaction
{
    /// <summary>The prefix of the save savepoints' names, which a user's savepoint name cannot begin with.</summary>
    public const string ReservedPrefix = "darkraise_save_";

    /// <summary>The prefix of the names a user's savepoints get where the dialect numbers them.</summary>
    private const string NumberedPrefix = "darkraise_user_";

    // Each user savepoint's name and the identifier the server knows it by.
    private readonly List<(string Name, string Identifier)> savepoints = [];

    private int userSavepoints;

    public ContextConnection Owner => owner;

    public DatabaseConnection Connection => connection;

    public DatabaseTransaction Transaction => transaction;

    public int SavepointCounter { get; set; }

    public string? PendingRelease { get; set; }

    /// <summary>
    /// Leaves the release of <paramref name="savepoint"/> to the next command, where the server releases savepoints.
    /// </summary>
    public void LeaveRelease(string savepoint) => PendingRelease = Dialect.ReleasesSavepoints ? savepoint : null;

    public Exception? FailedCause { get; set; }

    public Exception? FailedRollback { get; set; }

    public bool Ended { get; private set; }

    public bool Committed { get; private set; }

    /// <summary>
    /// The names of the live user savepoints, in creation order; a name may be held more than once unless the dialect's
    /// savepoint replaces its name.
    /// </summary>
    public IReadOnlyList<string> Savepoints => [.. savepoints.Select(savepoint => savepoint.Name)];

    public bool SupportsSavepoints => Dialect.SupportsSavepoints;

    private SqlDialect Dialect => owner.Context.Options.Provider!.Dialect;

    // 1 while a disposal is deferred; the disposer and the stream's end each take it with an exchange (see DeferDisposal).
    private int deferred;

    /// <summary>Records in the current attempt of the retrying strategy that a save of this transaction was accepted.</summary>
    public void RecordAcceptedSave()
    {
        if (ExecutionAttempt.Current.Value is { Ended: false } attempt)
            attempt.Accepted(this);
    }

    /// <summary>Takes the next save's savepoint name, <c>darkraise_save_&lt;n&gt;</c>, n from 1.</summary>
    public string NextSavepoint() => $"{ReservedPrefix}{++SavepointCounter}";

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

    public async Task CreateSavepointAsync(string name, CancellationToken cancellationToken = default)
    {
        const string Operation = nameof(CreateSavepointAsync);
        CheckName(name);
        ThrowIfEnded();
        ThrowIfFailed();
        ConcurrencyDetector.Scope scope = owner.Context.StateManager.EnterAsyncOperation(Operation);
        try
        {
            // Through the releasing view, so a pending save release travels ahead of the savepoint in its round trip.
            DatabaseConnection view = await owner.RentAsync(Operation, cancellationToken).ConfigureAwait(false);
            string identifier = Dialect.NumbersUserSavepoints ? $"{NumberedPrefix}{++userSavepoints}" : Dialect.Quote(name);
            await view.CreateCommand(Dialect.CreateSavepoint(identifier)).ExecuteAsync(cancellationToken).ConfigureAwait(false);
            if (Dialect.SavepointReplacesItsName)
                savepoints.RemoveAll(savepoint => savepoint.Name == name);
            savepoints.Add((name, identifier));
        }
        finally
        {
            scope.Dispose();
            await owner.Context.LeaveAsync().ConfigureAwait(false);
        }
    }

    public Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken = default) =>
        EndSavepointAsync(name, release: false, nameof(RollbackToSavepointAsync), cancellationToken);

    public Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken = default) =>
        EndSavepointAsync(name, release: true, nameof(ReleaseSavepointAsync), cancellationToken);

    // A rollback is accepted on a transaction a save marked failed: it is the command that recovers it (spec §3.8).
    private async Task EndSavepointAsync(string name, bool release, string operation, CancellationToken cancellationToken)
    {
        CheckName(name);
        ThrowIfEnded();
        if (release)
            ThrowIfFailed();
        ConcurrencyDetector.Scope scope = owner.Context.StateManager.EnterAsyncOperation(operation);
        try
        {
            owner.Context.Hold.ThrowIfHeld(operation);
            int index = savepoints.FindLastIndex(savepoint => savepoint.Name == name);
            if (index < 0)
                throw new InvalidOperationException("The transaction holds no savepoint with that name.");
            string identifier = savepoints[index].Identifier;
            // The driver writes nothing for a token cancelled before its write, so the statement is sent only past this check.
            cancellationToken.ThrowIfCancellationRequested();
            if (release && !Dialect.ReleasesSavepoints && !transaction.IsLost)
            {
                Forget(index, release);
                return;
            }
            // Where a release has no statement, a lost transaction still refuses it: its driver refuses any text.
            string text =
                release && Dialect.ReleasesSavepoints
                    ? Dialect.ReleaseSavepoint(identifier)
                    : Dialect.RollbackToSavepoint(identifier);
            try
            {
                // On the transaction's own connection, not the releasing view: an aborted transaction accepts ROLLBACK TO
                // alone, and the statement destroys the pending save savepoint a release ahead of it would name.
                await connection.CreateCommand(text).ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DatabaseServerException)
            {
                // The server answered with an error, so the statement did not run.
                throw;
            }
            catch
            {
                // Sent, and the answer was not read: the server may have run it. Dropping a name it still has only turns a
                // later call into a refusal, while keeping one it destroyed would let that call abort the transaction.
                Forget(index, release);
                throw;
            }
            Forget(index, release);
            if (!release)
            {
                FailedCause = null;
                FailedRollback = null;
            }
        }
        finally
        {
            scope.Dispose();
            await owner.Context.LeaveAsync().ConfigureAwait(false);
        }
    }

    // What the statement destroys on the server: the user savepoints newer than the one named, that one too for a release,
    // and the last save's savepoint, which is newer than every user savepoint.
    private void Forget(int index, bool release)
    {
        int first = release ? index : index + 1;
        savepoints.RemoveRange(first, savepoints.Count - first);
        PendingRelease = null;
    }

    private void CheckName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0)
            throw new ArgumentException("A savepoint name cannot be empty.", nameof(name));
        if (name.Contains('\0', StringComparison.Ordinal))
            throw new ArgumentException("A savepoint name cannot hold a NUL character.", nameof(name));
        if (name.StartsWith(ReservedPrefix, StringComparison.Ordinal))
            throw new ArgumentException($"Savepoint names beginning '{ReservedPrefix}' are reserved.", nameof(name));
        if (Dialect.NumbersUserSavepoints)
            return;
        StoreTypeMapping mapping = owner.Context.Options.Provider!.Mapping;
        if (mapping.IdentifierLength(name) > mapping.MaxIdentifierLength)
            throw new ArgumentException(
                $"A savepoint name is at most {mapping.MaxIdentifierLength} "
                    + (mapping.IdentifiersCountCharacters ? "characters" : "UTF-8 bytes")
                    + " on this provider.",
                nameof(name)
            );
    }

    // A failed rollback is logged and not thrown: in an await using it would replace the exception that ended the body.
    public async ValueTask DisposeAsync()
    {
        try
        {
            await DisposeOrThrowAsync().ConfigureAwait(false);
        }
        catch (DatabaseException error)
        {
            LogFailedRollback("Disposing the transaction rolled it back", error);
        }
    }

    /// <summary>
    /// <see cref="DisposeAsync"/> for an owner that handles a failed rollback itself. The driver's disposal rolls an open
    /// transaction back, or forgets one its broken connection already ended.
    /// </summary>
    internal async ValueTask DisposeOrThrowAsync()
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
            LogFailedRollback("Disposing the transaction after the stream that held its connection ended rolled it back", error);
        }
    }

    private void LogFailedRollback(string what, DatabaseException error) =>
        owner.Context.Options.Logger?.Warning(
            $"{what}, and the rollback failed ({error.GetType().Name}); the connection was returned, and the database rolls "
                + "back a transaction whose connection ends.",
            error
        );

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
