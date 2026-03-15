using Darkraise.DataProvider.Interceptor;
using Darkraise.DataProvider.Interceptor.Arguments;
using Darkraise.DataProvider.Repository;

namespace Darkraise.DataProvider.EFCore.Interceptor;

/// <summary>
/// Implementation of IDataEvent for entity and property change tracking.
/// </summary>
public partial class DataEvent : IDataEvent
{
    public static readonly string TRACK_ALL_PROPERTIES = "_TRACK_ALL_PROPERTIES_";
    protected List<PropertyChangedHandler>? PropertyChangeHandlers;

    protected List<Action<IRepositoryContext>>? StartHandlers;

    protected List<EntityChangeHandler>? BeforeAddingHandlers;
    protected List<EntityChangeHandler>? AfterAddingHandlers;

    protected List<EntityChangeHandler>? BeforeUpdatingHandlers;
    protected List<EntityChangeHandler>? AfterUpdatingHandlers;

    protected List<EntityChangeHandler>? BeforeDeletingHandlers;
    protected List<EntityChangeHandler>? AfterDeletingHandlers;

    protected List<Action<TransactionChangeArgs>>? CompletedHandlers;

    public void OnStart(Action<IRepositoryContext> handler)
    {
        (StartHandlers ??= []).Add(handler);
    }

    public void OnBeforeAdding<TEntity>(Action<EntityChangeArgs<TEntity>> handler)
    {
        AddHandler(ref BeforeAddingHandlers, typeof(TEntity), handler);
    }

    public void OnAfterAdding<TEntity>(Action<EntityChangeArgs<TEntity>> handler)
    {
        AddHandler(ref AfterAddingHandlers, typeof(TEntity), handler);
    }

    public void OnBeforeDeleting<TEntity>(Action<EntityChangeArgs<TEntity>> handler)
    {
        AddHandler(ref BeforeDeletingHandlers, typeof(TEntity), handler);
    }

    public void OnAfterDeleting<TEntity>(Action<EntityChangeArgs<TEntity>> handler)
    {
        AddHandler(ref AfterDeletingHandlers, typeof(TEntity), handler);
    }

    public void OnBeforeUpdating<TEntity>(Action<EntityChangeArgs<TEntity>> handler)
    {
        AddHandler(ref BeforeUpdatingHandlers, typeof(TEntity), handler);
    }

    public void OnAfterUpdating<TEntity>(Action<EntityChangeArgs<TEntity>> handler)
    {
        AddHandler(ref AfterUpdatingHandlers, typeof(TEntity), handler);
    }

    public void OnCompleted(Action<TransactionChangeArgs> handler)
    {
        (CompletedHandlers ??= []).Add(handler);
    }

    private void AddHandler(ref List<EntityChangeHandler>? eventHandlers, Type type, Delegate handler)
    {
        eventHandlers ??= [];

        var typeHandler = eventHandlers.FirstOrDefault(e => e.EntityType == type);
        if (typeHandler == default)
        {
            eventHandlers.Add(typeHandler = new EntityChangeHandler(type));
        }

        typeHandler.Handlers.Add(handler);
    }

    public IPropertyEvent<TEntity> Track<TEntity>()
    {
        var type = typeof(TEntity);

        PropertyChangeHandlers ??= [];

        var typeHandler = PropertyChangeHandlers.FirstOrDefault(e => e.EntityType == type);

        if (typeHandler == default)
        {
            typeHandler = new PropertyChangedHandler(type);
            PropertyChangeHandlers.Insert(0, typeHandler);
        }
        else if (PropertyChangeHandlers[0] != typeHandler)
        {
            PropertyChangeHandlers.Remove(typeHandler);
            PropertyChangeHandlers.Insert(0, typeHandler);
        }

        return new PropertyEvent<TEntity>(typeHandler.Handlers);
    }

    public IPropertyEvent<TEntity> Track<TEntity>(Action<PropertyChangeArgs<TEntity, object>> handler)
    {
        var propertyEvent = (PropertyEvent<TEntity>)Track<TEntity>();
        return propertyEvent.Property(TRACK_ALL_PROPERTIES, handler);
    }
}
