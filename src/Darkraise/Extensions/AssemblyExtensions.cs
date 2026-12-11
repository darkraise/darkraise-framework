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
}
