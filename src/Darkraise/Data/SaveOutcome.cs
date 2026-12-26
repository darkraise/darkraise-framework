using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data;

/// <summary>Where a save or a find stood when it failed, which decides what the caller may retry (spec §3.7).</summary>
[Experimental("DRDATA001")]
internal enum SavePhase
{
    Renting,
    BeforeCommit,
    CommitAnswered,
    CommitWritten,
    LoneStatementWritten,
    UserTransaction,
    Find,
}

/// <summary>The outcome table of spec §3.7: the flags a failure carries, given where it happened.</summary>
[Experimental("DRDATA001")]
internal static class SaveOutcome
{
    public static (bool IsTransient, bool OutcomeUnknown) Classify(SavePhase phase, Exception cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        bool transient = cause is DatabaseException { IsTransient: true };
        return phase switch
        {
            SavePhase.Renting or SavePhase.CommitAnswered => (transient, false),
            SavePhase.CommitWritten => (false, true),
            SavePhase.LoneStatementWritten => (transient, cause is DatabaseException { OutcomeUnknown: true }),
            // The server rolls back an uncommitted transaction when its connection ends, so nothing committed.
            _ => (transient || IsBrokenConnection(cause), false),
        };
    }

    // A server that ends the session broke the connection as surely as the network did: PostgreSQL in a shutdown or a
    // failover, SQL Server with any error of class 20 or above, which alone carries FATAL beside an error number.
    private static bool IsBrokenConnection(Exception cause) =>
        cause
            is DatabaseConnectionException
                or DatabaseServerException { Severity: "FATAL", SqlState: "57P01" or "57P02" or "57P03" }
                or DatabaseServerException { Severity: "FATAL", ErrorNumber: not null };
}
