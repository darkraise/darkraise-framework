namespace Darkraise.DataProvider.Interceptor.Arguments;

/// <summary>
/// Groups property changes by entity type.
/// </summary>
public class PropertyEntityGroupEntry(Type entityType, IReadOnlyCollection<PropertyGroupEntry> properties)
{
    public Type EntityType { get; } = entityType;

    public IReadOnlyCollection<PropertyGroupEntry> Properties { get; } = properties;
}
