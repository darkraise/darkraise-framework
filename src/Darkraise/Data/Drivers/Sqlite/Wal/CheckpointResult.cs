using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Wal;

// What an explicit checkpoint found and did: the log's committed frames, how many of them the database file holds now
// (fewer while a reader needs an older state), and the failure of an automatic checkpoint since the last explicit one.
[Experimental("DRDATA001")]
internal readonly record struct CheckpointResult(uint LogFrames, uint CopiedFrames, DatabaseException? EarlierFailure);
