using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;
using Darkraise.Serialization;

namespace Darkraise.Jobs;

/// <summary>
/// Extension methods for registering background job services with the DI container.
/// </summary>
public static class JobsRegistration
{
    /// <summary>
    /// Adds background job services with default options and file storage.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <returns>A builder for further configuration.</returns>
    public static JobsBuilder AddJobs(this IServiceRegistry registry)
    {
        return registry.AddJobs(_ => { });
    }

    /// <summary>
    /// Adds background job services with custom options and file storage.
    /// </summary>
    /// <param name="registry">The service registry.</param>
    /// <param name="configure">Action to configure job options.</param>
    /// <returns>A builder for further configuration.</returns>
    public static JobsBuilder AddJobs(this IServiceRegistry registry, Action<JobsOptions> configure)
    {
        var options = new JobsOptions();
        configure(options);

        // Register options
        registry.RegisterInstance(typeof(JobsOptions), options);

        // Register the in-process cancellation signal. Both the client (which requests
        // cancellation) and the executor (which registers each running job) must share one
        // instance, so it is a singleton and registered before either of them.
        if (!registry.IsRegistered(typeof(IJobCancellationSignal)))
        {
            registry.Register(typeof(IJobCancellationSignal), _ => new JobCancellationSignal(), ServiceLifetime.Singleton);
        }

        // Register file storage as default if no storage registered
        if (!registry.IsRegistered(typeof(IJobStorage)))
        {
            registry.Register(
                typeof(IJobStorage),
                r =>
                {
                    var fileOptions = r.GetService<FileStorageOptions>() ?? new FileStorageOptions();
                    return new FileJobStorage(fileOptions);
                },
                ServiceLifetime.Singleton
            );
        }

        // Register client
        if (!registry.IsRegistered(typeof(IJobClient)))
        {
            registry.Register(
                typeof(IJobClient),
                r =>
                {
                    var storage = r.GetRequiredService<IJobStorage>();
                    var opts = r.GetRequiredService<JobsOptions>();
                    var signal = r.GetService<IJobCancellationSignal>();
                    return new JobClient(storage, opts, signal, r.GetRequiredService<JobRegistry>());
                },
                ServiceLifetime.Singleton
            );
        }

        // Register monitor
        if (!registry.IsRegistered(typeof(IJobMonitor)))
        {
            registry.Register(
                typeof(IJobMonitor),
                r =>
                {
                    var storage = r.GetRequiredService<IJobStorage>();
                    return new JobMonitor(storage);
                },
                ServiceLifetime.Singleton
            );
        }

        // Register server
        if (!registry.IsRegistered(typeof(IJobServer)))
        {
            registry.Register(
                typeof(IJobServer),
                r =>
                {
                    var storage = r.GetRequiredService<IJobStorage>();
                    var scopeFactory = r.GetRequiredService<IServiceScopeFactory>();
                    var opts = r.GetRequiredService<JobsOptions>();
                    var logger = r.GetService<ISimpleLoggerFactory>()?.CreateLogger("Jobs.Server");
                    var signal = r.GetService<IJobCancellationSignal>();
                    return new JobServer(storage, scopeFactory, opts, logger, signal, r.GetRequiredService<JobRegistry>());
                },
                ServiceLifetime.Singleton
            );
        }

        var builder = new JobsBuilder(registry);
        builder.Registry.Options = JsonResolution.Create(Constants.DefaultSerializerOptions, options.TypeInfoResolver);
        return builder;
    }

    /// <summary>
    /// Adds background job services with a custom storage type and default options.
    /// </summary>
    /// <typeparam name="TStorage">The storage implementation type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <returns>A builder for further configuration.</returns>
    public static JobsBuilder AddJobs<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStorage>(
        this IServiceRegistry registry
    )
        where TStorage : class, IJobStorage
    {
        return registry.AddJobs<TStorage>(_ => { });
    }

    /// <summary>
    /// Adds background job services with a custom storage type and custom options.
    /// </summary>
    /// <typeparam name="TStorage">The storage implementation type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="configure">Action to configure job options.</param>
    /// <returns>A builder for further configuration.</returns>
    public static JobsBuilder AddJobs<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStorage>(
        this IServiceRegistry registry,
        Action<JobsOptions> configure
    )
        where TStorage : class, IJobStorage
    {
        registry.Register(typeof(IJobStorage), typeof(TStorage), ServiceLifetime.Singleton);
        return registry.AddJobs(configure);
    }
}
