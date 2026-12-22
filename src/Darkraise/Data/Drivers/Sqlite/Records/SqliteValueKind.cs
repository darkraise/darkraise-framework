using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Records;

// SQLite's storage classes in their sort order.
[Experimental("DRDATA001")]
internal enum SqliteValueKind
{
    Null,
    Integer,
    Real,
    Text,
    Blob,
}
