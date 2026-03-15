namespace Darkraise.Entities;

/// <summary>
/// Base class for entities with object identifier.
/// </summary>
public class EntityBase : IEntity
{
    object IEntity.Id { get; set; } = null!;
}

/// <summary>
/// Base class for entities with a typed identifier.
/// </summary>
/// <typeparam name="TKey">The type of the entity identifier.</typeparam>
public abstract class EntityBase<TKey> : EntityBase, IEntity<TKey>
{
    public TKey Id
    {
        get => (TKey)(((IEntity)this).Id ?? default(TKey)!);
        set => ((IEntity)this).Id = value!;
    }
}
