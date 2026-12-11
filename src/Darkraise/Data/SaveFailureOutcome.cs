using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>What a failed save left on the server, as its <see cref="DbUpdateException"/> was built: the log's outcome.</summary>
[Experimental("DRDATA001")]
internal enum SaveFailureOutcome
{
    RolledBack,
    Committed,
    AppliedInTransaction,
}
