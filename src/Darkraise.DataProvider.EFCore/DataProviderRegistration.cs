using System.Collections.Concurrent;
using Darkraise.DataProvider.EFCore.Providers;
using Darkraise.DataProvider.EFCore.Repository;
using Darkraise.DataProvider.Interceptor;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Microsoft.EntityFrameworkCore;

namespace Darkraise.DataProvider.EFCore;

/// <summary>
/// Extension methods for registering DataProvider services with Darkraise's core DI.
/// </summary>
public static class DataProviderRegistration
{
    /// <summary>
    /// Adds a bounded context with the specified provider and connection string.
    /// </summary>
    /// <typeparam name="TContext">The bounded context type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="connectionString">The connection string.</param>
    /// <param name="lifetime">Service lifetime (defaults to Scoped).</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddBoundedContext<TContext>(
        this IServiceRegistry registry,
        IDatabaseProvider provider,
        string connectionString,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
        where TContext : class, IBoundedContext
    {
        return registry.AddBoundedContext<TContext>(provider, connectionString, null, lifetime);
    }

    /// <summary>
    /// Adds a bounded context with the specified provider, connection string, and model configuration.
    /// </summary>
    /// <typeparam name="TContext">The bounded context type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="provider">The database provider.</param>
    /// <param name="connectionString">The connection string.</param>
    /// <param name="modelConfig">Optional model configuration action.</param>
    /// <param name="lifetime">Service lifetime (defaults to Scoped).</param>
    /// <param name="interceptorTypes">Optional interceptor types to register.</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddBoundedContext<TContext>(
        this IServiceRegistry registry,
        IDatabaseProvider provider,
        string connectionString,
        Action<ModelBuilder>? modelConfig,
        ServiceLifetime lifetime = ServiceLifetime.Scoped,
        params Type[] interceptorTypes
    )
        where TContext : class, IBoundedContext
    {
        // Register interceptor types
        foreach (var interceptorType in interceptorTypes)
        {
            if (!registry.IsRegistered(interceptorType))
            {
                registry.Register(interceptorType, interceptorType, ServiceLifetime.Transient);
            }
        }

        // Register the bounded context
        registry.Register(
            typeof(TContext),
            r =>
            {
                var logger = r.GetService<ISimpleLoggerFactory>()?.CreateLogger($"DataProvider.{typeof(TContext).Name}");
                logger?.Debug($"Creating bounded context {typeof(TContext).Name}");

                var interceptors = interceptorTypes.Select(t => (IInterceptor)r.GetRequiredService(t)).ToArray();

                return CreateBoundedContext<TContext>(provider, connectionString, modelConfig, interceptors, logger);
            },
            lifetime
        );

        // Also register as IBoundedContext — but only for the FIRST context. Registering
        // unconditionally means a second bounded context silently steals the shared mapping,
        // so anything resolving IBoundedContext quietly talks to the wrong database.
        if (typeof(TContext) != typeof(IBoundedContext) && typeof(IBoundedContext).IsAssignableFrom(typeof(TContext)))
        {
            if (!registry.IsRegistered(typeof(IBoundedContext)))
            {
                registry.Register(typeof(IBoundedContext), r => r.GetRequiredService<TContext>(), lifetime);
            }
            else
            {
                System.Diagnostics.Trace.TraceWarning(
                    $"IBoundedContext is already mapped; {typeof(TContext).Name} is registered under its own type only. "
                        + "Resolve the concrete context type when using more than one bounded context."
                );
            }
        }

        return registry;
    }

    /// <summary>
    /// Creates a fluent builder for advanced bounded context configuration.
    /// </summary>
    /// <typeparam name="TContext">The bounded context type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <returns>A builder for configuring the bounded context.</returns>
    public static BoundedContextBuilder<TContext> AddBoundedContext<TContext>(this IServiceRegistry registry)
        where TContext : class, IBoundedContext
    {
        return new BoundedContextBuilder<TContext>(registry);
    }

    private static TContext CreateBoundedContext<TContext>(
        IDatabaseProvider provider,
        string connectionString,
        Action<ModelBuilder>? modelConfig,
        IInterceptor[] interceptors,
        ISimpleLogger? logger
    )
        where TContext : class, IBoundedContext
    {
        var optionsBuilder = new DbContextOptionsBuilder<DataContext>();
        provider.Configure(optionsBuilder, connectionString);

        var contextType = typeof(TContext);

        // Find constructor that accepts (DbContextOptions, Action<ModelBuilder>, IInterceptor[])
        var ctor = contextType.GetConstructor([typeof(DbContextOptions), typeof(Action<ModelBuilder>), typeof(IInterceptor[])]);

        if (ctor is not null)
        {
            logger?.Trace($"Creating {contextType.Name} with standard constructor");
            return (TContext)ctor.Invoke([optionsBuilder.Options, modelConfig, interceptors]);
        }

        // Try parameterless constructor. This path cannot receive the configured provider,
        // connection string, model configuration or interceptors, so a context built this way
        // silently ignores everything the caller configured — warn loudly rather than tracing.
        ctor = contextType.GetConstructor([]);
        if (ctor is not null)
        {
            logger?.Warning(
                $"{contextType.Name} has no (DbContextOptions, Action<ModelBuilder>, IInterceptor[]) constructor. "
                    + "Falling back to its parameterless constructor, which DISCARDS the configured provider, "
                    + "connection string, model configuration and interceptors."
            );
            return (TContext)ctor.Invoke([]);
        }

        throw new InvalidOperationException(
            $"Type {contextType.Name} must have a constructor that accepts "
                + "(DbContextOptions options, Action<ModelBuilder>? modelConfiguration, params IInterceptor[] interceptors) "
                + "or a parameterless constructor."
        );
    }
}

