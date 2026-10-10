using System.Diagnostics;
using Darkraise.DataProvider;
using Darkraise.DataProvider.Interceptor;
using Darkraise.DataProvider.Repository;
using Darkraise.Logging;

namespace Darkraise.Business.Actions;

/// <summary>
/// Base class for business services that work with a bounded context.
/// Uses constructor injection for simplicity.
/// </summary>
/// <typeparam name="TContext">The bounded context type.</typeparam>
public abstract partial class Business<TContext> : IDisposable
    where TContext : IBoundedContext
{
    private bool _disposed;
    private readonly IInterceptor[] _interceptors;
    private int _interceptorsRegistered;

    /// <summary>
    /// Gets the bounded context.
    /// </summary>
    protected TContext Context { get; }

    /// <summary>
    /// Gets the optional logger for this business service.
    /// </summary>
    protected ISimpleLogger? Logger { get; }

    /// <summary>
    /// Gets the repository context for data access.
    /// </summary>
    protected IRepositoryContext RepoContext => Context.RepoContext;

    /// <summary>
    /// Gets the data events for interceptor registration.
    /// </summary>
    public IDataEvent Events => Context.Events;

    /// <summary>
    /// Creates a new business service with the specified bounded context.
    /// </summary>
    /// <param name="context">The bounded context.</param>
    /// <param name="interceptors">Optional interceptors to register on first save.</param>
    protected Business(TContext context, params IInterceptor[] interceptors)
        : this(context, null, interceptors) { }

    /// <summary>
    /// Creates a new business service with the specified bounded context and logger.
    /// </summary>
    /// <param name="context">The bounded context.</param>
    /// <param name="logger">Optional logger for diagnostics.</param>
    /// <param name="interceptors">Optional interceptors to register on first save.</param>
    protected Business(TContext context, ISimpleLogger? logger, params IInterceptor[] interceptors)
    {
        Context = context ?? throw new ArgumentNullException(nameof(context));
        Logger = logger;
        _interceptors = interceptors;

        Logger?.Debug($"Business service {GetType().Name} created");
    }

    /// <summary>
    /// Gets a repository for the specified entity type.
    /// </summary>
    protected IRepository<TEntity> Repository<TEntity>(bool includeArchive = false)
        where TEntity : class
    {
        Logger?.Trace($"Getting repository for {typeof(TEntity).Name}");
        return RepoContext.Get<TEntity>(includeArchive);
    }

    /// <summary>
    /// Gets a read-only repository for the specified entity type.
    /// </summary>
    protected IRepository<TEntity> ReadOnlyRepository<TEntity>(bool includeArchive = false)
        where TEntity : class
    {
        Logger?.Trace($"Getting read-only repository for {typeof(TEntity).Name}");
        return RepoContext.GetReadOnly<TEntity>(includeArchive);
    }

    /// <summary>
    /// Saves all changes made in this context.
    /// </summary>
    protected int SaveChanges()
    {
        EnsureInterceptorsRegistered();

        Logger?.Trace("SaveChanges called");
        var sw = Stopwatch.StartNew();

        try
        {
            var result = Context.SaveChanges();
            sw.Stop();
            Logger?.Debug($"SaveChanges completed: {result} changes in {sw.ElapsedMilliseconds}ms");
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            Logger?.Error($"SaveChanges failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
        }
    }

    /// <summary>
    /// Saves all changes made in this context asynchronously.
    /// </summary>
    protected async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnsureInterceptorsRegistered();

        Logger?.Trace("SaveChangesAsync called");
        var sw = Stopwatch.StartNew();

        try
        {
            var result = await Context.SaveChangesAsync(cancellationToken);
            sw.Stop();
            Logger?.Debug($"SaveChangesAsync completed: {result} changes in {sw.ElapsedMilliseconds}ms");
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            Logger?.Error($"SaveChangesAsync failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
        }
    }

    /// <summary>
    /// Creates an exception for a not found entity.
    /// </summary>
    protected Exception NotFound<TEntity>(object id)
    {
        Logger?.Warning($"{typeof(TEntity).Name} with id = {id} not found");
        return new InvalidOperationException($"{typeof(TEntity).Name} with id = {id} not found");
    }

    /// <summary>
    /// Creates an exception for missing arguments.
    /// </summary>
    protected Exception MissingArgument<TArg>(string? argName = null)
    {
        var message = $"Missing argument{(argName is null ? "" : " " + argName)} of type {typeof(TArg).Name}";
        Logger?.Warning(message);
        return new ArgumentException(message);
    }

    private void EnsureInterceptorsRegistered()
    {
        if (_interceptors.Length == 0 || Interlocked.CompareExchange(ref _interceptorsRegistered, 1, 0) != 0)
            return;

        foreach (var interceptor in _interceptors)
        {
            if (interceptor is not null)
            {
                Logger?.Trace($"Registering interceptor {interceptor.GetType().Name}");
                interceptor.Register(Events);
            }
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            Logger?.Debug($"Business service {GetType().Name} disposed");
            // Note: Don't dispose the context here - it's managed by DI
        }
    }
}
