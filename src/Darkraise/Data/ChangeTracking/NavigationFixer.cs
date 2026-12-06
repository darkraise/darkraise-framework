using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// Connects tracked entities through their navigations by foreign key (spec §3.4 Fix-up), and holds the dependents whose
/// foreign key waits for a principal's generated key (spec §3.4 "Keys that hold a pending value").
/// </summary>
[Experimental("DRDATA001")]
internal sealed class NavigationFixer(StateManager manager)
{
    private readonly RelationshipIndex index = new();

    // A dependent connected by navigation to an Added principal whose key is unassigned, both ways.
    private readonly Dictionary<InternalEntry, List<(InternalEntry Dependent, RuntimeForeignKey Key)>> waitingFor = [];
    private readonly Dictionary<InternalEntry, List<(RuntimeForeignKey Key, InternalEntry Principal)>> waitingOn = [];

    // Tracked principals whose navigations can hold a dependent, per type: what a new dependent's collection scan reads.
    private readonly Dictionary<RuntimeEntityType, HashSet<InternalEntry>> holders = [];
    private readonly Dictionary<RuntimeEntityType, RuntimeSkipNavigation[]> joins = [];

    /// <summary>The dependents of every foreign key by value.</summary>
    public RelationshipIndex Index => index;

    /// <summary>
    /// The tracked principals the navigations of <paramref name="entity"/> name, per foreign key: its reference
    /// navigation's target, else, with <paramref name="scanCollections"/>, the tracked principal whose navigation holds it.
    /// A reference navigation to an untracked entity names none, and no scan replaces it.
    /// </summary>
    public List<(RuntimeForeignKey Key, InternalEntry Principal)>? FindPrincipals(
        RuntimeEntityType type,
        object entity,
        bool scanCollections
    )
    {
        List<(RuntimeForeignKey, InternalEntry)>? found = null;
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
        {
            if (foreignKey.DependentToPrincipal?.Accessor.Get(entity) is { } target)
            {
                if (manager.Find(target) is { } named && named.EntityType == foreignKey.Principal)
                    (found ??= []).Add((foreignKey, named));
                continue;
            }
            if (
                !scanCollections
                || foreignKey.PrincipalToDependent is not { } back
                || !holders.TryGetValue(foreignKey.Principal, out HashSet<InternalEntry>? principals)
            )
            {
                continue;
            }
            foreach (InternalEntry principal in principals)
            {
                bool holds = back.Accessor is CollectionAccessor collection
                    ? collection.Contains(principal.Entity, entity)
                    : ReferenceEquals(back.Accessor.Get(principal.Entity), entity);
                if (holds && principal.State != EntityState.Deleted)
                {
                    (found ??= []).Add((foreignKey, principal));
                    break;
                }
            }
        }
        return found;
    }

    /// <summary>Connects an entry that started being tracked, finding its principals by reference navigation and key.</summary>
    public void Tracked(InternalEntry entry) =>
        Tracked(entry, FindPrincipals(entry.EntityType, entry.Entity, scanCollections: false), isNew: true);

    /// <summary>
    /// Connects <paramref name="entry"/> both ways: as a dependent, to the principal its navigation names in
    /// <paramref name="found"/> or its foreign key holds; as a principal, to the tracked dependents filed under its key;
    /// as a join row, its two ends to each other.
    /// </summary>
    public void Tracked(InternalEntry entry, List<(RuntimeForeignKey Key, InternalEntry Principal)>? found, bool isNew)
    {
        RuntimeEntityType type = entry.EntityType;
        if (!isNew)
            ForgetDependent(entry);
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
        {
            InternalEntry? principal = null;
            foreach ((RuntimeForeignKey key, InternalEntry named) in found ?? [])
            {
                if (key == foreignKey)
                    principal = named;
            }
            if (principal is not null && KeyPending(principal))
            {
                Wait(entry, foreignKey, principal);
                Connect(entry, foreignKey, principal);
                continue;
            }
            CompositeKey? value = ForeignKeyOf(entry, foreignKey);
            index.Set(foreignKey, entry, value);
            if (
                principal is null
                && value is { } held
                && foreignKey.DependentToPrincipal?.Accessor.Get(entry.Entity) is null
                && manager.TryGetIndexed(foreignKey.Principal, held, out InternalEntry? byKey)
            )
            {
                principal = byKey;
            }
            if (principal is not null)
                Connect(entry, foreignKey, principal);
        }

        if (HoldsDependents(type))
        {
            if (!holders.TryGetValue(type, out HashSet<InternalEntry>? set))
            {
                set = [];
                holders.Add(type, set);
            }
            set.Add(entry);
        }
        if (entry.InKeyIndex)
            ConnectDependents(entry);
        if (JoinsOf(type).Length > 0)
            ConnectJoinRow(entry);
    }

