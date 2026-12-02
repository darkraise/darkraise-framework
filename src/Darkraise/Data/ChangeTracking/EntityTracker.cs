using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>A state manager's typed operations for one entity type, reached from an untyped entity or entry.</summary>
[Experimental("DRDATA001")]
internal abstract class EntityTracker
{
    /// <summary>Tracks <paramref name="entity"/>, which is an instance of the tracker's entity type.</summary>
    public abstract EntityEntry Track(object entity, TrackOperation operation);

    /// <summary>Compares the entry's entity with its snapshot, as <c>RuntimeEntityType&lt;TEntity&gt;.Compare</c>.</summary>
    public abstract void Compare(InternalEntry entry, Span<ulong> changed);

    /// <summary>Whether the entity's single key is generated on add and still holds its CLR default.</summary>
    public abstract bool IsUnassigned(InternalEntry entry);

    public abstract ScalarValue GetKey(InternalEntry entry);

    public abstract CompositeKey GetCompositeKey(InternalEntry entry);

    /// <summary>The tracker of <paramref name="type"/>, created through its typed form.</summary>
    public static EntityTracker Create(StateManager manager, RuntimeEntityType type)
    {
        Factory factory = new(manager);
        type.Accept(factory);
        return factory.Created!;
    }

    private sealed class Factory(StateManager manager) : IEntityTypeVisitor
    {
        public EntityTracker? Created { get; private set; }

        public void Visit<
            [DynamicallyAccessedMembers(
                DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
            )]
                TEntity
        >(RuntimeEntityType<TEntity> type)
            where TEntity : class => Created = new EntityTracker<TEntity>(manager, type);
    }
}

/// <summary>The typed operations of entity type <typeparamref name="TEntity"/>.</summary>
[Experimental("DRDATA001")]
internal sealed class EntityTracker<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
>(StateManager manager, RuntimeEntityType<TEntity> type) : EntityTracker
    where TEntity : class
{
    public override EntityEntry Track(object entity, TrackOperation operation) => manager.Track(type, (TEntity)entity, operation);

    public override void Compare(InternalEntry entry, Span<ulong> changed) =>
        type.Compare((TEntity)entry.Entity, entry.Snapshot!, changed);

    public override bool IsUnassigned(InternalEntry entry) => StateManager.IsUnassigned(type, (TEntity)entry.Entity);

    public override ScalarValue GetKey(InternalEntry entry) => type.GetKey((TEntity)entry.Entity);

    public override CompositeKey GetCompositeKey(InternalEntry entry) => type.GetCompositeKey((TEntity)entry.Entity);
}
