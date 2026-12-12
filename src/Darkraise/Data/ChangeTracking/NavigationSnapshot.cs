using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>
/// What a tracked entity's navigations held when it was last in step with the tracker (spec §3.4 Change detection): each
/// reference navigation's target and each collection's members, by reference. Slot <c>i</c> is the type's navigation
/// <c>i</c>; the skip navigations follow.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class NavigationSnapshot
{
    private readonly object?[] references;
    private readonly HashSet<object>?[] collections;

    private NavigationSnapshot(int count)
    {
        references = new object?[count];
        collections = new HashSet<object>?[count];
    }

    /// <summary>The navigations of <paramref name="entity"/> as they are now; null for a type without navigations.</summary>
    public static NavigationSnapshot? Take(RuntimeEntityType type, object entity)
    {
        int count = type.Navigations.Count + type.SkipNavigations.Count;
        if (count == 0)
            return null;
        var snapshot = new NavigationSnapshot(count);
        for (int slot = 0; slot < count; slot++)
            snapshot.Retake(slot, AccessorOf(type, slot), entity);
        return snapshot;
    }

    /// <summary>The slot of a navigation or skip navigation of <paramref name="type"/>.</summary>
    public static int SlotOf(RuntimeEntityType type, string name)
    {
        for (int i = 0; i < type.Navigations.Count; i++)
        {
            if (type.Navigations[i].Name == name)
                return i;
        }
        for (int i = 0; i < type.SkipNavigations.Count; i++)
        {
            if (type.SkipNavigations[i].Name == name)
                return type.Navigations.Count + i;
        }
        throw new ArgumentOutOfRangeException(nameof(name), name, "Not a navigation of the type.");
    }

    /// <summary>The accessor of slot <paramref name="slot"/>.</summary>
    public static NavigationAccessor AccessorOf(RuntimeEntityType type, int slot) =>
        slot < type.Navigations.Count
            ? type.Navigations[slot].Accessor
            : type.SkipNavigations[slot - type.Navigations.Count].Accessor;

    /// <summary>The target a reference slot held.</summary>
    public object? Reference(int slot) => references[slot];

    /// <summary>The members a collection slot held.</summary>
    public IReadOnlySet<object> Members(int slot) => collections[slot]!;

    /// <summary>Records <paramref name="target"/> as the reference slot's value; returns the value it replaced.</summary>
    public object? SetReference(int slot, object? target)
    {
        object? old = references[slot];
        references[slot] = target;
        return old;
    }

    /// <summary>Records <paramref name="member"/> in a collection slot; returns whether it was not there.</summary>
    public bool Add(int slot, object member) => collections[slot]!.Add(member);

    /// <summary>Takes <paramref name="member"/> out of a collection slot; returns whether it was there.</summary>
    public bool Remove(int slot, object member) => collections[slot]!.Remove(member);

    /// <summary>Records what the navigation of slot <paramref name="slot"/> holds now.</summary>
    public void Retake(int slot, NavigationAccessor accessor, object entity)
    {
        if (accessor is CollectionAccessor collection)
        {
            HashSet<object> members = collections[slot] ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
            members.Clear();
            foreach (object member in collection.Members(entity))
                members.Add(member);
        }
        else
        {
            references[slot] = accessor.Get(entity);
        }
    }
}
