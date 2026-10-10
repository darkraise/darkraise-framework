using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Jobs;

/// <summary>
/// Resolves and caches job types by their type names.
/// Serializes using <c>FullName, AssemblyName</c> format (no version) to remain stable
/// across assembly version bumps. Falls back to <see cref="Type.GetType(string)"/> for
/// legacy entries that were stored as full assembly-qualified names.
/// </summary>
internal static class JobTypeResolver
{
    private static readonly ConcurrentDictionary<string, Type?> TypeCache = new();

    /// <summary>
    /// Resolves a type from its stored name. Accepts both the short
    /// <c>FullName, AssemblyName</c> format and the legacy assembly-qualified format.
    /// </summary>
    /// <param name="typeName">The stored type name.</param>
    /// <returns>The resolved type, or null if not found.</returns>
    [RequiresUnreferencedCode(
        "Resolves job types from stored names via Type.GetType, which requires the types to be preserved for trimming."
    )]
    public static Type? ResolveType(string typeName)
    {
        return TypeCache.GetOrAdd(typeName, Resolve);
    }

    [RequiresUnreferencedCode(
        "Resolves job types from stored names via Type.GetType, which requires the types to be preserved for trimming."
    )]
    private static Type? Resolve(string typeName)
    {
        // Try direct resolution first (handles both short and assembly-qualified names)
        var type = Type.GetType(typeName, throwOnError: false);
        if (type is not null)
            return type;

        // If the stored name is in the legacy AssemblyQualifiedName format
        // (contains ", Version="), strip version/culture/publicKeyToken and retry.
        // Example input: "My.Ns.MyJob, MyAssembly, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"
        // We extract just "My.Ns.MyJob, MyAssembly" and retry.
        var versionIndex = typeName.IndexOf(", Version=", StringComparison.Ordinal);
        if (versionIndex > 0)
        {
            var shortName = typeName[..versionIndex];
            return Type.GetType(shortName, throwOnError: false);
        }

        return null;
    }

    /// <summary>
    /// Gets the stable type name for a job type (<c>FullName, AssemblyName</c>).
    /// </summary>
    /// <typeparam name="T">The job type.</typeparam>
    /// <returns>The type name.</returns>
    public static string GetTypeName<T>()
        where T : IJob
    {
        return BuildTypeName(typeof(T));
    }

    /// <summary>
    /// Gets the stable type name for a job type (<c>FullName, AssemblyName</c>).
    /// </summary>
    /// <param name="jobType">The job type.</param>
    /// <returns>The type name.</returns>
    public static string GetTypeName(Type jobType)
    {
        return BuildTypeName(jobType);
    }

    /// <summary>
    /// Gets the stable type name for the arguments type of a typed job.
    /// </summary>
    /// <typeparam name="TJob">The job type.</typeparam>
    /// <returns>The args type name, or null if the job takes no arguments.</returns>
    public static string? GetArgsTypeName<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] TJob>()
        where TJob : IJob
    {
        return GetArgsTypeName(typeof(TJob));
    }

    /// <summary>
    /// Gets the stable type name for the arguments type of a typed job.
    /// </summary>
    /// <param name="jobType">The job type.</param>
    /// <returns>The args type name, or null if the job takes no arguments.</returns>
    public static string? GetArgsTypeName([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] Type jobType)
    {
        var jobInterface = jobType
            .GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IJob<>));

        var argsType = jobInterface?.GetGenericArguments()[0];
        return argsType is null ? null : BuildTypeName(argsType);
    }

    /// <summary>
    /// Builds a version-stable type name: <c>Namespace.TypeName, AssemblyName</c>.
    /// </summary>
    private static string BuildTypeName(Type type)
    {
        return $"{type.FullName}, {type.Assembly.GetName().Name}";
    }
}
