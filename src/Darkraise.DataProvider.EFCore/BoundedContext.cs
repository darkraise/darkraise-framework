using System.Diagnostics;
using Darkraise.DataProvider.EFCore.Interceptor;
using Darkraise.DataProvider.EFCore.Repository;
using Darkraise.DataProvider.Interceptor;
using Darkraise.DataProvider.Repository;
using Darkraise.Logging;
using Microsoft.EntityFrameworkCore;

namespace Darkraise.DataProvider.EFCore;

/// <summary>
/// Implementation of IBoundedContext using Entity Framework Core.
/// </summary>
public class BoundedContext : IBoundedContext
{
    private bool _disposed;
    private readonly ISimpleLogger? _logger;

    internal readonly DataContext DbContext;

    public IDataEvent Events { get; }
    public IRepositoryContext RepoContext { get; }

    /// <summary>
    /// Creates a new BoundedContext with the specified DbContext options.
    /// </summary>
    /// <param name="options">The DbContext options.</param>
    /// <param name="modelConfiguration">Optional model configuration action.</param>
    /// <param name="interceptors">Interceptors to register.</param>
    public BoundedContext(
        DbContextOptions options,
        Action<ModelBuilder>? modelConfiguration = null,
        params IInterceptor[] interceptors
    )
        : this(options, modelConfiguration, null, interceptors) { }

    /// <summary>
    /// Creates a new BoundedContext with the specified DbContext options and logger.
    /// </summary>
    /// <param name="options">The DbContext options.</param>
    /// <param name="modelConfiguration">Optional model configuration action.</param>
    /// <param name="logger">Optional logger for diagnostics.</param>
    /// <param name="interceptors">Interceptors to register.</param>
    public BoundedContext(
        DbContextOptions options,
        Action<ModelBuilder>? modelConfiguration,
        ISimpleLogger? logger,
        params IInterceptor[] interceptors
    )
    {
        _logger = logger;
        _logger?.Debug($"Initializing BoundedContext {GetType().Name}");

        DbContext = new DataContext(GetType(), new DbContextOptionsBuilder(options), modelConfiguration ?? OnModelCreating);
        RepoContext = new RepositoryContext(DbContext);
        Events = DbContext.Events;

        OnInterceptorRegister(DbContext.Events, interceptors);
        _logger?.Debug($"BoundedContext {GetType().Name} initialized with {interceptors?.Length ?? 0} interceptors");
    }

    public int SaveChanges()
    {
        _logger?.Trace("SaveChanges called");
        var sw = Stopwatch.StartNew();

        try
        {
            var result = DbContext.SaveChanges();
            sw.Stop();
            _logger?.Debug($"SaveChanges completed: {result} changes saved in {sw.ElapsedMilliseconds}ms");
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger?.Error($"SaveChanges failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
        }
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return SaveChangesAsync(true, cancellationToken);
    }

    public async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        _logger?.Trace("SaveChangesAsync called");
        var sw = Stopwatch.StartNew();

        try
        {
            var result = await DbContext.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            sw.Stop();
            _logger?.Debug($"SaveChangesAsync completed: {result} changes saved in {sw.ElapsedMilliseconds}ms");
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger?.Error($"SaveChangesAsync failed after {sw.ElapsedMilliseconds}ms: {ex.Message}", ex);
            throw;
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

            if (disposing)
            {
                _logger?.Debug($"Disposing BoundedContext {GetType().Name}");
                DbContext.Dispose();
            }
        }
    }

    protected virtual void OnModelCreating(ModelBuilder modelBuilder) { }

    protected virtual void OnInterceptorRegister(IDataEvent events, IInterceptor[] interceptors)
    {
        if (interceptors is not null)
        {
            foreach (var interceptor in interceptors)
            {
                if (interceptor is not null)
                {
                    _logger?.Trace($"Registering interceptor {interceptor.GetType().Name}");
                    interceptor.Register(events);
                }
            }
        }
    }
}
