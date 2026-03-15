namespace Darkraise.DataProvider.EFCore.Interceptor;

/// <summary>
/// Handles entity change events for a specific entity type.
/// </summary>
public class EntityChangeHandler(Type entityType)
{
    public readonly Type EntityType = entityType;
    public readonly List<Delegate> Handlers = [];
}
