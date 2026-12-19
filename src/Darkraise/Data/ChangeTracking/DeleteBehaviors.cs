using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// What a principal's deletion and a severed relationship do to tracked dependents (spec §3.4 Delete behaviours, EF
/// Core's table): cascades and orphan deletion happen at once, optional dependents lose their foreign key, and a required
/// dependent left without its principal fails the next save before any I/O.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class DeleteBehaviors(StateManager manager)
{
    // Dependents of a required relationship that were severed under a behaviour that does not delete them, with the
    // relationships they lost: each fails the save until it takes a principal again or leaves the tracker.
    private readonly Dictionary<InternalEntry, List<RuntimeForeignKey>> severed = [];

    // Behaviours a graph walk triggered: they run once the walk has tracked everything, and are dropped when it fails,
    // so a failed walk leaves no dependent deleted or nulled.
    private List<Action>? deferred;

    /// <summary>Runs the behaviours deferred during a graph walk that succeeded.</summary>
    public void RunDeferred()
    {
        try
        {
            while (deferred is { Count: > 0 } queue)
            {
                Action next = queue[0];
                queue.RemoveAt(0);
                next();
            }
        }
        finally
        {
            deferred = null;
        }
    }

    /// <summary>Drops the behaviours deferred during a graph walk that failed.</summary>
    public void DropDeferred() => deferred = null;

    /// <summary>Keeps <paramref name="behaviour"/> for the end of the running graph walk; false outside one.</summary>
    public bool Defer(Action behaviour)
    {
        if (manager.WalkLog is null)
            return false;
        (deferred ??= []).Add(behaviour);
        return true;
    }

    /// <summary>
    /// <paramref name="principal"/> was deleted (or, when Added, detached by a removal): under <c>Cascade</c> and
    /// <c>ClientCascade</c> each tracked dependent is removed too, recursively; under the other behaviours but
    /// <c>ClientNoAction</c> an optional dependent's foreign key and navigation become null. A required dependent is left
    /// for <see cref="CheckBeforeSave"/>, severed when the principal was Added, whose key no row will ever have.
    /// </summary>
    public void PrincipalRemoved(InternalEntry principal)
    {
        if (Defer(() => PrincipalRemoved(principal)))
            return;
        foreach (RuntimeForeignKey foreignKey in principal.EntityType.ReferencingForeignKeys)
        {
            DeleteBehavior behavior = foreignKey.DeleteBehavior;
            bool cascade = behavior is DeleteBehavior.Cascade or DeleteBehavior.ClientCascade;
            if (
                behavior == DeleteBehavior.ClientNoAction
                || (!cascade && foreignKey.IsRequired && principal.State != EntityState.Added)
            )
                continue;
            foreach (InternalEntry dependent in manager.Fixer.DependentsOf(principal, foreignKey))
            {
                if (dependent.State is EntityState.Deleted or EntityState.Detached || manager.Find(dependent.Entity) != dependent)
                    continue;
                if (cascade)
                    Delete(dependent);
                else
                    manager.Fixer.Sever(dependent, foreignKey);
            }
        }
    }

    /// <summary>
    /// <paramref name="dependent"/> lost its principal through <paramref name="foreignKey"/> (its navigations already let
    /// go): an optional relationship's foreign key becomes null under every behaviour; a required one's orphan is removed
    /// under <c>Cascade</c> and <c>ClientCascade</c> and fails the save under the others.
    /// </summary>
    public void Severed(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        if (Defer(() => Severed(dependent, foreignKey)))
            return;
        if (!foreignKey.IsRequired)
        {
            manager.Fixer.ClearForeignKey(dependent, foreignKey);
            return;
        }
        if (foreignKey.DeleteBehavior is DeleteBehavior.Cascade or DeleteBehavior.ClientCascade)
        {
            if (Live(dependent))
                Delete(dependent);
            return;
        }
        MarkSevered(dependent, foreignKey);
    }

    /// <summary>
    /// <paramref name="dependent"/> has no principal for the required <paramref name="foreignKey"/>: it fails the save until
    /// it takes one or leaves the tracker.
    /// </summary>
    public void MarkSevered(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        if (!severed.TryGetValue(dependent, out List<RuntimeForeignKey>? keys))
        {
            keys = [];
            severed.Add(dependent, keys);
        }
        if (!keys.Contains(foreignKey))
            keys.Add(foreignKey);
    }

    /// <summary><paramref name="dependent"/> took a principal, or a foreign-key value, for <paramref name="foreignKey"/> again.</summary>
    public void Rejoined(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        if (severed.TryGetValue(dependent, out List<RuntimeForeignKey>? keys) && keys.Remove(foreignKey) && keys.Count == 0)
            severed.Remove(dependent);
    }

    /// <summary>Whether <paramref name="dependent"/> was severed from a required principal through <paramref name="foreignKey"/>.</summary>
    public bool IsSevered(InternalEntry dependent, RuntimeForeignKey foreignKey) =>
        severed.TryGetValue(dependent, out List<RuntimeForeignKey>? keys) && keys.Contains(foreignKey);

    /// <summary>The entry left the tracker.</summary>
    public void Untracked(InternalEntry entry) => severed.Remove(entry);

    /// <summary>
    /// Refuses a save holding a tracked, non-deleted dependent of a required relationship that was severed, or whose
    /// principal is Deleted (except under <c>ClientNoAction</c>, which leaves it to the server); changes nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">The association has been severed and the relationship is required.</exception>
    public void CheckBeforeSave(IReadOnlyList<InternalEntry> pending)
    {
        foreach ((InternalEntry dependent, List<RuntimeForeignKey> keys) in severed)
        {
            if (Live(dependent))
                throw SeveredRequired(keys[0]);
        }
        foreach (InternalEntry principal in pending)
        {
            if (principal.State != EntityState.Deleted)
                continue;
            foreach (RuntimeForeignKey foreignKey in principal.EntityType.ReferencingForeignKeys)
            {
                if (!foreignKey.IsRequired || foreignKey.DeleteBehavior == DeleteBehavior.ClientNoAction)
                    continue;
                foreach (InternalEntry dependent in manager.Fixer.DependentsOf(principal, foreignKey))
                {
                    if (Live(dependent))
                        throw SeveredRequired(foreignKey);
                }
            }
        }
    }

    private bool Live(InternalEntry entry) =>
        entry.State is not (EntityState.Deleted or EntityState.Detached) && manager.Find(entry.Entity) == entry;

    private void Delete(InternalEntry dependent) => manager.Track(dependent.EntityType, dependent.Entity, TrackOperation.Remove);

    // EF Core's "association has been severed", naming types and the navigation (else the foreign key), never a value.
    private static InvalidOperationException SeveredRequired(RuntimeForeignKey foreignKey)
    {
        string through =
            foreignKey.PrincipalToDependent?.Name
            ?? foreignKey.DependentToPrincipal?.Name
            ?? string.Join(", ", foreignKey.Properties.Select(property => property.Name));
        return new InvalidOperationException(
            $"The association between {foreignKey.Principal.DisplayName} and {foreignKey.Dependent.DisplayName} through "
                + $"{through} has been severed, and the relationship is required."
        );
    }
}
