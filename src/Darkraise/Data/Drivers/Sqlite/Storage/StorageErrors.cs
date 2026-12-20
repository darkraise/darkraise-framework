using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

// The storage layer's failures, with fixed messages: a message never carries the file's path.
[Experimental("DRDATA001")]
internal static class StorageErrors
{
    public const string LocksLost =
        "The database file's locks were lost: another open of the file in this process dropped them, so another process may have written it.";

    public const string ChangedElsewhere = "The database file was changed by another process while this process had it open.";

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

    public static DatabaseConnectionException Io(Exception cause) =>
        new("An I/O error occurred on the database file.", false, false, cause);
}
