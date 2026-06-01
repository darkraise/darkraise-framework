using Darkraise.DataProvider;
using Darkraise.DataProvider.Interceptor;

namespace Darkraise.Business.Actions;

/// <summary>
/// Nested action classes for Business.
/// </summary>
public abstract partial class Business<TContext>
    where TContext : IBoundedContext
{
    /// <summary>
    /// Base class for business actions that return a result with no arguments.
    /// </summary>
    public abstract class Action<TResult>(TContext context, params IInterceptor[] interceptors)
        : Business<TContext>(context, interceptors),
            IBusinessAction<TResult>
    {
        public abstract Task<TResult> Handle(CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Base class for business actions that take arguments and return a result.
    /// </summary>
    public abstract class Action<TArgs, TResult>(TContext context, params IInterceptor[] interceptors)
        : Business<TContext>(context, interceptors),
            IBusinessAction<TArgs, TResult>
    {
        public abstract Task<TResult> Handle(TArgs args, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Base class for business actions that return no result with no arguments.
    /// </summary>
    public abstract class ActionNoResult(TContext context, params IInterceptor[] interceptors)
        : Business<TContext>(context, interceptors),
            IBusinessActionNoResult
    {
        public abstract Task Handle(CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Base class for business actions that take arguments and return no result.
    /// </summary>
    public abstract class ActionNoResult<TArgs>(TContext context, params IInterceptor[] interceptors)
        : Business<TContext>(context, interceptors),
            IBusinessActionNoResult<TArgs>
    {
        public abstract Task Handle(TArgs args, CancellationToken cancellationToken = default);
    }
}
