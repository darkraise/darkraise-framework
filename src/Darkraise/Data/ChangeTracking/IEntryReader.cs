using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// Reads the row of a tracked entity by its key, untracked (spec §3.7). The context implements it with the select by key
/// <c>FindAsync</c> runs and hands it to its state manager, since that query lives in layers this namespace may not reference.
/// </summary>
[Experimental("DRDATA001")]
internal interface IEntryReader
{
    /// <summary>
    /// The values of the row with <paramref name="entry"/>'s key, in property order and boxed as <c>PropertyEntry</c>
    /// boxes them, or null when no row has the key. It runs as <c>FindAsync</c> does, named <paramref name="operation"/>.
    /// </summary>
    Task<object?[]?> ReadAsync(InternalEntry entry, string operation, CancellationToken cancellationToken);
}
