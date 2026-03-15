namespace Darkraise.Business.Cqrs;

/// <summary>
/// Marker interface for commands that do not return a result.
/// Commands are operations that modify state.
/// </summary>
public interface ICommand;

/// <summary>
/// Marker interface for commands that return a result.
/// Commands are operations that modify state.
/// </summary>
/// <typeparam name="TResult">The type of result returned by the command.</typeparam>
public interface ICommand<TResult>;
