namespace Darkraise.DataProvider.Interceptor.Arguments;

/// <summary>
/// Represents a property value change for an entity.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TProp">The property type.</typeparam>
public class PropertyValueEntry<TEntity, TProp>(TEntity entity, TProp oldValue, TProp newValue)
{
    public TEntity Entity { get; } = entity;

    public TProp OldValue { get; } = oldValue;

    public TProp NewValue { get; } = newValue;
}
