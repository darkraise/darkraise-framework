using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// An explicit transaction (spec §3.4 Transactions). Beginning it writes nothing: SET autocommit=0, the one-shot
// SET TRANSACTION ISOLATION LEVEL (never the SESSION form, so no later transaction or renter inherits the level) and
// START TRANSACTION lead the write of its first command. CommitAsync writes COMMIT, ROLLBACK and SET autocommit=1 in
// one write, the wrap's committing close; RollbackAsync writes ROLLBACK and SET autocommit=1. A transaction the server
// rolled back or the caller ended (TransactionState) refuses commands and the commit until RollbackAsync. It is open
// exactly while it is its connection's transaction.
[Experimental("DRDATA001")]
internal sealed class MySqlTransaction : DatabaseTransaction
{
    private const string StartTransaction = "START TRANSACTION";
    private const string Probe = "DO 0";

    private readonly MySqlConnection _connection;
    private readonly string[] _prefix;

    internal MySqlTransaction(MySqlConnection connection, string? isolation, bool rollbackOnTimeout)
    {
        _connection = connection;
        _prefix = isolation is null
            ? [BatchWrap.DisableAutocommit, StartTransaction]
            : [BatchWrap.DisableAutocommit, isolation, StartTransaction];
        State = new TransactionState(rollbackOnTimeout);
    }

    internal TransactionState State { get; }

    internal override bool IsLost => State.State != TransactionState.Lost.None;

    // The prefix has not been sent: no command has run in the transaction yet.
    internal bool PrefixPending { get; private set; } = true;

    internal int PrefixAnswers => _prefix.Length;

    public override ValueTask CommitAsync(CancellationToken cancellationToken = default) =>
        EndAsync(commit: true, cancellationToken);

    public override ValueTask RollbackAsync(CancellationToken cancellationToken = default) =>
        EndAsync(commit: false, cancellationToken);

    // A broken or closed connection has nothing left to roll back: the server ended the transaction with the session.
    public override ValueTask DisposeAsync()
    {
        if (!ReferenceEquals(_connection.Transaction, this))
        {
            return ValueTask.CompletedTask;
        }

        if (_connection.IsBroken || _connection.IsClosed)
        {
            _connection.ForgetTransaction();
            return ValueTask.CompletedTask;
        }

        return EndAsync(commit: false, CancellationToken.None);
    }

    // Appends the prefix to the pending write, ahead of the transaction's first command.
    internal void WritePrefix()
    {
        foreach (string statement in _prefix)
        {
            _connection.WriteQuery(statement);
        }
    }

    // Reads the prefix's answers once its write is sent. MySQL runs the statements behind a failed prefix statement in
    // autocommit or outside the transaction, so their effect is unknown: the connection breaks.
    internal async ValueTask ReadPrefixAsync(CancellationToken cancellationToken)
    {
        PrefixPending = false;
        ErrPacket? failed = null;
        string? statement = null;
        foreach (string sent in _prefix)
        {
            MySqlConnection.Answer answer = await _connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false);
            if (answer.Error is not null && failed is null)
            {
                failed = answer.Error;
                statement = sent;
            }
        }

        if (failed is not null)
        {
            _connection.Break();
            throw new DatabaseConnectionException(
                $"The transaction's {statement} failed ({ServerErrors.Describe(failed)}); the statements behind it ran outside the transaction, so their outcome is unknown and the connection is closed.",
                isTransient: false,
                outcomeUnknown: true,
                _connection.ServerError(failed, statementIndex: null)
            );
        }
    }

    // A transaction whose prefix was never sent ends without a round trip. Otherwise the write ends it whatever its
    // outcome: a failed COMMIT leaves the transaction to the ROLLBACK behind it, and a lost write breaks the connection.
    private async ValueTask EndAsync(bool commit, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(_connection.Transaction, this))
        {
            throw new InvalidOperationException("The transaction was already committed or rolled back.");
        }

        if (PrefixPending)
        {
            _connection.ForgetTransaction();
            return;
        }

        _connection.CheckReady();
        _connection.BeginCommand();
        if (commit)
        {
            if (State.Unsettled is int failed)
            {
                await ProbeAsync(failed, cancellationToken).ConfigureAwait(false);
            }

            if (State.State != TransactionState.Lost.None)
            {
                throw State.CommitFailure();
            }
        }

        _connection.ForgetTransaction();
        var close = new BatchWrap(_connection.RollbackOnTimeout);
        if (commit)
        {
            await close.CommitAsync(_connection, disposing: false, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await close.CloseAsync(_connection, commit: false, cancellationToken).ConfigureAwait(false);
        }
    }

    // After a caller's error no answer has yet shown whether the transaction survived it, and the COMMIT's own answer
    // cannot tell: a DO 0 asks first, its answer read as the failed statement's.
    private async ValueTask ProbeAsync(int failed, CancellationToken cancellationToken)
    {
        MySqlConnection.Answer answer;
        try
        {
            _connection.BeginWrite();
            _connection.WriteQuery(Probe);
            await _connection.SendWrittenAsync(1, cancellationToken).ConfigureAwait(false);
            answer = await _connection.ReadAnswerAsync(null, 1, failed, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
        {
            _connection.Break();
            throw;
        }

        if (answer.Error is { } error)
        {
            throw _connection.ServerError(error, statementIndex: null);
        }
    }
}
