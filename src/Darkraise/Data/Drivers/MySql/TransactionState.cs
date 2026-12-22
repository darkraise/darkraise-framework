using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// Whether a driver transaction is still the session's transaction (spec §3.4 Transactions), read from the answers of
// the caller's statements: their error numbers, SERVER_STATUS_IN_TRANS and the transaction-state tracker
// (session_track_transaction_info=STATE). The first lost state detected is kept: in one pipelined batch the statements
// behind a caller's DDL run in a new implicit transaction, which must not reclassify it.
[Experimental("DRDATA001")]
internal sealed class TransactionState(bool rollbackOnTimeout)
{
    private const int Deadlock = 1213;
    private const int LockWaitTimeout = 1205;

    // The tracker's value right after the caller's START TRANSACTION or BEGIN: an explicit transaction that has
    // neither read nor written.
    private const string FreshExplicit = "T_______";

    // The first caller error since the last answer that showed the transaction alive, which the next OK settles.
    private int? _failedAt;

    // The last tracker value seen since the driver's START TRANSACTION, the driver's own answers included.
    private string? _tracked;

    internal enum Lost
    {
        None,
        RolledBackByServer,
        EndedByCaller,
        EndedUnknown,
        Interrupted,
    }

    internal Lost State { get; private set; }

    // The caller statement at which the state was found.
    internal int Index { get; private set; }

    // A caller's error has not yet been followed by an answer that shows whether the transaction survived it.
    internal int? Unsettled => State == Lost.None ? _failedAt : null;

    // A caller statement's error. Only 1213, and 1205 while the server's innodb_rollback_on_timeout is on, are known
    // to roll the whole transaction back; any other leaves the question to the next OK packet.
    internal void Failed(int errorNumber, int index)
    {
        if (State != Lost.None)
        {
            return;
        }

        if (errorNumber == Deadlock || (errorNumber == LockWaitTimeout && rollbackOnTimeout))
        {
            Set(Lost.RolledBackByServer, index);
            return;
        }

        _failedAt ??= index;
    }

    // A caller statement's OK packet. Without an error since the transaction last showed alive, an OK lacking
    // SERVER_STATUS_IN_TRANS, or a tracker value that is no explicit transaction, is the caller's COMMIT, ROLLBACK or
    // DDL; so is a tracker value back at T_______ after one that had read or written, which only the caller's own
    // START TRANSACTION, BEGIN or COMMIT AND CHAIN produces. After an error the same signals cannot tell the error's
    // rollback from a DDL that committed before failing, so the outcome is unknown.
    internal void Answered(OkPacket ok, int index)
    {
        string? tracked = Tracked(ok);
        if (State == Lost.None)
        {
            bool gone =
                (ok.StatusFlags & ServerStatus.InTransaction) == 0
                || (tracked is not null && tracked[0] != 'T')
                || (tracked == FreshExplicit && _tracked is not null && _tracked.AsSpan(1).ContainsAnyExcept('_'));
            if (gone)
            {
                Set(_failedAt is null ? Lost.EndedByCaller : Lost.EndedUnknown, index);
            }
            else
            {
                _failedAt = null;
            }
        }

        _tracked = tracked ?? _tracked;
    }

    // A batch statement stopped by the driver's KILL QUERY while the statements behind it ran: the transaction holds only
    // part of the batch, so it may not commit.
    internal void Interrupt(int index)
    {
        if (State == Lost.None)
        {
            Set(Lost.Interrupted, index);
        }
    }

    // A driver statement's OK packet, whose tracker value is kept for the comparison above.
    internal void Keep(OkPacket ok) => _tracked = Tracked(ok) ?? _tracked;

    // Refuses a command while the transaction is lost.
    internal void Check()
    {
        if (State != Lost.None)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Describe()}. Call RollbackAsync before running another command on this connection."
                )
            );
        }
    }

    // The commit's failure for a lost transaction: rolled back by the server, nothing was committed; ended otherwise,
    // and the work before the end may have been.
    internal DatabaseException CommitFailure() =>
        State is Lost.RolledBackByServer or Lost.Interrupted
            ? new DatabaseException(
                $"{Describe()}, so nothing was committed. Call RollbackAsync to end it.",
                isTransient: false,
                outcomeUnknown: false
            )
            : new DatabaseException(
                $"{Describe()}, so the work before it may have been committed, and anything after it ran outside the transaction. Call RollbackAsync to end it.",
                isTransient: false,
                outcomeUnknown: true
            );

    private string Describe() =>
        State switch
        {
            Lost.RolledBackByServer => string.Create(
                CultureInfo.InvariantCulture,
                $"The transaction was rolled back by the server at statement {Index}"
            ),
            Lost.Interrupted => string.Create(
                CultureInfo.InvariantCulture,
                $"A timeout interrupted the transaction at statement {Index} of a batch, whose later statements still ran"
            ),
            Lost.EndedByCaller => string.Create(
                CultureInfo.InvariantCulture,
                $"The transaction was ended by the caller at statement {Index} (a COMMIT, ROLLBACK, START TRANSACTION, BEGIN or DDL statement)"
            ),
            _ => string.Create(
                CultureInfo.InvariantCulture,
                $"The transaction ended at or before statement {Index} after a statement failed; whether the failure rolled it back or committed it is unknown"
            ),
        };

    private void Set(Lost state, int index)
    {
        State = state;
        Index = index;
    }

    // The packet's transaction-state entry, if it carries one; the last wins.
    private static string? Tracked(OkPacket ok)
    {
        string? value = null;
        foreach (SessionStateEntry entry in ok.SessionState)
        {
            if (entry.Type == SessionTrack.TransactionState)
            {
                value = entry.ReadString();
            }
        }

        return value is { Length: > 0 } ? value : null;
    }
}
