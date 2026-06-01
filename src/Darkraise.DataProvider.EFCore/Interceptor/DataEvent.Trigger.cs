using System.Reflection;
using Darkraise.DataProvider.Interceptor.Arguments;
using Darkraise.DataProvider.Repository;

namespace Darkraise.DataProvider.EFCore.Interceptor;

/// <summary>
/// Trigger methods for DataEvent notifications.
/// </summary>
public partial class DataEvent(IRepositoryContext repositoryContext)
{
    private static readonly MethodInfo _createEntityChangeArgsMeth = typeof(DataEvent).GetMethod(
        nameof(DataEvent.CreateEntityChangeArgs),
        BindingFlags.Static | BindingFlags.NonPublic
    )!;
    private static readonly MethodInfo _createPropertyChangeArgsMeth = typeof(DataEvent).GetMethod(
        nameof(DataEvent.CreatePropertyChangeArgs),
        BindingFlags.Static | BindingFlags.NonPublic
    )!;
    private readonly IRepositoryContext _repositoryContext = repositoryContext;

    public void NotifyStart()
    {
        StartHandlers?.ForEach(e => e(_repositoryContext));
    }

    public void NotifyCompleted(IRepositoryContext repoContxt, Lazy<ChangeSet> changeSet)
    {
        CompletedHandlers?.ForEach(e => e(new TransactionChangeArgs(repoContxt, changeSet.Value)));
    }

    public void NotifyBeforeSaving(ChangeSet changes)
    {
        NotifyEntityChanged(BeforeAddingHandlers, changes.AddingEntryGroups);
        NotifyEntityChanged(BeforeUpdatingHandlers, changes.UpdatingEntryGroups);
        NotifyEntityChanged(BeforeDeletingHandlers, changes.DeletingEntryGroups);
    }

    public void NotifyAfterSaving(ChangeSet? changes)
    {
        if (changes == null)
        {
            return;
        }

        NotifyEntityChanged(AfterAddingHandlers, changes.AddingEntryGroups);
        NotifyEntityChanged(AfterUpdatingHandlers, changes.UpdatingEntryGroups);

        NotifyPropertyChanged(changes.PropertyEntryGroups);

        NotifyEntityChanged(AfterDeletingHandlers, changes.DeletingEntryGroups);
    }

    private void NotifyEntityChanged(
        List<EntityChangeHandler>? eventHandlers,
        IReadOnlyCollection<EntityGroupEntry> entriesGroups
    )
    {
        if (eventHandlers == null || eventHandlers.Count == 0)
        {
            return;
        }

        foreach (var group in entriesGroups)
        {
            foreach (var e in eventHandlers)
            {
                if (e.EntityType.IsAssignableFrom(group.EntityType) && e.Handlers != null)
                {
                    var args = _createEntityChangeArgsMeth
                        .MakeGenericMethod(e.EntityType)
                        .Invoke(null, [_repositoryContext, group.Entities]);

                    foreach (var handler in e.Handlers)
                    {
                        handler.DynamicInvoke(args);
                    }
                }
            }
        }
    }

    private void NotifyPropertyChanged(IReadOnlyCollection<PropertyEntityGroupEntry> propertyEntriesGroups)
    {
        if (PropertyChangeHandlers == null || PropertyChangeHandlers.Count == 0)
        {
            return;
        }

        foreach (var entity in propertyEntriesGroups)
        {
            foreach (var prop in entity.Properties)
            {
                var handler = FindPropertyHandler(entity.EntityType, prop.Property.Name);

                if (handler != null)
                {
                    var argTypes = handler.Method.GetParameters()[0].ParameterType.GetGenericArguments();
                    var args = _createPropertyChangeArgsMeth
                        .MakeGenericMethod(argTypes[0], argTypes[1])
                        .Invoke(null, [_repositoryContext, prop]);

                    handler.DynamicInvoke(args);
                }
            }
        }
    }

    private Delegate? FindPropertyHandler(Type entityType, string propertyName)
    {
        if (PropertyChangeHandlers == null)
            return null;

        foreach (var handler in PropertyChangeHandlers)
        {
            if (!handler.EntityType.IsAssignableFrom(entityType))
            {
                continue;
            }

            if (handler.Handlers.TryGetValue(propertyName, out var propertyHandler))
            {
                return propertyHandler;
            }

            if (
                handler.Handlers.TryGetValue(TRACK_ALL_PROPERTIES, out propertyHandler)
                && (handler.EntityType == entityType || handler.EntityType.GetProperty(propertyName) != null)
            )
            {
                return propertyHandler;
            }
        }

        return null;
    }

    private static EntityChangeArgs<TEntity> CreateEntityChangeArgs<TEntity>(
        IRepositoryContext repoContext,
        IEnumerable<object> entities
    )
    {
        return new EntityChangeArgs<TEntity>(repoContext, entities.Select(e => (TEntity)e).ToList());
    }

    private static PropertyChangeArgs<TEntity, TProp> CreatePropertyChangeArgs<TEntity, TProp>(
        IRepositoryContext repoContext,
        PropertyGroupEntry propertyGroup
    )
    {
        return new PropertyChangeArgs<TEntity, TProp>(
            repoContext,
            propertyGroup.Property,
            propertyGroup
                .Entries.Select(e => new PropertyValueEntry<TEntity, TProp>(
                    (TEntity)e.Entity,
                    (TProp)e.OldValue,
                    (TProp)e.NewValue
                ))
                .ToList()
        );
    }
}
