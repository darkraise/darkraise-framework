namespace Darkraise.Business.Cqrs;

/// <summary>
/// Marker interface for queries that return a result.
/// Queries are read-only operations that do not modify state.
/// </summary>
/// <typeparam name="TResult">The type of result returned by the query.</typeparam>
public interface IQuery<TResult>;
