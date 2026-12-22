using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>A tracked entity's state, snapshot and the properties its next save writes.</summary>
[Experimental("DRDATA001")]
internal abstract class InternalEntry(
    RuntimeEntityType entityType,
    object entity,
    long order,
    int changeWords,
    ScalarValue[] shadow
)
{
    public EntityState State { get; set; }

    /// <summary>Whether the entry is leaving the tracker: what leaves with it does not change its navigations.</summary>
    public bool IsLeaving { get; set; }

    public RuntimeEntityType EntityType { get; } = entityType;

    public object Entity { get; } = entity;

    /// <summary>The tracking order: saves write entries of one kind in it.</summary>
    public long Order { get; } = order;

    /// <summary>The current values of the type's shadow properties, at each one's shadow index; empty for a type with none.</summary>
    public ScalarValue[] Shadow { get; } = shadow;

    /// <summary>The values the context believes the database holds; null for an Added entry.</summary>
    public ScalarValue[]? Snapshot { get; set; }

    /// <summary>One bit per property marked to write.</summary>
    public ulong[] ToWrite { get; } = new ulong[changeWords];

    /// <summary>Whether the entry holds a slot of the identity map, under <see cref="IndexedKey"/> or <see cref="IndexedCompositeKey"/>.</summary>
    public bool InKeyIndex { get; set; }

    public ScalarValue IndexedKey { get; set; }

    public CompositeKey IndexedCompositeKey { get; set; }

    /// <summary>What the navigations held when the entry was last in step with the tracker; null for a type without any.</summary>
    public NavigationSnapshot? Navigations { get; set; }

    /// <summary>
    /// Whether each navigation of the type has been loaded, at its <see cref="LoadedSlot"/>: the navigations, then the skip
    /// navigations, in model order.
    /// </summary>
    public bool[] Loaded { get; } = new bool[entityType.Navigations.Count + entityType.SkipNavigations.Count];

    /// <summary>The public entry of the entity.</summary>
    public abstract EntityEntry ToEntityEntry();

    /// <summary>The index in <see cref="Loaded"/> of the navigation of <paramref name="type"/> named <paramref name="navigation"/>.</summary>
    /// <exception cref="ArgumentException">The type has no navigation of that name.</exception>
    public static int LoadedSlot(RuntimeEntityType type, string navigation)
    {
        ArgumentNullException.ThrowIfNull(type);
        for (int i = 0; i < type.Navigations.Count; i++)
        {
            if (type.Navigations[i].Name == navigation)
                return i;
        }
        for (int i = 0; i < type.SkipNavigations.Count; i++)
        {
            if (type.SkipNavigations[i].Name == navigation)
                return type.Navigations.Count + i;
        }
        throw new ArgumentException($"{type.DisplayName} has no navigation {navigation}.", nameof(navigation));
    }
}

/// <summary>A tracked entity of type <typeparamref name="TEntity"/>.</summary>
[Experimental("DRDATA001")]
internal sealed class InternalEntry<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
>(StateManager manager, RuntimeEntityType<TEntity> type, TEntity entity, long order, ScalarValue[]? shadow = null)
    : InternalEntry(type, entity, order, type.ChangeWords, shadow ?? type.CreateShadow())
    where TEntity : class
{
    public RuntimeEntityType<TEntity> Type { get; } = type;

    public new TEntity Entity { get; } = entity;

    public override EntityEntry ToEntityEntry() => new EntityEntry<TEntity>(manager, Type, Entity);
}
