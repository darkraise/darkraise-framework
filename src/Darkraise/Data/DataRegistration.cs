using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>Registers a <see cref="DbContext"/> type and its options with the container (EF Core's <c>AddDbContext</c>).</summary>
[Experimental("DRDATA001")]
public static class DataRegistration
{
    internal const string LogCategory = "Darkraise.Data.DbContext";

    /// <summary>
    /// Registers <typeparamref name="TContext"/>, constructed by the container, and its
    /// <see cref="DbContextOptions{TContext}"/>, built by <paramref name="configure"/> on a new builder each time they are
    /// resolved. Both take <paramref name="lifetime"/>. With no logger configured, a registered
    /// <see cref="ISimpleLoggerFactory"/> supplies one of category <c>Darkraise.Data.DbContext</c>.
    /// </summary>
    /// <param name="registry">The container.</param>
    /// <param name="configure">Configures the options, as <c>o =&gt; o.UsePostgres(connectionString)</c>.</param>
    /// <param name="lifetime">The lifetime of the context and its options; scoped by default.</param>
    /// <returns>The container.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TContext"/> is already registered.</exception>
    public static IServiceRegistry AddDbContext<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties
        )]
            TContext
    >(
        this IServiceRegistry registry,
        Action<DbContextOptionsBuilder<TContext>> configure,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(configure);
        return registry.AddDbContext<TContext>((_, builder) => configure(builder), lifetime);
    }

    /// <summary>
    /// Registers <typeparamref name="TContext"/> as <see cref="AddDbContext{TContext}(IServiceRegistry, Action{DbContextOptionsBuilder{TContext}}, ServiceLifetime)"/>
    /// does, with a <paramref name="configure"/> that reads other services from the resolver.
    /// </summary>
    /// <param name="registry">The container.</param>
    /// <param name="configure">Configures the options from the resolver of the resolution that builds them.</param>
    /// <param name="lifetime">The lifetime of the context and its options; scoped by default.</param>
    /// <returns>The container.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TContext"/> is already registered.</exception>
    public static IServiceRegistry AddDbContext<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties
        )]
            TContext
    >(
        this IServiceRegistry registry,
        Action<IServiceResolver, DbContextOptionsBuilder<TContext>> configure,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(configure);
        if (registry.IsRegistered(typeof(TContext)))
        {
            throw new InvalidOperationException(
                $"DbContext {typeof(TContext).FullName} is already registered; AddDbContext registers a context type once."
            );
        }

        registry.Register(
            typeof(DbContextOptions<TContext>),
            resolver =>
            {
                var builder = new DbContextOptionsBuilder<TContext>();
                configure(resolver, builder);
                if (builder.Options.Logger is null && resolver.GetService<ISimpleLoggerFactory>() is { } factory)
                    builder.UseLogger(factory.CreateLogger(LogCategory));
                return builder.Options;
            },
            lifetime
        );
        // A context that takes the non-generic options gets the first registered context's, as EF Core's TryAdd does.
        if (!registry.IsRegistered(typeof(DbContextOptions)))
        {
            registry.Register(
                typeof(DbContextOptions),
                resolver => resolver.GetRequiredService<DbContextOptions<TContext>>(),
                lifetime
            );
        }
        registry.Register(typeof(TContext), typeof(TContext), lifetime);
        return registry;
    }
}
