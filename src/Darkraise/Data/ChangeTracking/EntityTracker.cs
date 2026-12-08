using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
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

    /// <summary>Every property's current value, as <c>RuntimeEntityType&lt;TEntity&gt;.Snapshot</c>.</summary>
    public abstract ScalarValue[] Snapshot(InternalEntry entry);

    /// <summary>The current value of property <paramref name="property"/>, a byte array copied.</summary>
    public abstract ScalarValue Get(InternalEntry entry, int property);

    /// <summary>Appends property <paramref name="property"/>'s value through its binder.</summary>
    public abstract void Write(InternalEntry entry, int property, ParameterWriter writer);

    /// <summary>Reads a column of the current row as property <paramref name="property"/>'s value.</summary>
    public abstract ScalarValue Read(int property, RowReader reader, int ordinal);

    /// <summary>Sets property <paramref name="property"/> through its binder.</summary>
    /// <exception cref="InvalidOperationException">The property cannot hold the value.</exception>
    public abstract void Set(InternalEntry entry, int property, in ScalarValue value);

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
        type.Compare((TEntity)entry.Entity, entry.Shadow, entry.Snapshot!, changed);

    public override bool IsUnassigned(InternalEntry entry) => StateManager.IsUnassigned(type, (TEntity)entry.Entity);

    public override ScalarValue GetKey(InternalEntry entry) => type.GetKey((TEntity)entry.Entity);

    public override CompositeKey GetCompositeKey(InternalEntry entry) => type.GetCompositeKey((TEntity)entry.Entity);

    public override ScalarValue[] Snapshot(InternalEntry entry) => type.Snapshot((TEntity)entry.Entity, entry.Shadow);

    public override ScalarValue Get(InternalEntry entry, int property) =>
        type.Binders[property] is ShadowBinder<TEntity> shadow
            ? shadow.Snapshot(entry.Shadow)
            : type.Binders[property].Snapshot((TEntity)entry.Entity);

    public override void Write(InternalEntry entry, int property, ParameterWriter writer)
    {
        if (type.Binders[property] is ShadowBinder<TEntity> shadow)
            shadow.Write(entry.Shadow, writer);
        else
            type.Binders[property].Write((TEntity)entry.Entity, writer);
    }

    public override ScalarValue Read(int property, RowReader reader, int ordinal) =>
        type.Binders[property].ReadValue(reader, ordinal);

    public override void Set(InternalEntry entry, int property, in ScalarValue value)
    {
        if (type.Binders[property] is ShadowBinder<TEntity> shadow)
            shadow.Set(entry.Shadow, value);
        else
            type.Binders[property].Set((TEntity)entry.Entity, value);
    }
}
