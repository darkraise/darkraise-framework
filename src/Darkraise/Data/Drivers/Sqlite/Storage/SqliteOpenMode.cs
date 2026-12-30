using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Storage;

[Experimental("DRDATA001")]
internal enum SqliteOpenMode
{
    ReadOnly,
    ReadWrite,
    ReadWriteCreate,
}
