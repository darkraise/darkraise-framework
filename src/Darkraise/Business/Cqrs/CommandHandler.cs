using Darkraise.DataProvider;
using Darkraise.DataProvider.Interceptor;
using Darkraise.DataProvider.Repository;

namespace Darkraise.Business.Cqrs;

/// <summary>
/// Base class for command handlers that do not return a result.
/// </summary>
/// <typeparam name="TContext">The bounded context type.</typeparam>
/// <typeparam name="TCommand">The command type.</typeparam>
public abstract class CommandHandler<TContext, TCommand> : ICommandHandler<TCommand>, IDisposable
    where TContext : IBoundedContext
    where TCommand : ICommand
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
    /// Initializes the handler with its bounded context and the interceptors registered on the first save.
    /// </summary>
    /// <param name="context">The bounded context.</param>
    /// <param name="interceptors">The interceptors to register against the context's data events.</param>
    protected CommandHandler(TContext context, params IInterceptor[] interceptors)
    {
        Context = context ?? throw new ArgumentNullException(nameof(context));
        _interceptors = interceptors;
    }

    /// <inheritdoc />
    public abstract Task Handle(TCommand command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves all changes made in this context to the database.
    /// Interceptors are registered lazily on the first call.
    /// </summary>
    protected Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnsureInterceptorsRegistered();
        return Context.SaveChangesAsync(cancellationToken);
    }

    private void EnsureInterceptorsRegistered()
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

/// <summary>
/// Base class for command handlers that return a result.
/// </summary>
/// <typeparam name="TContext">The bounded context type.</typeparam>
/// <typeparam name="TCommand">The command type.</typeparam>
/// <typeparam name="TResult">The result type.</typeparam>
public abstract class CommandHandler<TContext, TCommand, TResult> : ICommandHandler<TCommand, TResult>, IDisposable
    where TContext : IBoundedContext
    where TCommand : ICommand<TResult>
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
    /// Initializes the handler with its bounded context and the interceptors registered on the first save.
    /// </summary>
    /// <param name="context">The bounded context.</param>
    /// <param name="interceptors">The interceptors to register against the context's data events.</param>
    protected CommandHandler(TContext context, params IInterceptor[] interceptors)
    {
        Context = context ?? throw new ArgumentNullException(nameof(context));
        _interceptors = interceptors;
    }

    /// <inheritdoc />
    public abstract Task<TResult> Handle(TCommand command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves all changes made in this context to the database.
    /// Interceptors are registered lazily on the first call.
    /// </summary>
    protected Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnsureInterceptorsRegistered();
        return Context.SaveChangesAsync(cancellationToken);
    }

    private void EnsureInterceptorsRegistered()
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
