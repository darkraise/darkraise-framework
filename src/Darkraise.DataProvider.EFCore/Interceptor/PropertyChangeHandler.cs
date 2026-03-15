namespace Darkraise.DataProvider.EFCore.Interceptor;

/// <summary>
/// Handles property change events for a specific entity type.
/// </summary>
public class PropertyChangedHandler(Type entityType)
{
    public readonly Type EntityType = entityType;
    public readonly Dictionary<string, Delegate> Handlers = [];
}
