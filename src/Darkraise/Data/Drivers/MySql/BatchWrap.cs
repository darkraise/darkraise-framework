using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// The driver's own transaction around a batch of two or more statements outside an explicit transaction (spec §3.4):
// SET autocommit=0 and START TRANSACTION lead the execute write, and once every answer is read one closing write
// commits (COMMIT, ROLLBACK, SET autocommit=1: the ROLLBACK discards a transaction a failed COMMIT left) or rolls back
// (ROLLBACK, SET autocommit=1). MySQL runs every pipelined statement even after one fails, so the wrap is what makes a
// batch all-or-nothing for DML. A statement whose OK packet lacks SERVER_STATUS_IN_TRANS committed implicitly (DDL, a
// raw COMMIT), so part of the batch may stand whatever the closing write does. A DDL statement commits before it runs,
// so one that then fails ends the wrap's transaction with an ERR, which carries no status: the answers behind it, or a
// DO 0 ahead of the rolling-back write when none follows, settle it as an explicit transaction's are (TransactionState).
[Experimental("DRDATA001")]
internal sealed class BatchWrap(bool rollbackOnTimeout)
{
    internal const string DisableAutocommit = "SET autocommit=0";
    internal const string StartTransaction = "START TRANSACTION";
    internal const string Commit = "COMMIT";
    internal const string Rollback = "ROLLBACK";
    internal const string RestoreAutocommit = "SET autocommit=1";
    internal const string Probe = "DO 0";

    // The answers the prefix adds to the execute write.
    internal const int PrefixAnswers = 2;

    private readonly TransactionState _state = new(rollbackOnTimeout);

    // A statement of the batch committed implicitly, so part of the work may stand.
    internal bool CommittedImplicitly { get; private set; }

    // Part of the batch may stand: a statement committed implicitly, or the transaction ended after a statement failed
    // (a DDL statement that committed before failing, or the error's rollback, which the answers cannot tell apart).
    internal bool MayHaveCommitted =>
        CommittedImplicitly || _state.State is TransactionState.Lost.EndedByCaller or TransactionState.Lost.EndedUnknown;

    // A statement failed and no answer has yet shown whether the transaction survived it.
    internal bool Unsettled => _state.Unsettled is not null;

    // Appends the prefix to the pending write, ahead of the batch's statements.
    internal static void WritePrefix(MySqlConnection connection)
    {
        connection.WriteQuery(DisableAutocommit);
        connection.WriteQuery(StartTransaction);
    }

    // Reads the prefix's answers. MySQL runs the statements behind a failed prefix statement in autocommit or outside the
    // driver's transaction, so their effect is unknown: the connection breaks.
    internal async ValueTask ReadPrefixAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        ErrPacket? disable = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
        ErrPacket? start = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
        if ((disable ?? start) is { } error)
        {
            connection.Break();
            string statement = disable is not null ? DisableAutocommit : StartTransaction;
            throw new DatabaseConnectionException(
                $"The batch's {statement} failed ({ServerErrors.Describe(error)}); the statements behind it ran outside the driver's transaction, so their outcome is unknown and the connection is closed.",
                isTransient: false,
                outcomeUnknown: true,
                connection.ServerError(error, statementIndex: null)
            );
        }

        connection.Wrap = this;
    }

    // Every OK packet of the batch's statements, prefix excluded.
    internal void Observe(OkPacket ok, int index)
    {
        if ((ok.StatusFlags & ServerStatus.InTransaction) == 0)
        {
            CommittedImplicitly = true;
        }

        _state.Answered(ok, index);
    }

    // Every ERR of the batch's statements.
    internal void Failed(int errorNumber, int index) => _state.Failed(errorNumber, index);

    // The committing closing write, once every answer is read without an error. A failed COMMIT surfaces as the server's
    // error. A closing write lost to a broken connection, a timeout or a cancellation may have run the COMMIT, so that
    // failure reports OutcomeUnknown: a caller's cancellation as OperationCanceledException with it inside, the expiry of
    // a reader's drain bound (disposing) as a timeout.
    internal async ValueTask CommitAsync(MySqlConnection connection, bool disposing, CancellationToken cancellationToken)
    {
        try
        {
            await CloseAsync(connection, commit: true, cancellationToken).ConfigureAwait(false);
        }
        catch (DatabaseServerException)
        {
            throw;
        }
        catch (Exception e) when (e is DatabaseException or OperationCanceledException)
        {
            connection.Break();
            const string Lost =
                "The connection was lost while the COMMIT was in flight, so whether the work committed is unknown; the connection is closed.";
            throw e switch
            {
                DatabaseException { OutcomeUnknown: true } => e,
                OperationCanceledException when !disposing => new OperationCanceledException(
                    Lost,
                    new DatabaseConnectionException(Lost, isTransient: false, outcomeUnknown: true, e),
                    cancellationToken
                ),
                OperationCanceledException => new DatabaseTimeoutException(Lost, isTransient: false, outcomeUnknown: true, e),
                DatabaseTimeoutException => new DatabaseTimeoutException(
                    "The COMMIT did not finish within the command timeout, so whether the work committed is unknown; the connection is closed.",
                    isTransient: false,
                    outcomeUnknown: true,
                    e
                ),
                _ => new DatabaseConnectionException(Lost, isTransient: false, outcomeUnknown: true, e),
            };
        }
    }

    // The closing write, once every answer of the batch is read. A failed COMMIT surfaces as the server's error: the
    // server reported it, so nothing was committed beyond what a statement committed implicitly. A failed ROLLBACK or SET autocommit=1 leaves the session's state
    // unknown, so the connection breaks; the batch's own outcome is already settled by then. Returns the error of the
    // refused ROLLBACK or SET autocommit=1, null when both succeeded.
    internal async ValueTask<ErrPacket?> CloseAsync(MySqlConnection connection, bool commit, CancellationToken cancellationToken)
    {
        int? unsettled = commit || CommittedImplicitly ? null : _state.Unsettled;
        ErrPacket? committed = null;
        ErrPacket? rolledBack;
        ErrPacket? restored;
        try
        {
            connection.BeginWrite();
            if (unsettled is not null)
            {
                connection.WriteQuery(Probe);
            }

            if (commit)
            {
                connection.WriteQuery(Commit);
            }

            connection.WriteQuery(Rollback);
            connection.WriteQuery(RestoreAutocommit);
            // A committing write that stops part way may have delivered the COMMIT whole, so its outcome is unknown.
            await connection
                .SendWrittenAsync((commit ? 3 : 2) + (unsettled is null ? 0 : 1), prepares: 0, several: commit, cancellationToken)
                .ConfigureAwait(false);
            if (unsettled is int failed)
            {
                // Read as the failed statement's answer, so the wrap's state sees it; a refused probe settles nothing.
                if (
                    (await connection.ReadAnswerAsync(null, 1, failed, cancellationToken).ConfigureAwait(false)).Error is not null
                )
                {
                    CommittedImplicitly = true;
                }
            }

            connection.Wrap = null;
            if (commit)
            {
                committed = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
            }

            rolledBack = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
            restored = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
        }
        catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
        {
            connection.Wrap = null;
            connection.Break();
            throw;
        }

        if ((rolledBack ?? restored) is { } refused)
        {
            connection.Break(
                $"its {(rolledBack is not null ? Rollback : RestoreAutocommit)} was refused ({ServerErrors.Describe(refused)})"
            );
        }

        if (committed is not null)
        {
            throw connection.ServerError(committed, statementIndex: null, MayHaveCommitted);
        }

        return rolledBack ?? restored;
    }
}
