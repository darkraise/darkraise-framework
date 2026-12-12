using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.SqlServer;

// An explicit driver transaction (spec §3.4 Transactions). The begin request has run; the transaction is alive while the
// connection's descriptor is the one the begin request's ENVCHANGE gave and no unasked commit, rollback or end arrived
// since (TransactionState). Every end request turns implicit transactions off and restores READ COMMITTED when a level
// was set before its COMMIT or ROLLBACK, so a descriptor of 0 afterwards proves the SETs ran. The transaction is open
// exactly while it is its connection's transaction.
[Experimental("DRDATA001")]
internal sealed class SqlServerTransaction : DatabaseTransaction
{
    private const string ImplicitOff = "SET IMPLICIT_TRANSACTIONS OFF; ";
    private const string RestoreLevel = "SET TRANSACTION ISOLATION LEVEL READ COMMITTED; ";

    private readonly SqlServerConnection _connection;
    private readonly string _commit;
    private readonly string _rollback;

    internal SqlServerTransaction(SqlServerConnection connection, bool levelSet)
    {
        _connection = connection;
        _commit = CommitRequest(levelSet);
        _rollback = RollbackRequest(levelSet);
    }

    // The rollback request this transaction ends with: it restores READ COMMITTED when the begin request set a level.
    internal string RollbackSql => _rollback;

    internal TransactionState State { get; } = new();

    internal override bool IsLost => State.State != TransactionState.Lost.None;

    // The begin request: the one-statement SET TRANSACTION when a level is asked for, BEGIN TRANSACTION, then implicit
    // transactions on, in that order (with implicit transactions on first, BEGIN TRANSACTION would nest).
    internal static string BeginRequest(string? level) =>
        level is null
            ? "BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON"
            : $"SET TRANSACTION ISOLATION LEVEL {level}; BEGIN TRANSACTION; SET IMPLICIT_TRANSACTIONS ON";

    internal static string CommitRequest(bool levelSet) =>
        (levelSet ? ImplicitOff + RestoreLevel : ImplicitOff) + "COMMIT TRANSACTION";

    internal static string RollbackRequest(bool levelSet) =>
        (levelSet ? ImplicitOff + RestoreLevel : ImplicitOff) + "IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION";

    // Success is a commit ENVCHANGE in the commit request's response. Without one (a caller's nested BEGIN TRANSACTION
    // left @@TRANCOUNT above 1, or the COMMIT failed) the rollback request follows and nothing was committed.
    public override async ValueTask CommitAsync(CancellationToken cancellationToken = default)
    {
        CheckCurrent();
        if (IsLost)
        {
            throw State.CommitFailure(_connection.Options);
        }

        // A request refused before it is sent (an open reader, a cancelled token) leaves the transaction open.
        _connection.CheckRequestReady(cancellationToken);
        _connection.EndTransaction(this);
        DriverResult result = await _connection.RunDriverRequestAsync(_commit, cancellationToken).ConfigureAwait(false);
        if (result.Committed)
        {
            // Committed even when a timeout or the token raced the commit (spec §3.4 Commit).
            await _connection.SettleEndAsync(_rollback).ConfigureAwait(false);
            return;
        }

        await _connection.SettleEndAsync(_rollback, force: true).ConfigureAwait(false);
        if (result.Interrupted is { } interrupted)
        {
            throw interrupted;
        }

        DatabaseServerException? error = result.Error is { } token
            ? ServerErrors.ToException(token, _connection.Options, null)
            : null;
        throw new DatabaseException(
            error is null
                ? "Nothing was committed: the COMMIT did not end the transaction, because a BEGIN TRANSACTION of the caller's left @@TRANCOUNT above 1; the transaction was rolled back."
                : $"Nothing was committed: the COMMIT failed ({error.Message}); the transaction was rolled back.",
            isTransient: false,
            outcomeUnknown: false,
            error
        );
    }

    public override async ValueTask RollbackAsync(CancellationToken cancellationToken = default)
    {
        CheckCurrent();
        await RollbackCoreAsync(cancellationToken).ConfigureAwait(false);
    }

    // A broken or closed connection has nothing left to roll back: the server ended the transaction with the session.
    public override async ValueTask DisposeAsync()
    {
        if (!_connection.IsCurrent(this))
        {
            return;
        }

        if (_connection.IsBroken)
        {
            _connection.EndTransaction(this);
            return;
        }

        await RollbackCoreAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async ValueTask RollbackCoreAsync(CancellationToken cancellationToken)
    {
        _connection.CheckRequestReady(cancellationToken);
        _connection.EndTransaction(this);
        DriverResult result = await _connection.RunDriverRequestAsync(_rollback, cancellationToken).ConfigureAwait(false);
        await _connection.SettleEndAsync(_rollback, force: result.Interrupted is not null).ConfigureAwait(false);
        if (result.Interrupted is { } interrupted)
        {
            throw interrupted;
        }

        if (result.Error is { } error)
        {
            throw ServerErrors.ToException(error, _connection.Options, null);
        }
    }

    private void CheckCurrent()
    {
        if (!_connection.IsCurrent(this))
        {
            throw new InvalidOperationException("The transaction was already committed or rolled back.");
        }
    }
}