    /// <summary>
    /// A principal's key was assigned and it entered the key index: the dependents waiting for it take its key, and its
    /// tracked dependents are connected.
    /// </summary>
    public void KeysApplied(InternalEntry principal)
    {
        if (waitingFor.Remove(principal, out List<(InternalEntry Dependent, RuntimeForeignKey Key)>? waiting))
        {
            foreach ((InternalEntry dependent, RuntimeForeignKey foreignKey) in waiting)
            {
                List<(RuntimeForeignKey Key, InternalEntry Principal)> on = waitingOn[dependent];
                on.Remove((foreignKey, principal));
                if (on.Count == 0)
                    waitingOn.Remove(dependent);
                CopyKey(dependent, foreignKey, principal);
            }
        }
        if (principal.InKeyIndex)
            ConnectDependents(principal);
    }

    /// <summary>The dependent takes the key of each principal it waits for whose key is no longer pending.</summary>
    public void ResolvePending(InternalEntry dependent)
    {
        if (!waitingOn.TryGetValue(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on))
            return;
        foreach ((RuntimeForeignKey foreignKey, InternalEntry principal) in on.ToArray())
        {
            if (KeyPending(principal))
                continue;
            on.Remove((foreignKey, principal));
            List<(InternalEntry Dependent, RuntimeForeignKey Key)> waiting = waitingFor[principal];
            waiting.Remove((dependent, foreignKey));
            if (waiting.Count == 0)
                waitingFor.Remove(principal);
            CopyKey(dependent, foreignKey, principal);
        }
        if (on.Count == 0)
            waitingOn.Remove(dependent);
    }

    /// <summary>Whether a key property of <paramref name="dependent"/> waits for a principal's unassigned key.</summary>
    public bool HasPendingKey(InternalEntry dependent)
    {
        if (!waitingOn.TryGetValue(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on))
            return false;
        foreach ((RuntimeForeignKey foreignKey, _) in on)
        {
            if (TouchesKey(dependent.EntityType, foreignKey))
                return true;
        }
        return false;
    }

    /// <summary>Whether <paramref name="principal"/> is Added with a key that is not known yet.</summary>
    public bool KeyPending(InternalEntry principal) =>
        principal.State == EntityState.Added
        && (manager.TrackerOf(principal.EntityType).IsUnassigned(principal) || HasPendingKey(principal));

    /// <summary>Whether a property of <paramref name="foreignKey"/> is a key property of <paramref name="type"/>.</summary>
    public static bool TouchesKey(RuntimeEntityType type, RuntimeForeignKey foreignKey)
    {
        int keys = type.RequiredKey.Properties.Count;
        foreach (RuntimeProperty property in foreignKey.Properties)
        {
            if (property.Index < keys)
                return true;
        }
        return false;
    }

    /// <summary>The values of <paramref name="principal"/>'s key properties.</summary>
    public CompositeKey KeyOf(InternalEntry principal)
    {
        EntityTracker tracker = manager.TrackerOf(principal.EntityType);
        IReadOnlyList<RuntimeProperty> properties = principal.EntityType.RequiredKey.Properties;
        var values = new ScalarValue[properties.Count];
        for (int i = 0; i < values.Length; i++)
            values[i] = tracker.Get(principal, properties[i].Index);
        return new CompositeKey(values);
    }

    /// <summary>The entry stopped being tracked: it leaves the index, the waiting lists and the scan.</summary>
    public void Untracked(InternalEntry entry)
    {
        ForgetDependent(entry);
        if (waitingFor.Remove(entry, out List<(InternalEntry Dependent, RuntimeForeignKey Key)>? waiting))
        {
            foreach ((InternalEntry dependent, RuntimeForeignKey foreignKey) in waiting)
            {
                List<(RuntimeForeignKey Key, InternalEntry Principal)> on = waitingOn[dependent];
                on.Remove((foreignKey, entry));
                if (on.Count == 0)
                    waitingOn.Remove(dependent);
            }
        }
        if (holders.TryGetValue(entry.EntityType, out HashSet<InternalEntry>? set))
            set.Remove(entry);
    }

    private void ForgetDependent(InternalEntry dependent)
    {
        index.Remove(dependent);
        if (!waitingOn.Remove(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on))
            return;
        foreach ((RuntimeForeignKey foreignKey, InternalEntry principal) in on)
        {
            List<(InternalEntry Dependent, RuntimeForeignKey Key)> waiting = waitingFor[principal];
            waiting.Remove((dependent, foreignKey));
            if (waiting.Count == 0)
                waitingFor.Remove(principal);
        }
    }

