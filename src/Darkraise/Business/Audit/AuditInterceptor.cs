using Darkraise.DataProvider.Interceptor;
using Darkraise.DataProvider.Interceptor.Arguments;
using Darkraise.DataProvider.Repository;
using Darkraise.Entities;

namespace Darkraise.Business.Audit;

/// <summary>
/// Abstract base class for audit interceptors that track entity changes.
/// </summary>
public abstract class AuditInterceptor<TAudit> : IInterceptor
    where TAudit : class
{
    public abstract void Register(IDataEvent events);

    public virtual void EntityTrack<TEntity>(EntityChangeArgs<TEntity> args, Func<TEntity, TAudit> createAudit)
        where TEntity : IEntity
    {
        var auditItems = args.Entities.Select(e => createAudit(e));

        args.RepositoryContext.Get<TAudit>().AddRange(auditItems);
    }

    public virtual void EntityTrack<TEntity, TLookup, TProp>(
        EntityChangeArgs<TEntity> args,
        Func<TEntity, TProp> lookupProperty,
        Func<TEntity, TLookup, TProp, TAudit> createAudit
    )
        where TEntity : IEntity
        where TLookup : class, IEntity
    {
        var lookupIds = args.Entities.Select(lookupProperty);

        var dic = args
            .RepositoryContext.Get<TLookup>(includeArchive: true)
            .Where(e => lookupIds.Contains((TProp)e.Id))
            .ToDictionary(e => e.Id);

        var auditItems = args
            .Entities.Select(e =>
            {
                var lookupValue = lookupProperty.Invoke(e);
                dic.TryGetValue(lookupValue!, out TLookup? relEntity);
                return relEntity is null ? null : createAudit(e, relEntity, lookupValue);
            })
            .Where(e => e is not null)
            .Select(e => e!);
        args.RepositoryContext.Get<TAudit>().AddRange(auditItems);
    }

    protected virtual void PropertyTrack<TEntity, TProp>(
        PropertyChangeArgs<TEntity, TProp> args,
        Func<PropertyValueEntry<TEntity, TProp>, TAudit> createAudit
    )
        where TEntity : IEntity
    {
        var items = args.ChangeSet.Select(e => createAudit(e));

        args.RepositoryContext.Get<TAudit>().AddRange(items);
    }

    protected virtual void LookupPropertyTrack<TEntity, TLookup, TProp>(
        IRepositoryContext repoContext,
        IReadOnlyCollection<PropertyValueEntry<TEntity, TProp>> changeSet,
        Func<PropertyValueEntry<TEntity, TProp>, TLookup?, TLookup?, TAudit> createAudit
    )
        where TEntity : IEntity
        where TLookup : class, IEntity
    {
        var lookupIds = changeSet
            .Select(e => e.OldValue)
            .Where(e => e is not null)
            .Union(changeSet.Select(e => e.NewValue).Where(e => e is not null))
            .Distinct();

        var query = repoContext.Get<TLookup>(includeArchive: true).Where(e => lookupIds.Contains((TProp)e.Id));

        var lookupEntities = query.ToDictionary(e => e.Id);

        var items = changeSet
            .Select(e =>
            {
                var oldLookupEntity =
                    e.OldValue is not null && lookupEntities.TryGetValue(e.OldValue, out TLookup? oldVal) ? oldVal : null;
                var newLookupEntity =
                    e.NewValue is not null && lookupEntities.TryGetValue(e.NewValue, out TLookup? newVal) ? newVal : null;
                return createAudit(e, oldLookupEntity, newLookupEntity);
            })
            .Where(e => e is not null);

        repoContext.Get<TAudit>().AddRange(items!);
    }
}
