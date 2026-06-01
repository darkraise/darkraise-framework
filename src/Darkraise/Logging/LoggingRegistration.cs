using Darkraise.DependencyInjection;

namespace Darkraise.Logging;

/// <summary>
/// Extension methods for registering logging services with the DI container.
/// </summary>
public static class LoggingRegistration
{
    /// <summary>
    /// Adds logging services to the container with default configuration (console sink, Information level).
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddLogging(this IServiceRegistry registry)
    {
        return registry.AddLogging(_ => { });
    }

    /// <summary>
    /// Adds logging services to the container with custom configuration.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <param name="configure">Action to configure the logger factory builder.</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddLogging(this IServiceRegistry registry, Action<SimpleLoggerFactoryBuilder> configure)
    {
        var builder = new SimpleLoggerFactoryBuilder();
        configure(builder);
        var factory = builder.Build();

        registry.AddSingleton<ISimpleLoggerFactory>(factory);

        // Register non-generic ISimpleLogger resolved with a "Default" category name.
        registry.Register(
            typeof(ISimpleLogger),
            r =>
            {
                var loggerFactory = r.GetRequiredService<ISimpleLoggerFactory>();
                return loggerFactory.CreateLogger("Default");
            },
            ServiceLifetime.Transient
        );

        // The core ServiceContainer does not support open generic registration.
        // Register a Func<Type, ISimpleLogger> delegate so code can create category-specific
        // loggers without coupling to ISimpleLoggerFactory directly.
        // For typed ISimpleLogger<T> injection, use AddLoggerFor<T>() or inject
        // ISimpleLoggerFactory and call CreateLogger<T>() yourself.
        registry.Register(
            typeof(Func<Type, ISimpleLogger>),
            r =>
            {
                var loggerFactory = r.GetRequiredService<ISimpleLoggerFactory>();
                return (Func<Type, ISimpleLogger>)(t => loggerFactory.CreateLogger(t.FullName ?? t.Name));
            },
            ServiceLifetime.Singleton
        );

        return registry;
    }

    /// <summary>
    /// Adds console logging with the specified minimum level.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <param name="minimumLevel">The minimum log level.</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddConsoleLogging(this IServiceRegistry registry, LogLevel minimumLevel = LogLevel.Information)
    {
        return registry.AddLogging(builder => builder.MinimumLevel(minimumLevel).AddConsoleSink());
    }

    /// <summary>
    /// Adds file logging with the specified configuration.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <param name="path">The log file path.</param>
    /// <param name="minimumLevel">The minimum log level.</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddFileLogging(
        this IServiceRegistry registry,
        string path,
        LogLevel minimumLevel = LogLevel.Information
    )
    {
        return registry.AddLogging(builder => builder.MinimumLevel(minimumLevel).AddFileSink(path));
    }

    /// <summary>
    /// Adds both console and file logging.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <param name="filePath">The log file path.</param>
    /// <param name="minimumLevel">The minimum log level.</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddConsoleAndFileLogging(
        this IServiceRegistry registry,
        string filePath,
        LogLevel minimumLevel = LogLevel.Information
    )
    {
        return registry.AddLogging(builder => builder.MinimumLevel(minimumLevel).AddConsoleSink().AddFileSink(filePath));
    }

    /// <summary>
    /// Registers <see cref="ISimpleLogger{T}"/> for the specified category type so it can be
    /// resolved directly from the container.
    /// </summary>
    /// <remarks>
    /// The core <c>ServiceContainer</c> does not support open generic registration.
    /// Call this method for each concrete type whose constructor injects
    /// <see cref="ISimpleLogger{T}"/>. Alternatively, inject
    /// <see cref="ISimpleLoggerFactory"/> and call <c>CreateLogger&lt;T&gt;()</c>.
    /// </remarks>
    /// <typeparam name="T">The category type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <returns>The registry for chaining.</returns>
    public static IServiceRegistry AddLoggerFor<T>(this IServiceRegistry registry)
    {
        registry.Register(
            typeof(ISimpleLogger<T>),
            r =>
            {
                var loggerFactory = r.GetRequiredService<ISimpleLoggerFactory>();
                return loggerFactory.CreateLogger<T>();
            },
            ServiceLifetime.Transient
        );

        return registry;
    }
}
