using Darkraise.DataProvider;
using Darkraise.DataProvider.Interceptor;
using Darkraise.DataProvider.Repository;

namespace Darkraise.Business.Cqrs;

/// <summary>
/// Base class for query handlers with bounded context support.
/// </summary>
/// <typeparam name="TContext">The bounded context type.</typeparam>
/// <typeparam name="TQuery">The query type.</typeparam>
/// <typeparam name="TResult">The result type.</typeparam>
public abstract class QueryHandler<TContext, TQuery, TResult> : IQueryHandler<TQuery, TResult>, IDisposable
    where TContext : IBoundedContext
    where TQuery : IQuery<TResult>
{
    private readonly IInterceptor[] _interceptors;
    private int _interceptorsRegistered;
    private bool _disposed;

    /// <summary>
    /// Gets the bounded context.
    /// </summary>
    protected TContext Context { get; }

    /// <summary>
    /// Gets the repository context for data access.
    /// </summary>
    protected IRepositoryContext RepoContext => Context.RepoContext;

    /// <summary>
    /// Initializes the handler with its bounded context and the interceptors <see cref="EnsureInterceptorsRegistered"/> registers.
    /// </summary>
    /// <param name="context">The bounded context.</param>
    /// <param name="interceptors">The interceptors to register against the context's data events.</param>
    protected QueryHandler(TContext context, params IInterceptor[] interceptors)
    {
        Context = context ?? throw new ArgumentNullException(nameof(context));
        _interceptors = interceptors;
    }

    /// <inheritdoc />
    public abstract Task<TResult> Handle(TQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ensures all provided interceptors are registered against the context's data events.
    /// Call this at the start of <see cref="Handle"/> if the query needs to observe change events.
    /// </summary>
    protected void EnsureInterceptorsRegistered()
    {
        if (_interceptors.Length == 0 || Interlocked.CompareExchange(ref _interceptorsRegistered, 1, 0) != 0)
            return;

        foreach (var interceptor in _interceptors)
        {
            if (interceptor is not null)
                interceptor.Register(Context.Events);
        }
    }

    /// <summary>
    /// Disposes the handler and its resources.
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Releases the handler's resources; the context is left to the container.
    /// </summary>
    /// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        // Note: Context is not disposed here -- it is managed by the DI container.
        _disposed = true;
    }
}
