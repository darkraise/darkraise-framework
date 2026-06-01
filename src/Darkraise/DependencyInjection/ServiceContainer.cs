using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Darkraise.Logging;

namespace Darkraise.DependencyInjection;

/// <summary>
/// A lightweight dependency injection container.
/// </summary>
public sealed class ServiceContainer : IServiceRegistry, IServiceResolver, IServiceScopeFactory, IDisposable, IAsyncDisposable
{
    private readonly ConcurrentDictionary<ServiceKey, ServiceRegistration> _descriptors = new();
    private readonly ConcurrentDictionary<ServiceKey, object> _singletons = new();
    private readonly List<IDisposable> _disposables = [];
    private readonly List<IAsyncDisposable> _asyncDisposables = [];
    private readonly object _lock = new();
    private static readonly AsyncLocal<HashSet<Type>?> t_resolutionStack = new();
    private ISimpleLogger? _logger;
    private int _disposed;

    /// <summary>
    /// Creates a new service container.
    /// </summary>
    public ServiceContainer()
    {
        // Register self
        RegisterInstance(typeof(IServiceResolver), this);
        RegisterInstance(typeof(IServiceScopeFactory), this);
        RegisterInstance(typeof(IServiceRegistry), this);
    }

    /// <summary>
    /// Enables diagnostic logging for the container.
    /// Call this after registering logging services.
    /// </summary>
    public ServiceContainer EnableLogging()
    {
        _logger = (GetService(typeof(ISimpleLoggerFactory)) as ISimpleLoggerFactory)?.CreateLogger("ServiceContainer");
        _logger?.Debug("Container logging enabled");
        return this;
    }

    #region IServiceRegistry

    /// <inheritdoc />
    public IServiceRegistry Register(
        Type serviceType,
        Func<IServiceResolver, object> factory,
        ServiceLifetime lifetime = ServiceLifetime.Transient
    )
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(factory);

