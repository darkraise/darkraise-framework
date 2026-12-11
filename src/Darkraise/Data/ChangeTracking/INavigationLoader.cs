using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// Builds and runs the query that loads one navigation of a tracked entity (spec §3.9, R9). The context implements it and
/// hands it to its state manager, since the query provider lives in layers this namespace may not reference.
/// </summary>
[Experimental("DRDATA001")]
internal interface INavigationLoader
{
    /// <summary>The query of the entities <paramref name="navigation"/> of <paramref name="entry"/> refers to, unexecuted.</summary>
    IQueryable Query(InternalEntry entry, string navigation);

    /// <summary>
    /// Loads <paramref name="navigation"/> of <paramref name="entry"/>: runs its query, which tracks and fixes up the
    /// entities, then marks the navigation loaded. Sends nothing when the value it loads by is unavailable.
    /// </summary>
    Task LoadAsync(InternalEntry entry, string navigation, CancellationToken cancellationToken);
}
