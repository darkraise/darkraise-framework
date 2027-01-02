using Darkraise.DependencyInjection;
using Darkraise.Logging;

namespace Darkraise.Llm.Http;

/// <summary>Registers the client of a provider under everything it can do.</summary>
internal static class ClientRegistration
{
    private static readonly Type[] Interfaces =
    [
        typeof(IChatClient),
        typeof(IEmbeddingClient),
        typeof(ITokenCounter),
        typeof(IModelCatalog),
    ];

    /// <summary>Registers one client as itself and as each interface of this module that it has, always the same instance.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="configure">Sets the options, when the client is made.</param>
    /// <param name="create">Makes the client.</param>
    /// <param name="key">The key of all the services, or null for none.</param>
    internal static IServiceRegistry Add<TClient, TOptions>(
        IServiceRegistry registry,
        Action<TOptions> configure,
        Func<TOptions, TClient> create,
        string? key
    )
        where TClient : class, IChatClient
        where TOptions : LlmClientOptions, new()
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(configure);

        Register(typeof(TClient), resolver =>
        {
            var options = new TOptions();
            configure(options);
            options.Logger ??= resolver.GetService<ISimpleLoggerFactory>()?.CreateLogger<TClient>();
            return create(options);
        });
        foreach (var type in Interfaces.Where(type => type.IsAssignableFrom(typeof(TClient))))
            Register(type, resolver =>
                key is null
                    ? resolver.GetRequiredService(typeof(TClient))
                    : resolver.GetRequiredKeyedService(key, typeof(TClient))
            );
        return registry;

        void Register(Type type, Func<IServiceResolver, object> factory)
        {
            if (key is null)
                registry.Register(type, factory, ServiceLifetime.Singleton);
            else
                registry.Register(key, type, factory, ServiceLifetime.Singleton);
        }
    }
}
