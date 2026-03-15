namespace Darkraise.Entities;

/// <summary>
/// Represents an entity with a typed identifier.
/// </summary>
/// <typeparam name="TKey">The type of the entity identifier.</typeparam>
public interface IEntity<TKey>
{
    TKey Id { get; set; }
}

/// <summary>
/// Represents an entity with an object identifier.
/// </summary>
public interface IEntity
{
    object Id { get; set; }
}
