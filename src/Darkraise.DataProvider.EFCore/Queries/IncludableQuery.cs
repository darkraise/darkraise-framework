using System.Collections;
using System.Linq.Expressions;
using Darkraise.DataProvider.Repository;
using Microsoft.EntityFrameworkCore;

namespace Darkraise.DataProvider.EFCore.Queries;

/// <summary>
/// Implementation of IIncludableQuery supporting Include operations.
/// </summary>
public class IncludableQuery<TEntity>(IQueryable<TEntity> query) : IIncludableQuery<TEntity>, IAsyncEnumerable<TEntity>
    where TEntity : class
{
    protected readonly IQueryable<TEntity> Query = query;

    Type IQueryable.ElementType => Query.ElementType;

    Expression IQueryable.Expression => Query.Expression;

    IQueryProvider IQueryable.Provider => Query.Provider;

    public IAsyncEnumerator<TEntity> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        return ((IAsyncEnumerable<TEntity>)Query).GetAsyncEnumerator(cancellationToken);
    }

    IEnumerator<TEntity> IEnumerable<TEntity>.GetEnumerator()
    {
        return Query.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return Query.GetEnumerator();
    }

    IThenIncludableQuery<TEntity, TProperty> IIncludableQuery<TEntity>.Include<TProperty>(
        Expression<Func<TEntity, TProperty>> navigationPropertyPath
    )
    {
        var query = Query.Include(navigationPropertyPath);
        return new ThenIncludableQuery<TEntity, TProperty>(query);
    }

    IThenIncludableQuery<TEntity, TProperty> IIncludableQuery<TEntity>.Include<TProperty>(
        Expression<Func<TEntity, List<TProperty>>> navigationPropertyPath
    )
    {
        var query = Query.Include(navigationPropertyPath);
        return new ThenIncludableQuery<TEntity, TProperty>(query);
    }
}
