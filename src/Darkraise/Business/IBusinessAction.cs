namespace Darkraise.Business;

/// <summary>
/// Marker interface for business actions.
/// </summary>
public interface IBusinessAction { }

/// <summary>
/// Business action that returns no result.
/// </summary>
public interface IBusinessActionNoResult : IBusinessAction
{
    Task Handle(CancellationToken cancellationToken = default);
}

/// <summary>
/// Business action with arguments that returns no result.
/// </summary>
public interface IBusinessActionNoResult<TArgs> : IBusinessAction
{
    Task Handle(TArgs args, CancellationToken cancellationToken = default);
}

/// <summary>
/// Business action that returns a result.
/// </summary>
public interface IBusinessAction<TResult> : IBusinessAction
{
    Task<TResult> Handle(CancellationToken cancellationToken = default);
}

/// <summary>
/// Business action with arguments that returns a result.
/// </summary>
public interface IBusinessAction<TArgs, TResult> : IBusinessAction
{
    Task<TResult> Handle(TArgs args, CancellationToken cancellationToken = default);
}
