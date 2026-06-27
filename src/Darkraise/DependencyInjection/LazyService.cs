using System.Diagnostics.CodeAnalysis;

namespace Darkraise.DependencyInjection;

/// <summary>
/// A lazy resolver that defers service resolution until first access.
/// </summary>
/// <typeparam name="T">The service type to resolve.</typeparam>
public class LazyService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T> : Lazy<T>
    where T : class
{
    /// <summary>
    /// Creates a new lazy service resolver.
    /// </summary>
    /// <param name="resolver">The service resolver.</param>
    public LazyService(IServiceResolver resolver)
        : base(() => resolver.GetRequiredService<T>()) { }
}

/// <summary>
/// A lazy resolver that defers keyed service resolution until first access.
/// </summary>
/// <typeparam name="T">The service type to resolve.</typeparam>
public class KeyedLazyService<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>
    : Lazy<T>
    where T : class
{
    /// <summary>
    /// Creates a new keyed lazy service resolver.
    /// </summary>
    /// <param name="resolver">The service resolver.</param>
    /// <param name="key">The service key.</param>
    public KeyedLazyService(IServiceResolver resolver, string key)
        : base(() => resolver.GetRequiredKeyedService<T>(ValidateKey(key))) { }

    private static string ValidateKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key;
    }
}
