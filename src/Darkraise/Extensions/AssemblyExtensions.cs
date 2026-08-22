using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Darkraise.Extensions;

public static class AssemblyExtensions
{
    /// <summary>
    ///     Get the location of an assembly
    /// </summary>
    /// <param name="assembly">Assembly</param>
    /// <param name="allowCodeBase">specify if it's okay to also consider the codeBase value</param>
    /// <returns>string or null if it's dynamically created</returns>
    [RequiresAssemblyFiles("Assembly.Location returns an empty string for assemblies embedded in a single-file application.")]
    public static string? GetLocation(this Assembly assembly, bool allowCodeBase = true)
    {
        // No location if it's dynamic
        if (assembly == null || assembly.IsDynamic)
        {
            return null;
        }
        var location = assembly.Location;
        if (allowCodeBase && string.IsNullOrEmpty(location))
        {
            return null;
        }
        return location;
    }

    /// <summary>
    /// Returns the loadable types of the assembly, skipping types that failed to load
    /// instead of letting <see cref="Assembly.GetTypes"/>'s partial failure kill startup.
    /// </summary>
    [RequiresUnreferencedCode("Scans assembly types via reflection.")]
    public static Type[] GetLoadableTypes(this Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t is not null).ToArray()!;
        }
    }

    /// <summary>
    /// Walks the base-type chain looking for an exact match of a CLOSED generic base
    /// type. Definition-based comparisons would also match the same generic constructed
    /// over different type arguments (e.g. <c>Business&lt;OtherContext&gt;</c> when scanning
    /// for <c>Business&lt;TContext&gt;</c>), registering actions into the wrong context.
    /// </summary>
    public static bool HasClosedGenericBase(this Type type, Type closedGenericBase)
    {
        var current = type.BaseType;

        while (current is not null && current != typeof(object))
        {
            if (current == closedGenericBase)
            {
                return true;
            }

            current = current.BaseType;
        }

        return false;
    }
}
