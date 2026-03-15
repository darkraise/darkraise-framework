namespace Darkraise.DataProvider.Interceptor.Arguments;

/// <summary>
/// Groups entities of the same type for batch processing.
/// </summary>
public class EntityGroupEntry(Type entityType, IReadOnlyCollection<object> entities)
{
    public Type EntityType { get; } = entityType;

    public IReadOnlyCollection<object> Entities { get; } = entities;
}
