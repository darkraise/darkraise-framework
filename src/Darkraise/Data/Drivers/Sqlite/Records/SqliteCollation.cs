using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Records;

// SQLite's built-in collations (datatype3 §7.1): BINARY compares the stored bytes, NOCASE folds ASCII letters only, and
// RTRIM ignores trailing spaces.
[Experimental("DRDATA001")]
internal enum SqliteCollation
{
    Binary,
    NoCase,
    RTrim,
}