    private void Wait(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        if (!waitingFor.TryGetValue(principal, out List<(InternalEntry Dependent, RuntimeForeignKey Key)>? waiting))
        {
            waiting = [];
            waitingFor.Add(principal, waiting);
        }
        waiting.Add((dependent, foreignKey));
        if (!waitingOn.TryGetValue(dependent, out List<(RuntimeForeignKey Key, InternalEntry Principal)>? on))
        {
            on = [];
            waitingOn.Add(dependent, on);
        }
        on.Add((foreignKey, principal));
    }

    private void CopyKey(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        EntityTracker tracker = manager.TrackerOf(dependent.EntityType);
        CompositeKey key = KeyOf(principal);
        for (int i = 0; i < key.Count; i++)
        {
            int property = foreignKey.Properties[i].Index;
            if (tracker.Get(dependent, property) != key[i])
                tracker.Set(dependent, property, key[i]);
        }
        index.Set(foreignKey, dependent, key);
    }

    private void ConnectDependents(InternalEntry principal)
    {
        IReadOnlyList<RuntimeForeignKey> referencing = principal.EntityType.ReferencingForeignKeys;
        if (referencing.Count == 0)
            return;
        CompositeKey key = KeyOf(principal);
        foreach (RuntimeForeignKey foreignKey in referencing)
        {
            foreach (InternalEntry dependent in index.Dependents(foreignKey, key))
            {
                // A dependent whose navigation names another entity keeps it: the navigation wins.
                if (
                    foreignKey.DependentToPrincipal?.Accessor.Get(dependent.Entity) is { } named
                    && !ReferenceEquals(named, principal.Entity)
                )
                {
                    continue;
                }
                Connect(dependent, foreignKey, principal);
                if (JoinsOf(dependent.EntityType).Length > 0)
                    ConnectJoinRow(dependent);
            }
        }
    }

    private static void Connect(InternalEntry dependent, RuntimeForeignKey foreignKey, InternalEntry principal)
    {
        if (
            foreignKey.DependentToPrincipal is { } toPrincipal
            && !ReferenceEquals(toPrincipal.Accessor.Get(dependent.Entity), principal.Entity)
        )
        {
            toPrincipal.Accessor.Set(dependent.Entity, principal.Entity);
        }
        if (foreignKey.PrincipalToDependent is not { } toDependent)
            return;
        if (toDependent.Accessor is CollectionAccessor collection)
            collection.Add(principal.Entity, dependent.Entity);
        else if (!ReferenceEquals(toDependent.Accessor.Get(principal.Entity), dependent.Entity))
            toDependent.Accessor.Set(principal.Entity, dependent.Entity);
    }

    // A join row whose two ends are tracked puts each end in the other's skip collection (spec §3.3, R14).
    private void ConnectJoinRow(InternalEntry row)
    {
        foreach (RuntimeSkipNavigation skip in JoinsOf(row.EntityType))
        {
            if (
                ForeignKeyOf(row, skip.ForeignKey) is { } left
                && ForeignKeyOf(row, skip.InverseForeignKey) is { } right
                && manager.TryGetIndexed(skip.DeclaringType, left, out InternalEntry? from)
                && manager.TryGetIndexed(skip.TargetType, right, out InternalEntry? to)
            )
            {
                skip.Accessor.Add(from.Entity, to.Entity);
            }
        }
    }

    // The skip navigations that cross a join type, read from the principals of its foreign keys.
    private RuntimeSkipNavigation[] JoinsOf(RuntimeEntityType type)
    {
        if (joins.TryGetValue(type, out RuntimeSkipNavigation[]? skips))
            return skips;
        List<RuntimeSkipNavigation> found = [];
        foreach (RuntimeForeignKey foreignKey in type.ForeignKeys)
        {
            foreach (RuntimeSkipNavigation skip in foreignKey.Principal.SkipNavigations)
            {
                if (skip.JoinType == type && skip.ForeignKey == foreignKey)
                    found.Add(skip);
            }
        }
        skips = [.. found];
        joins.Add(type, skips);
        return skips;
    }

    private CompositeKey? ForeignKeyOf(InternalEntry dependent, RuntimeForeignKey foreignKey)
    {
        EntityTracker tracker = manager.TrackerOf(dependent.EntityType);
        var values = new ScalarValue[foreignKey.Properties.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = tracker.Get(dependent, foreignKey.Properties[i].Index);
            if (values[i].IsNull)
                return null;
        }
        return new CompositeKey(values);
    }

    private static bool HoldsDependents(RuntimeEntityType type)
    {
        foreach (RuntimeForeignKey foreignKey in type.ReferencingForeignKeys)
        {
            if (foreignKey.PrincipalToDependent is not null)
                return true;
        }
        return false;
    }
}
