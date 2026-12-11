using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Jobs;

/// <summary>
/// Fluent builder for configuring the background jobs system.
/// </summary>
public sealed class JobsBuilder
{
    private readonly IServiceRegistry _registry;

    internal JobsBuilder(IServiceRegistry registry)
    {
        _registry = registry;
        Registry = RegistryOf(registry);
    }

    internal JobRegistry Registry { get; }

    /// <summary>
    /// Registers a job type that takes no arguments with the DI container and the job registry.
    /// </summary>
    /// <typeparam name="TJob">The job type to register.</typeparam>
    /// <returns>The builder for chaining.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TJob"/> implements <see cref="IJob{TArgs}"/>.</exception>
    public JobsBuilder AddJob<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            TJob
    >()
        where TJob : class, IJob
    {
        Registry.Add<TJob>();
        RegisterJob(typeof(TJob));
        return this;
    }

    /// <summary>
    /// Registers a job type that takes <typeparamref name="TArgs"/> with the DI container and the job registry.
    /// </summary>
    /// <typeparam name="TJob">The job type to register.</typeparam>
    /// <typeparam name="TArgs">The job's arguments type.</typeparam>
    /// <returns>The builder for chaining.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TJob"/> is already registered with other arguments.</exception>
    public JobsBuilder AddJob<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            TJob,
        TArgs
    >()
        where TJob : class, IJob<TArgs>
    {
        Registry.Add<TJob, TArgs>();
        RegisterJob(typeof(TJob));
        return this;
    }

    /// <summary>
    /// Configures file-based storage with the specified options.
    /// </summary>
    /// <param name="configure">Action to configure file storage options.</param>
    /// <returns>The builder for chaining.</returns>
    public JobsBuilder ConfigureFileStorage(Action<FileStorageOptions> configure)
    {
        var options = new FileStorageOptions();
        configure(options);
        _registry.RegisterInstance(typeof(FileStorageOptions), options);

        // Only supply file storage when nothing else has claimed IJobStorage. Registering
        // unconditionally silently discarded a UseStorage<T>() call made earlier in the chain.
        if (!_registry.IsRegistered(typeof(IJobStorage)))
        {
            _registry.Register(
                typeof(IJobStorage),
                r =>
                {
                    var fileOptions = r.GetService<FileStorageOptions>() ?? new FileStorageOptions();
                    return new FileJobStorage(fileOptions, r.GetService<ISimpleLoggerFactory>()?.CreateLogger("Jobs.Storage"));
                },
                ServiceLifetime.Singleton
            );
        }

        return this;
    }

    /// <summary>
    /// Registers a custom storage implementation.
    /// </summary>
    /// <typeparam name="TStorage">The storage implementation type.</typeparam>
    /// <returns>The builder for chaining.</returns>
    public JobsBuilder UseStorage<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TStorage>()
        where TStorage : class, IJobStorage
    {
        _registry.Register(typeof(IJobStorage), typeof(TStorage), ServiceLifetime.Singleton);
        return this;
    }

    /// <summary>
    /// Registers a custom storage instance.
    /// </summary>
    /// <param name="storage">The storage instance.</param>
    /// <returns>The builder for chaining.</returns>
    public JobsBuilder UseStorage(IJobStorage storage)
    {
        _registry.RegisterInstance(typeof(IJobStorage), storage);
        return this;
    }

    /// <summary>
    /// Registers a factory as the singleton storage, in place of any storage registered before. The factory runs
    /// when the storage is first resolved.
    /// </summary>
    /// <param name="factory">Builds the storage from the container.</param>
    /// <returns>The builder for chaining.</returns>
    internal JobsBuilder UseStorage(Func<IServiceResolver, IJobStorage> factory)
    {
        _registry.Register(typeof(IJobStorage), factory, ServiceLifetime.Singleton);
        return this;
    }

    private static JobRegistry RegistryOf(IServiceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (registry is not IServiceResolver resolver)
        {
            throw new NotSupportedException(
                $"Job registration needs a registry that is also an {nameof(IServiceResolver)}; {registry.GetType().FullName} is not."
            );
        }

        if (resolver.GetService<JobRegistry>() is not { } jobs)
        {
            jobs = new JobRegistry();
            registry.RegisterInstance(typeof(JobRegistry), jobs);
        }

        return jobs;
    }

    private void RegisterJob(
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            Type jobType
    )
    {
        if (!_registry.IsRegistered(jobType))
        {
            _registry.Register(jobType, jobType, ServiceLifetime.Scoped);
        }

        foreach (
            var iface in jobType
                .GetInterfaces()
                .Where(i => i == typeof(IJob) || (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IJob<>)))
        )
        {
            // Register the concrete type by its interfaces for reflection-based resolution
            if (!_registry.IsRegistered(iface))
            {
                _registry.Register(iface, r => r.GetRequiredService(jobType), ServiceLifetime.Scoped);
            }
        }
    }
}