        var key = new ServiceKey(serviceType, null);
        _descriptors[key] = ServiceRegistration.FromFactory(serviceType, factory, lifetime);
        if (_singletons.TryRemove(key, out var removedSingleton))
            DisposeSafe(removedSingleton);
        _logger?.Trace($"Registered {serviceType.Name} with factory ({lifetime})");
        return this;
    }

    /// <inheritdoc />
    public IServiceRegistry Register(
        Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType,
        ServiceLifetime lifetime = ServiceLifetime.Transient
    )
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(implementationType);

        if (!serviceType.IsAssignableFrom(implementationType))
        {
            throw new ArgumentException($"Type {implementationType.Name} is not assignable to {serviceType.Name}");
        }

        var key = new ServiceKey(serviceType, null);
        _descriptors[key] = ServiceRegistration.FromType(serviceType, implementationType, lifetime);
        if (_singletons.TryRemove(key, out var removedSingleton))
            DisposeSafe(removedSingleton);
        _logger?.Trace($"Registered {serviceType.Name} -> {implementationType.Name} ({lifetime})");
        return this;
    }

    /// <inheritdoc />
    public IServiceRegistry RegisterInstance(Type serviceType, object instance)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(instance);

        if (!serviceType.IsInstanceOfType(instance))
        {
            throw new ArgumentException($"Instance of type {instance.GetType().Name} is not assignable to {serviceType.Name}");
        }

        var key = new ServiceKey(serviceType, null);
        _descriptors[key] = ServiceRegistration.FromInstance(serviceType, instance);
        _singletons[key] = instance;
        _logger?.Trace($"Registered {serviceType.Name} with instance");
        return this;
    }

    /// <inheritdoc />
    public bool IsRegistered(Type serviceType)
    {
        return _descriptors.ContainsKey(new ServiceKey(serviceType, null));
    }

    /// <inheritdoc />
    public IServiceRegistry Register(
        string key,
        Type serviceType,
        Func<IServiceResolver, object> factory,
        ServiceLifetime lifetime = ServiceLifetime.Transient
    )
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(factory);

        var svcKey = new ServiceKey(serviceType, key);
        _descriptors[svcKey] = ServiceRegistration.FromFactory(serviceType, factory, lifetime, key);
        if (_singletons.TryRemove(svcKey, out var removedSingleton1))
            DisposeSafe(removedSingleton1);
        _logger?.Trace($"Registered {svcKey} with factory ({lifetime})");
        return this;
    }

    /// <inheritdoc />
    public IServiceRegistry Register(
        string key,
        Type serviceType,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementationType,
        ServiceLifetime lifetime = ServiceLifetime.Transient
    )
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(implementationType);

        if (!serviceType.IsAssignableFrom(implementationType))
        {
            throw new ArgumentException($"Type {implementationType.Name} is not assignable to {serviceType.Name}");
        }

        var svcKey = new ServiceKey(serviceType, key);
        _descriptors[svcKey] = ServiceRegistration.FromType(serviceType, implementationType, lifetime, key);
        if (_singletons.TryRemove(svcKey, out var removedSingleton2))
            DisposeSafe(removedSingleton2);
        _logger?.Trace($"Registered {svcKey} -> {implementationType.Name} ({lifetime})");
        return this;
    }

    /// <inheritdoc />
    public IServiceRegistry RegisterInstance(string key, Type serviceType, object instance)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(instance);

        if (!serviceType.IsInstanceOfType(instance))
        {
            throw new ArgumentException($"Instance of type {instance.GetType().Name} is not assignable to {serviceType.Name}");
        }

        var svcKey = new ServiceKey(serviceType, key);
        _descriptors[svcKey] = ServiceRegistration.FromInstance(serviceType, instance, key);
        _singletons[svcKey] = instance;
        _logger?.Trace($"Registered {svcKey} with instance");
        return this;
    }

    /// <inheritdoc />
    public bool IsRegistered(string key, Type serviceType)
    {
        return _descriptors.ContainsKey(new ServiceKey(serviceType, key));
    }

    #endregion

    #region IServiceResolver

    /// <inheritdoc />
    public object? GetService(Type serviceType)
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(ServiceContainer));

        if (!_descriptors.TryGetValue(new ServiceKey(serviceType, null), out var descriptor))
        {
            _logger?.Trace($"Service {serviceType.Name} not found");
            return null;
        }

        return ResolveDescriptor(descriptor, null);
    }

    /// <inheritdoc />
    public object GetRequiredService(Type serviceType)
    {
        var service = GetService(serviceType);
        if (service is null)
        {
            _logger?.Warning($"Required service {serviceType.Name} is not registered");
            throw new InvalidOperationException($"Service of type {serviceType.Name} is not registered");
        }
        return service;
    }

    /// <inheritdoc />
    public object? GetKeyedService(string key, Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(ServiceContainer));

        if (!_descriptors.TryGetValue(new ServiceKey(serviceType, key), out var descriptor))
        {
            _logger?.Trace($"Service {serviceType.Name}[{key}] not found");
            return null;
        }

        return ResolveDescriptor(descriptor, null);
    }

    /// <inheritdoc />
    public object GetRequiredKeyedService(string key, Type serviceType)
    {
        var service = GetKeyedService(key, serviceType);
        if (service is null)
        {
            _logger?.Warning($"Required keyed service {serviceType.Name}[{key}] is not registered");
            throw new InvalidOperationException($"Service of type {serviceType.Name} with key '{key}' is not registered");
        }
        return service;
    }

    #endregion

    #region IServiceScopeFactory

    /// <inheritdoc />
    public IServiceScope CreateScope()
    {
        _logger?.Trace("Creating new service scope");
        return new ServiceScope(this, _logger);
    }

    #endregion

    internal object? ResolveDescriptor(ServiceRegistration descriptor, ServiceScope? scope)
    {
        // Instance registration
        if (descriptor.Instance is not null)
        {
            return descriptor.Instance;
        }

        var svcKey = descriptor.ServiceKey;

        // Singleton - check cache first
        if (descriptor.Lifetime == ServiceLifetime.Singleton)
        {
            if (_singletons.TryGetValue(svcKey, out var cached))
            {
                return cached;
            }

            lock (_lock)
            {
                if (_singletons.TryGetValue(svcKey, out cached))
                {
                    return cached;
                }

                _logger?.Trace($"Creating singleton {svcKey}");
                var instance = CreateInstance(descriptor, scope);
                _singletons[svcKey] = instance;
                TrackDisposable(instance);
                return instance;
            }
        }

        // Scoped - use scope cache
        if (descriptor.Lifetime == ServiceLifetime.Scoped)
        {
            if (scope is null)
            {
                _logger?.Warning(
                    $"Scoped service {svcKey} resolved from root container. "
                        + "This may lead to unexpected behavior. Use CreateScope() to create a scope first."
                );
                throw new InvalidOperationException(
                    $"Cannot resolve scoped service '{svcKey}' from root container. "
                        + "Use CreateScope() to create a scope first."
                );
            }
            return scope.GetOrCreate(descriptor, () => CreateInstance(descriptor, scope));
        }

        // Transient - always create new
        _logger?.Trace($"Creating transient {svcKey}");
        var transientInstance = CreateInstance(descriptor, scope);
        if (scope is not null)
        {
            scope.TrackDisposable(transientInstance);
        }
        else if (transientInstance is IDisposable)
        {
            _logger?.Warning(
                $"Transient IDisposable service {svcKey} resolved from root container. "
                    + "The caller is responsible for disposing this instance."
            );
        }
        return transientInstance;
    }

    private object CreateInstance(ServiceRegistration descriptor, ServiceScope? scope)
    {
        IServiceResolver resolver = scope?.Resolver ?? this;

        // Factory registration
        if (descriptor.Factory is not null)
        {
            var instance = descriptor.Factory(resolver);
            InitializeInstance(instance, resolver);
            return instance;
        }

        // Type registration - use constructor injection
        if (descriptor.ImplementationType is not null)
        {
            var instance = CreateFromType(descriptor.ImplementationType, resolver);
            InitializeInstance(instance, resolver);
            return instance;
        }

        throw new InvalidOperationException($"Cannot create instance of {descriptor.ServiceKey}");
    }

    private void InitializeInstance(object instance, IServiceResolver resolver)
    {
        if (instance is IInstantiation instantiation)
        {
            _logger?.Trace($"Initializing {instance.GetType().Name}");
            instantiation.Initialize(resolver);
        }
    }

    private object CreateFromType(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type,
        IServiceResolver resolver
    )
    {
        // Circular dependency detection
        var stack = t_resolutionStack.Value ??= [];
        if (!stack.Add(type))
        {
            var chain = string.Join(" -> ", stack.Select(t => t.Name)) + " -> " + type.Name;
            throw new InvalidOperationException($"Circular dependency detected: {chain}");
        }

        try
        {
            var constructors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance);

            if (constructors.Length == 0)
            {
                _logger?.Error($"No public constructor found for {type.Name}");
                throw new InvalidOperationException($"No public constructor found for {type.Name}");
            }

            // Find constructor with most parameters that can be satisfied
            var constructor = constructors
                .OrderByDescending(c => c.GetParameters().Length)
                .FirstOrDefault(c => c.GetParameters().All(p => IsRegistered(p.ParameterType) || p.HasDefaultValue));

            if (constructor is null)
            {
                // Try parameterless
                constructor = constructors.FirstOrDefault(c => c.GetParameters().Length == 0);
            }

            if (constructor is null)
            {
                _logger?.Error($"No suitable constructor found for {type.Name}");
                throw new InvalidOperationException($"No suitable constructor found for {type.Name}");
            }

            var parameters = constructor.GetParameters();
            var args = new object?[parameters.Length];

            for (int i = 0; i < parameters.Length; i++)
            {
                var param = parameters[i];
                var service = resolver.GetService(param.ParameterType);

                if (service is null)
                {
                    if (param.HasDefaultValue)
                    {
                        args[i] = param.DefaultValue;
                    }
                    else
                    {
                        _logger?.Error(
                            $"Cannot resolve parameter '{param.Name}' of type {param.ParameterType.Name} for {type.Name}"
                        );
                        throw new InvalidOperationException(
                            $"Cannot resolve parameter '{param.Name}' of type {param.ParameterType.Name} for {type.Name}"
                        );
                    }
                }
                else
                {
                    args[i] = service;
                }
            }

            return constructor.Invoke(args);
        }
        finally
        {
            stack.Remove(type);
        }
    }

    private void TrackDisposable(object instance)
    {
        lock (_lock)
        {
            if (instance is IAsyncDisposable asyncDisposable)
            {
                _asyncDisposables.Add(asyncDisposable);
            }
            else if (instance is IDisposable disposable)
            {
                _disposables.Add(disposable);
            }
        }
    }

    private static void DisposeSafe(object instance)
    {
        try
        {
            if (instance is IDisposable d)
                d.Dispose();
            else if (instance is IAsyncDisposable ad)
                ad.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch
        { /* best-effort disposal on overwrite */
        }
    }

    /// <summary>
    /// Disposes the container and all singleton services synchronously.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _logger?.Debug("Disposing service container");

        lock (_lock)
        {
            foreach (var asyncDisposable in _asyncDisposables)
            {
                try
                {
                    if (asyncDisposable is IDisposable syncDisposable)
                        syncDisposable.Dispose();
                    else
                        asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    _logger?.Warning($"Error async-disposing service: {ex.Message}");
                }
            }
            _asyncDisposables.Clear();

            foreach (var disposable in _disposables)
            {
                try
                {
                    disposable.Dispose();
                }
                catch (Exception ex)
                {
                    _logger?.Warning($"Error disposing service: {ex.Message}");
                }
            }
            _disposables.Clear();
        }

        _singletons.Clear();
        _descriptors.Clear();
    }

    /// <summary>
    /// Asynchronously disposes the container and all singleton services.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _logger?.Debug("Async disposing service container");

        List<IAsyncDisposable> asyncDisposables;
        List<IDisposable> disposables;

        lock (_lock)
        {
            asyncDisposables = [.. _asyncDisposables];
            _asyncDisposables.Clear();
            disposables = [.. _disposables];
            _disposables.Clear();
        }

        foreach (var asyncDisposable in asyncDisposables)
        {
            try
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.Warning($"Error async-disposing service: {ex.Message}");
            }
        }

        foreach (var disposable in disposables)
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception ex)
            {
                _logger?.Warning($"Error disposing service: {ex.Message}");
            }
        }

        _singletons.Clear();
        _descriptors.Clear();
    }

    internal ServiceRegistration? GetDescriptor(Type serviceType)
    {
        return GetDescriptor(new ServiceKey(serviceType, null));
    }

    internal ServiceRegistration? GetDescriptor(ServiceKey key)
    {
        _descriptors.TryGetValue(key, out var descriptor);
        return descriptor;
    }
}

