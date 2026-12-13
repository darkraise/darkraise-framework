using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// Whether a driver transaction is still the session's transaction (spec §3.4 Lost), read from the transaction
// ENVCHANGEs of the caller's requests, never from @@TRANCOUNT. The first lost state found is kept: the statements behind
// a server rollback run in a new implicit transaction, which must not reclassify it.
[Experimental("DRDATA001")]
internal sealed class TransactionState
{
    internal enum Lost
    {
        None,
        RolledBackByServer,
        CommittedByCaller,
        EndedByServer,
        Interrupted,
    }

    internal Lost State { get; private set; }

    // The caller statement at which the state was found: the statements the response had finished before it.
    internal int Index { get; private set; }

    // The server error that preceded a rollback by the server, which decides whether the commit's failure is transient.
    internal ErrorToken? Cause { get; private set; }

    // A commit (9), rollback (10) or transaction-ended (17) ENVCHANGE in the response to a caller's request.
    internal void Observe(byte envChangeType, int index, ErrorToken? cause)
    {
        if (State != Lost.None)
        {
            return;
        }

        switch (envChangeType)
        {
            case EnvChangeType.RollbackTransaction:
                Set(Lost.RolledBackByServer, index);
                Cause = cause;
                break;
            case EnvChangeType.CommitTransaction:
                Set(Lost.CommittedByCaller, index);
                break;
            case EnvChangeType.TransactionEnded:
                Set(Lost.EndedByServer, index);
                break;
        }
    }

    // A timeout or cancellation stopped a request inside the transaction, whose effect is partial.
    internal void Interrupt(int index)
    {
        if (State == Lost.None)
        {
            Set(Lost.Interrupted, index);
        }
    }

    // Refuses a command while the transaction is lost.
    internal void Check()
    {
        if (State != Lost.None)
        {
            throw new InvalidOperationException(
                $"{Describe()}. Call RollbackAsync before running another command on this connection."
            );
        }
    }

    // The commit's failure: rolled back by the server or interrupted, nothing was committed; committed by the caller or
    // ended by the server, part of the work may stand, so a replay could apply it twice.
    internal DatabaseException CommitFailure(SqlServerSourceOptions options)
    {
        switch (State)
        {
            case Lost.RolledBackByServer:
                DatabaseServerException? cause = Cause is { } error ? ServerErrors.ToException(error, options, null) : null;
                return new DatabaseException(
                    $"{Describe()}, so nothing was committed. Call RollbackAsync to end it.",
                    isTransient: cause?.IsTransient ?? false,
                    outcomeUnknown: false,
                    cause
                );
            case Lost.Interrupted:
                return new DatabaseException(
                    $"{Describe()}, so nothing was committed. Call RollbackAsync to end it.",
                    isTransient: false,
                    outcomeUnknown: false
                );
            default:
                return new DatabaseException(
                    $"{Describe()}, so the work before it may have been committed, and anything after it ran outside the transaction. Call RollbackAsync to end it.",
                    isTransient: false,
                    outcomeUnknown: true
                );
        }
    }

    private string Describe() =>
        State switch
        {
            Lost.RolledBackByServer => string.Create(
                CultureInfo.InvariantCulture,
                $"The transaction was rolled back by the server at statement {Index}"
            ),
            Lost.CommittedByCaller => string.Create(
                CultureInfo.InvariantCulture,
                $"The transaction was committed by the caller's statement {Index} (a COMMIT)"
            ),
            Lost.EndedByServer => string.Create(
                CultureInfo.InvariantCulture,
                $"The transaction was ended by the server at statement {Index}"
            ),
            _ => string.Create(
                CultureInfo.InvariantCulture,
                $"A timeout or cancellation interrupted the transaction at statement {Index}"
            ),
        };

    private void Set(Lost state, int index)
    {
        State = state;
        Index = index;
    }
}
