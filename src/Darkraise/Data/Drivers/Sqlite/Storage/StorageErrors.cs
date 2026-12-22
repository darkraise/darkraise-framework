using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// The storage layer's failures, with fixed messages: a message never carries the file's path.
[Experimental("DRDATA001")]
internal static class StorageErrors
{
    public const string LocksLost =
        "The database file's locks were lost: another open of the file in this process dropped them, so another process may have written it.";

    public const string ChangedElsewhere = "The database file was changed by another process while this process had it open.";

    public const string JournalChanged =
        "The rollback journal was changed by another process while a transaction of this process had written it.";

    public const string JournalLeft =
        "Another process left a rollback journal beside the database while this process had it open.";

    public const string LogChanged =
        "The write-ahead log was changed or removed by another process while this process had the database open.";

    public const string RollbackFailed =
        "A transaction could not be rolled back after a failure; the next open recovers the database from its journal.";

    public const string CommitOutcomeUnknown =
        "A commit failed at its commit point; the next open finds the transaction committed or rolled back.";

    public static DatabaseConnectionException Busy() =>
        new("The database file is locked by another process.", isTransient: true, outcomeUnknown: false);

    public static DatabaseConnectionException OpenReadOnlyHere() =>
        new(
            "The database is open read-only in this process; close those connections before opening it for writing.",
            false,
            false
        );

    public static DatabaseConnectionException Missing() => new("The database file does not exist.", false, false);

    public static DatabaseConnectionException Failed(string reason) =>
        new(reason + " Close every connection to the database before opening it again.", false, false);

    public static DatabaseConnectionException OutcomeUnknown(Exception cause) =>
        new("An I/O error occurred at the commit point: the transaction may or may not be committed.", false, true, cause);

    public static DatabaseConnectionException RollbackOnly() =>
        new("The transaction failed and can only be rolled back.", false, false);

    public static DatabaseConnectionException ReadOnly() => new("The database is open read-only.", false, false);

    public static DatabaseProtocolException NeedsRecovery() =>
        new("The database needs recovery from its rollback journal: open it writable.");

    public static DatabaseConnectionException LogOverwritten() =>
        new(
            "Another process restarted the write-ahead log while this read used it; begin the read again.",
            isTransient: true,
            outcomeUnknown: false
        );

    public static DatabaseConnectionException Io(Exception cause) =>
        new("An I/O error occurred on the database file.", false, false, cause);
}
