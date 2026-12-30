using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Records;

// The header's text encoding (offset 56); a file with no schema yet stores 0, read as UTF-8.
[Experimental("DRDATA001")]
internal enum SqliteTextEncoding
{
    Utf8 = 1,
    Utf16Le = 2,
    Utf16Be = 3,
}
