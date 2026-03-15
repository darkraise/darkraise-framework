using System.Reflection;

namespace Darkraise.DataProvider.Interceptor.Arguments;

/// <summary>
/// Groups property value changes for a specific property.
/// </summary>
public class PropertyGroupEntry(PropertyInfo property, IReadOnlyCollection<PropertyValueEntry<object, object>> entries)
{
    public PropertyInfo Property { get; } = property;

    public IReadOnlyCollection<PropertyValueEntry<object, object>> Entries { get; } = entries;
}
