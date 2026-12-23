using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// Where a write transaction stands in the log: the frames it has appended, counted from its own start because a restart
// moves that start, and the running checksum after them.
[Experimental("DRDATA001")]
internal readonly record struct LogPosition(uint Frames, WalChecksum Checksum);
