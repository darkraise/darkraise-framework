using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Sqlite.Wal;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// The committed database as one read sees it: a commit's header and page count and, in WAL mode, the log's frames up to
// Mark. Without a log every page comes from the database file: in rollback mode, and in WAL mode when the file already
// holds every frame.
[Experimental("DRDATA001")]
internal sealed record Snapshot(DatabaseHeader Header, uint PageCount, WalIndex? Log, uint Mark, PageCache Cache);