/// <summary>
/// Fluent builder for configuring and registering BoundedContext implementations with core DI.
/// </summary>
/// <typeparam name="TContext">The bounded context type to configure.</typeparam>
public sealed class BoundedContextBuilder<TContext>
    where TContext : class, IBoundedContext
{
    private readonly IServiceRegistry _registry;
    private string? _connectionString;
    private IDatabaseProvider? _provider;
    private ServiceLifetime _lifetime = ServiceLifetime.Scoped;
    private Action<ModelBuilder>? _modelConfiguration;
    private readonly List<Type> _interceptorTypes = [];

    internal BoundedContextBuilder(IServiceRegistry registry)
    {
        _registry = registry;
    }

    /// <summary>
    /// Sets the database connection string directly.
    /// </summary>
    /// <param name="connectionString">The connection string to use.</param>
    public BoundedContextBuilder<TContext> UseConnection(string connectionString)
    {
        _connectionString = connectionString;
        return this;
    }

    /// <summary>
    /// Uses a specific database provider.
    /// </summary>
    /// <param name="provider">The database provider instance.</param>
    public BoundedContextBuilder<TContext> UseProvider(IDatabaseProvider provider)
    {
        _provider = provider;
        return this;
    }

    /// <summary>
    /// Configures the service lifetime for the bounded context.
    /// </summary>
    /// <param name="lifetime">The service lifetime (default is Scoped).</param>
    public BoundedContextBuilder<TContext> WithLifetime(ServiceLifetime lifetime)
    {
        _lifetime = lifetime;
        return this;
    }

    /// <summary>
    /// Adds model configuration to be applied when creating the DbContext.
    /// </summary>
    /// <param name="configure">Action to configure the model builder.</param>
    public BoundedContextBuilder<TContext> ConfigureModel(Action<ModelBuilder> configure)
    {
        var existing = _modelConfiguration;
        _modelConfiguration = existing is null
            ? configure
            : mb =>
            {
                existing(mb);
                configure(mb);
            };
        return this;
    }

    /// <summary>
    /// Adds an interceptor to be registered with the bounded context.
    /// </summary>
    /// <typeparam name="TInterceptor">The interceptor type.</typeparam>
    public BoundedContextBuilder<TContext> AddInterceptor<TInterceptor>()
        where TInterceptor : class, IInterceptor
    {
        _interceptorTypes.Add(typeof(TInterceptor));
        return this;
    }

    /// <summary>
    /// Adds an interceptor type to be registered with the bounded context.
    /// </summary>
    /// <param name="interceptorType">The interceptor type.</param>
    public BoundedContextBuilder<TContext> AddInterceptor(Type interceptorType)
    {
        if (!typeof(IInterceptor).IsAssignableFrom(interceptorType))
        {
            throw new ArgumentException($"Type {interceptorType} does not implement IInterceptor", nameof(interceptorType));
        }

        _interceptorTypes.Add(interceptorType);
        return this;
    }

    /// <summary>
    /// Builds and registers the bounded context with the service registry.
    /// </summary>
    /// <returns>The service registry for chaining.</returns>
    public IServiceRegistry Build()
    {
        if (string.IsNullOrEmpty(_connectionString))
        {
            throw new InvalidOperationException("Connection string is required. Call UseConnection() before Build().");
        }

        if (_provider is null)
        {
            throw new InvalidOperationException("Database provider is required. Call UseProvider().");
        }

        return _registry.AddBoundedContext<TContext>(
            _provider,
            _connectionString,
            _modelConfiguration,
            _lifetime,
            _interceptorTypes.ToArray()
        );
    }
}

/// <summary>
/// Registry for database providers, allowing lookup by name.
/// </summary>
public static class DatabaseProviderRegistry
{
    private static readonly ConcurrentDictionary<string, IDatabaseProvider> _providers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Registers a database provider.
    /// </summary>
    /// <param name="provider">The provider to register.</param>
    public static void Register(IDatabaseProvider provider)
    {
        _providers[provider.Name] = provider;
    }

    /// <summary>
    /// Gets a provider by name.
    /// </summary>
    /// <param name="name">The provider name.</param>
    /// <returns>The provider if found, null otherwise.</returns>
    public static IDatabaseProvider? GetProvider(string name)
    {
        return _providers.TryGetValue(name, out var provider) ? provider : null;
    }

    /// <summary>
    /// Checks if a provider is registered.
    /// </summary>
    /// <param name="name">The provider name.</param>
    public static bool IsRegistered(string name) => _providers.ContainsKey(name);
}