/// <summary>
/// Represents a service scope.
/// </summary>
internal sealed class ServiceScope : IServiceScope, IServiceResolver, IAsyncDisposable
{
    private readonly ServiceContainer _container;
    private readonly ISimpleLogger? _logger;
    private readonly ConcurrentDictionary<ServiceKey, object> _scopedInstances = new();
    private readonly List<IDisposable> _disposables = [];
    private readonly List<IAsyncDisposable> _asyncDisposables = [];
    private readonly object _lock = new();
    private int _disposed;

    public ServiceScope(ServiceContainer container, ISimpleLogger? logger = null)
    {
        _container = container;
        _logger = logger;
    }

    public IServiceResolver Resolver => this;

    public object? GetService(Type serviceType)
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(ServiceScope));

        // Return scope-aware instances for DI infrastructure types
        if (serviceType == typeof(IServiceResolver))
            return this;
        if (serviceType == typeof(IServiceScopeFactory))
            return _container;

        var descriptor = _container.GetDescriptor(serviceType);
        if (descriptor is null)
            return null;

        return _container.ResolveDescriptor(descriptor, this);
    }

    public object GetRequiredService(Type serviceType)
    {
        var service = GetService(serviceType);
        if (service is null)
        {
            throw new InvalidOperationException($"Service of type {serviceType.Name} is not registered");
        }
        return service;
    }

    public object? GetKeyedService(string key, Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(ServiceScope));

        var descriptor = _container.GetDescriptor(new ServiceKey(serviceType, key));
        if (descriptor is null)
            return null;

        return _container.ResolveDescriptor(descriptor, this);
    }

    public object GetRequiredKeyedService(string key, Type serviceType)
    {
        var service = GetKeyedService(key, serviceType);
        if (service is null)
        {
            throw new InvalidOperationException($"Service of type {serviceType.Name} with key '{key}' is not registered");
        }
        return service;
    }

    internal object GetOrCreate(ServiceRegistration descriptor, Func<object> factory)
    {
        var svcKey = descriptor.ServiceKey;

        if (_scopedInstances.TryGetValue(svcKey, out var cached))
        {
            return cached;
        }

        lock (_lock)
        {
            if (_scopedInstances.TryGetValue(svcKey, out cached))
            {
                return cached;
            }

            _logger?.Trace($"Creating scoped {svcKey}");
            var instance = factory();
            _scopedInstances[svcKey] = instance;
            TrackDisposable(instance);
            return instance;
        }
    }

    internal void TrackDisposable(object instance)
    {
        lock (_lock)
        {
            if (instance is IAsyncDisposable asyncDisposable)
            {
                _asyncDisposables.Add(asyncDisposable);
            }
            else if (instance is IDisposable disposable)
            {
                _disposables.Add(disposable);
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _logger?.Trace("Disposing service scope");

        lock (_lock)
        {
            foreach (var asyncDisposable in _asyncDisposables)
            {
                try
                {
                    if (asyncDisposable is IDisposable syncDisposable)
                        syncDisposable.Dispose();
                    else
                        asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    _logger?.Warning($"Error async-disposing scoped service: {ex.Message}");
                }
            }
            _asyncDisposables.Clear();

            foreach (var disposable in _disposables)
            {
                try
                {
                    disposable.Dispose();
                }
                catch (Exception ex)
                {
                    _logger?.Warning($"Error disposing scoped service: {ex.Message}");
                }
            }
            _disposables.Clear();
        }

        _scopedInstances.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _logger?.Trace("Async disposing service scope");

        List<IAsyncDisposable> asyncDisposables;
        List<IDisposable> disposables;

        lock (_lock)
        {
            asyncDisposables = [.. _asyncDisposables];
            _asyncDisposables.Clear();
            disposables = [.. _disposables];
            _disposables.Clear();
        }

        foreach (var asyncDisposable in asyncDisposables)
        {
            try
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.Warning($"Error async-disposing scoped service: {ex.Message}");
            }
        }

        foreach (var disposable in disposables)
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception ex)
            {
                _logger?.Warning($"Error disposing scoped service: {ex.Message}");
            }
        }

        _scopedInstances.Clear();
    }
}
