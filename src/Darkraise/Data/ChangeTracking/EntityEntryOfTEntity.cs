using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.ChangeTracking;

/// <summary>An entity of type <typeparamref name="TEntity"/> and the state its context tracks it in.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
public sealed class EntityEntry<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        TEntity
> : EntityEntry
    where TEntity : class
{
    private readonly StateManager manager;
    private readonly RuntimeEntityType<TEntity> type;

    internal EntityEntry(StateManager manager, RuntimeEntityType<TEntity> type, TEntity entity)
    {
        this.manager = manager;
        this.type = type;
        Entity = entity;
    }

    /// <summary>The entity.</summary>
    public new TEntity Entity { get; }

    private protected override object EntityObject => Entity;

    private protected override StateManager Manager => manager;

    private protected override EntityState GetState()
    {
        if (manager.Find(Entity) is not { } entry)
            return EntityState.Detached;
        manager.DetectChanges(entry);
        return entry.State;
    }

    private protected override void SetState(EntityState state) => manager.SetState(type, Entity, state);
}
