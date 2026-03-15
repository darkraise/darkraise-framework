using System.Linq.Expressions;
using Darkraise.DataProvider.EFCore.Queries;
using Darkraise.DataProvider.Repository;
using Microsoft.EntityFrameworkCore;

namespace Darkraise.DataProvider.EFCore.Repository;

/// <summary>
/// Implementation of IRepository using Entity Framework Core.
/// </summary>
public class Repository<TEntity>(RepositoryContext repositoryContext, IQueryable<TEntity> query, bool isReadonlyRepo = false)
    : IncludableQuery<TEntity>(isReadonlyRepo ? query.AsNoTracking() : query),
        IRepository<TEntity>
    where TEntity : class
{
    private readonly RepositoryContext _repositoryContext = repositoryContext;

    public IRepositoryContext RepositoryContext => _repositoryContext;

    public TEntity? Find(params object[] keyValues)
    {
        return _repositoryContext.DbContext.Find<TEntity>(keyValues);
    }

    public Task<TEntity?> FindAsync(object[] keyValues, CancellationToken cancellationToken)
    {
        return _repositoryContext.DbContext.FindAsync<TEntity>(keyValues, cancellationToken).AsTask();
    }

    public Task<TEntity?> FindAsync(params object[] keyValues)
    {
        return _repositoryContext.DbContext.FindAsync<TEntity>(keyValues).AsTask();
    }

    public IThenIncludableQuery<TEntity, TProperty> Include<TProperty>(
        Expression<Func<TEntity, TProperty>> navigationPropertyPath
    )
    {
        var query = Query.Include(navigationPropertyPath);
        return new ThenIncludableQuery<TEntity, TProperty>(query);
    }

    public IThenIncludableQuery<TEntity, TProperty> Include<TProperty>(
        Expression<Func<TEntity, List<TProperty>>> navigationPropertyPath
    )
    {
        var query = Query.Include(navigationPropertyPath);
        return new ThenIncludableQuery<TEntity, TProperty>(query);
    }

    public void Add(TEntity entity)
    {
        _repositoryContext.DbContext.Add(entity);
    }

    public void AddRange(IEnumerable<TEntity> entities)
    {
        _repositoryContext.DbContext.AddRange(entities);
    }

    public void AddRange(params TEntity[] entities)
    {
        _repositoryContext.DbContext.AddRange(entities);
    }

    public void Attach(TEntity entity)
    {
        _repositoryContext.DbContext.Attach(entity);
    }

    public void AttachRange(IEnumerable<TEntity> entities)
    {
        _repositoryContext.DbContext.AttachRange(entities);
    }

    public void AttachRange(params TEntity[] entities)
    {
        _repositoryContext.DbContext.AttachRange(entities);
    }

    public void Remove(TEntity entity)
    {
        _repositoryContext.DbContext.Remove(entity);
    }

    public void RemoveRange(IEnumerable<TEntity> entities)
    {
        _repositoryContext.DbContext.RemoveRange(entities);
    }

    public void RemoveRange(params TEntity[] entities)
    {
        _repositoryContext.DbContext.RemoveRange(entities);
    }

    public void Update(TEntity entity)
    {
        _repositoryContext.DbContext.Update(entity);
    }

    public void UpdateRange(IEnumerable<TEntity> entities)
    {
        _repositoryContext.DbContext.UpdateRange(entities);
    }

    public virtual void UpdateProperty<P>(TEntity entity, Expression<Func<TEntity, P>> property, P value)
    {
        _repositoryContext.DbContext.Attach(entity);

        var prop = _repositoryContext.DbContext.Entry(entity).Property(property);
        prop.CurrentValue = value;
        prop.IsModified = true;
    }
}
