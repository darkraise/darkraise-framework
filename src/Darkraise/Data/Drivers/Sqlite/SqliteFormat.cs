using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite;

// Malformed database files (D11, spec §3.8). Messages are fixed: they never carry a path or a value read from the file.
[Experimental("DRDATA001")]
internal static class SqliteFormat
{
    public static DatabaseProtocolException Malformed(string what) => new("The database file is malformed: " + what + ".");

    public static DatabaseProtocolException TooLarge(string what) =>
        new("The database file holds " + what + " larger than the configured limit.");
}
