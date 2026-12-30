using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.BTree;

// How often a write transaction rolled back to a savepoint, and how often it changed one tree.
[Experimental("DRDATA001")]
internal readonly record struct TreeVersion(long Rollbacks, long Changes);
