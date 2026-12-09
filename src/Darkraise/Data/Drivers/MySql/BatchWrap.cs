using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// The driver's own transaction around a batch of two or more statements outside an explicit transaction (spec §3.4):
// SET autocommit=0 and START TRANSACTION lead the execute write, and once every answer is read one closing write
// commits (COMMIT, ROLLBACK, SET autocommit=1: the ROLLBACK discards a transaction a failed COMMIT left) or rolls back
// (ROLLBACK, SET autocommit=1). MySQL runs every pipelined statement even after one fails, so the wrap is what makes a
// batch all-or-nothing for DML. A statement whose OK packet lacks SERVER_STATUS_IN_TRANS committed implicitly (DDL, a
// raw COMMIT), so part of the batch may stand whatever the closing write does.
[Experimental("DRDATA001")]
internal sealed class BatchWrap
{
    internal const string DisableAutocommit = "SET autocommit=0";
    internal const string StartTransaction = "START TRANSACTION";
    internal const string Commit = "COMMIT";
    internal const string Rollback = "ROLLBACK";
    internal const string RestoreAutocommit = "SET autocommit=1";

    // The answers the prefix adds to the execute write.
    internal const int PrefixAnswers = 2;

    // A statement of the batch committed implicitly.
    internal bool CommittedImplicitly { get; private set; }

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
    internal void Observe(OkPacket ok)
    {
        if ((ok.StatusFlags & ServerStatus.InTransaction) == 0)
        {
            CommittedImplicitly = true;
        }
    }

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
        connection.Wrap = null;
        ErrPacket? committed = null;
        ErrPacket? rolledBack;
        ErrPacket? restored;
        try
        {
            connection.BeginWrite();
            if (commit)
            {
                connection.WriteQuery(Commit);
            }

            connection.WriteQuery(Rollback);
            connection.WriteQuery(RestoreAutocommit);
            // A committing write that stops part way may have delivered the COMMIT whole, so its outcome is unknown.
            await connection
                .SendWrittenAsync(commit ? 3 : 2, prepares: 0, several: commit, cancellationToken)
                .ConfigureAwait(false);
            if (commit)
            {
                committed = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
            }

            rolledBack = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
            restored = (await connection.ReadAnswerAsync(null, cancellationToken).ConfigureAwait(false)).Error;
        }
        catch (Exception e) when (e is DatabaseConnectionException or DatabaseProtocolException or OperationCanceledException)
        {
            connection.Break();
            throw;
        }

        if ((rolledBack ?? restored) is not null)
        {
            connection.Break();
        }

        if (committed is not null)
        {
            throw connection.ServerError(committed, statementIndex: null, CommittedImplicitly);
        }

        return rolledBack ?? restored;
    }
}
