using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.DependencyInjection;
using Darkraise.Extensions;
using Darkraise.Jobs.Storage;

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
    }

    /// <summary>
    /// Registers a specific job type with the DI container.
    /// </summary>
    /// <typeparam name="TJob">The job type to register.</typeparam>
    /// <returns>The builder for chaining.</returns>
    public JobsBuilder AddJob<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.Interfaces
        )]
            TJob
    >()
        where TJob : class, IJob
    {
        if (!_registry.IsRegistered(typeof(TJob)))
        {
            _registry.Register(typeof(TJob), typeof(TJob), ServiceLifetime.Scoped);
        }

        // Also register by IJob interface for resolution
        RegisterJobInterfaces(typeof(TJob));

        return this;
    }

    /// <summary>
    /// Scans the specified assembly for all job types and registers them.
    /// </summary>
    /// <param name="assembly">The assembly to scan.</param>
    /// <returns>The builder for chaining.</returns>
    [RequiresUnreferencedCode(
        "Scans the assembly for job types via reflection; the discovered types and their members may be trimmed."
    )]
    public JobsBuilder AddJobs(Assembly assembly)
    {
        var jobTypes = assembly
            .GetLoadableTypes()
            .Where(t => t is { IsAbstract: false, IsClass: true })
            .Where(t =>
                t.GetInterfaces()
                    .Any(i => i == typeof(IJob) || (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IJob<>)))
            );

        foreach (var jobType in jobTypes)
        {
            if (!_registry.IsRegistered(jobType))
            {
                _registry.Register(jobType, jobType, ServiceLifetime.Scoped);
            }

            RegisterJobInterfaces(jobType);
        }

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
                    return new FileJobStorage(fileOptions);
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

    private void RegisterJobInterfaces([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] Type jobType)
    {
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
