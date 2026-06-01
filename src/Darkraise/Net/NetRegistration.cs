using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Darkraise.Net.ProxyProviders;

namespace Darkraise.Net;

/// <summary>
/// Extension methods for registering Darkraise.Net services.
/// </summary>
public static class NetRegistration
{
    /// <summary>
    /// Adds proxy service with all built-in providers.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <returns>The service registry for chaining.</returns>
    public static IServiceRegistry AddProxyService(this IServiceRegistry registry)
    {
        // Register built-in providers
        ProxyProviderRegistry.Register<FreeProxyListProvider>();
        ProxyProviderRegistry.Register<SslProxiesProvider>();
        ProxyProviderRegistry.Register<ProxyScrapeProvider>();
        ProxyProviderRegistry.Register<GimmeProxyProvider>();
        ProxyProviderRegistry.Register<OpenProxyProvider>();
        ProxyProviderRegistry.Register<ProxyListProvider>();
        ProxyProviderRegistry.Register<PubProxyProvider>();

        // Register services
        registry.AddSingleton<IPinger, Pinger>();
        registry.AddSingleton<ProxyService>(r => new ProxyService(
            r.GetRequiredService<IPinger>(),
            r.GetService<ISimpleLoggerFactory>()
        ));

        return registry;
    }

    /// <summary>
    /// Adds proxy service without any pre-registered providers.
    /// Use this when you want to register providers manually.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <returns>The service registry for chaining.</returns>
    public static IServiceRegistry AddProxyServiceCore(this IServiceRegistry registry)
    {
        registry.AddSingleton<IPinger, Pinger>();
        registry.AddSingleton<ProxyService>(r => new ProxyService(
            r.GetRequiredService<IPinger>(),
            r.GetService<ISimpleLoggerFactory>()
        ));
        return registry;
    }

    /// <summary>
    /// Registers a custom proxy provider.
    /// </summary>
    /// <typeparam name="TProvider">The provider type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="name">Optional custom name for the provider.</param>
    /// <returns>The service registry for chaining.</returns>
    public static IServiceRegistry AddProxyProvider<TProvider>(this IServiceRegistry registry, string? name = null)
        where TProvider : IProxyProvider, new()
    {
        ProxyProviderRegistry.Register<TProvider>(name);
        return registry;
    }

    /// <summary>
    /// Registers a custom proxy provider instance.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <param name="provider">The provider instance.</param>
    /// <param name="name">Optional custom name for the provider.</param>
    /// <returns>The service registry for chaining.</returns>
    public static IServiceRegistry AddProxyProvider(this IServiceRegistry registry, IProxyProvider provider, string? name = null)
    {
        ProxyProviderRegistry.Register(provider, name);
        return registry;
    }
}
