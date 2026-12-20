using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// How a rollback journal is finalized at the commit point (D5): truncated to zero bytes, its header zeroed, or its
// header zeroed and the file deleted.
[Experimental("DRDATA001")]
internal enum JournalMode
{
    Truncate,
    Persist,
    Delete,
}
