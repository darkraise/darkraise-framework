using System.Reflection;

namespace Darkraise.WpfEx.Extensions;

/// <summary>
/// Extension methods for Type to get display information.
/// </summary>
public static class TypeExtensions
{
    /// <summary>
    /// Gets the model display name from the EditorAttribute, or the type name if not specified.
    /// </summary>
    /// <param name="type">The type to get the display name for.</param>
    /// <returns>The display name.</returns>
    public static string GetModelDisplayName(this Type type)
    {
        return type.GetCustomAttribute<EditorAttribute>()?.ModelDisplayName ?? type.Name;
    }
}
