using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Jobs;

/// <summary>
/// Builds the stored names of job and argument types in <c>FullName, AssemblyName</c> format (no version),
/// which stays stable across assembly version bumps.
/// </summary>
internal static class JobTypeResolver
{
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
