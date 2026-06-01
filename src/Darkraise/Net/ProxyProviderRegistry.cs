namespace Darkraise.Net;

/// <summary>
/// Registry for proxy providers. Providers register themselves by name
/// and can be looked up without requiring keyed DI services.
/// </summary>
public static class ProxyProviderRegistry
{
    private static readonly Dictionary<string, Func<IProxyProvider>> _factories = [];
    private static readonly List<string> _registeredNames = [];
    private static readonly object _lock = new();

    /// <summary>
    /// Gets the names of all registered providers.
    /// </summary>
    public static IReadOnlyList<string> RegisteredProviders
    {
        get
        {
            lock (_lock)
            {
                return _registeredNames.ToList();
            }
        }
    }

    /// <summary>
    /// Registers a proxy provider factory by name.
    /// </summary>
    /// <typeparam name="T">The provider type.</typeparam>
    /// <param name="name">Optional custom name. If null, uses the type's full name.</param>
    public static void Register<T>(string? name = null)
        where T : IProxyProvider, new()
    {
        var key = name ?? typeof(T).FullName!;
        lock (_lock)
        {
            if (_factories.TryAdd(key, () => new T()))
                _registeredNames.Add(key);
        }
    }

    /// <summary>
    /// Registers a proxy provider instance.
    /// </summary>
    /// <param name="provider">The provider instance.</param>
    /// <param name="name">Optional custom name. If null, uses the provider's Name property.</param>
    public static void Register(IProxyProvider provider, string? name = null)
    {
        var key = name ?? provider.Name;
        lock (_lock)
        {
            if (_factories.TryAdd(key, () => provider))
                _registeredNames.Add(key);
        }
    }

    /// <summary>
    /// Gets a provider by name.
    /// </summary>
    /// <param name="name">The provider name.</param>
    /// <returns>The provider instance, or null if not found.</returns>
    public static IProxyProvider? Get(string name)
    {
        lock (_lock)
        {
            return _factories.TryGetValue(name, out var factory) ? factory() : null;
        }
    }

    /// <summary>
    /// Gets a provider by name, throwing if not found.
    /// </summary>
    /// <param name="name">The provider name.</param>
    /// <returns>The provider instance.</returns>
    /// <exception cref="InvalidOperationException">Thrown if provider not found.</exception>
    public static IProxyProvider GetRequired(string name)
    {
        return Get(name) ?? throw new InvalidOperationException($"Proxy provider '{name}' is not registered.");
    }

    /// <summary>
    /// Checks if a provider is registered.
    /// </summary>
    /// <param name="name">The provider name.</param>
    public static bool IsRegistered(string name)
    {
        lock (_lock)
        {
            return _factories.ContainsKey(name);
        }
    }

    /// <summary>
    /// Removes a provider from the registry.
    /// </summary>
    /// <param name="name">The provider name to remove.</param>
    /// <returns>True if removed, false if not found.</returns>
    public static bool Unregister(string name)
    {
        lock (_lock)
        {
            if (_factories.Remove(name))
            {
                _registeredNames.Remove(name);
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Clears all registered providers.
    /// </summary>
    public static void Clear()
    {
        lock (_lock)
        {
            _factories.Clear();
            _registeredNames.Clear();
        }
    }
}
