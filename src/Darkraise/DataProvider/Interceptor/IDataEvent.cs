using Darkraise.DataProvider.Interceptor.Arguments;
using Darkraise.DataProvider.Repository;

namespace Darkraise.DataProvider.Interceptor;

/// <summary>
/// Provides event registration for entity and property change tracking.
/// </summary>
public interface IDataEvent
{
    void OnStart(Action<IRepositoryContext> handler);

    void OnBeforeAdding<TEntity>(Action<EntityChangeArgs<TEntity>> handler);
    void OnAfterAdding<TEntity>(Action<EntityChangeArgs<TEntity>> handler);

    void OnBeforeDeleting<TEntity>(Action<EntityChangeArgs<TEntity>> handler);
    void OnAfterDeleting<TEntity>(Action<EntityChangeArgs<TEntity>> handler);

    void OnBeforeUpdating<TEntity>(Action<EntityChangeArgs<TEntity>> handler);
    void OnAfterUpdating<TEntity>(Action<EntityChangeArgs<TEntity>> handler);

    IPropertyEvent<TEntity> Track<TEntity>();
    IPropertyEvent<TEntity> Track<TEntity>(Action<PropertyChangeArgs<TEntity, object>> handler);

    void OnCompleted(Action<TransactionChangeArgs> handler);
}
