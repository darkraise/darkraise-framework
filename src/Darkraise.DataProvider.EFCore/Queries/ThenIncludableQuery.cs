using System.Linq.Expressions;
using Darkraise.DataProvider.Repository;
using Microsoft.EntityFrameworkCore;
using EFQuery = Microsoft.EntityFrameworkCore.Query;

namespace Darkraise.DataProvider.EFCore.Queries;

/// <summary>
/// Implementation of IThenIncludableQuery supporting ThenInclude operations.
/// </summary>
internal class ThenIncludableQuery<TEntity, TProperty> : IncludableQuery<TEntity>, IThenIncludableQuery<TEntity, TProperty>
    where TEntity : class
{
    private readonly EFQuery.IIncludableQueryable<TEntity, TProperty>? _query1;
    private readonly EFQuery.IIncludableQueryable<TEntity, List<TProperty>>? _query2;

    public ThenIncludableQuery(EFQuery.IIncludableQueryable<TEntity, TProperty> query)
        : base(query)
    {
        _query1 = query;
    }

    public ThenIncludableQuery(EFQuery.IIncludableQueryable<TEntity, List<TProperty>> query)
        : base(query)
    {
        _query2 = query;
    }

    public IThenIncludableQuery<TEntity, TNextProperty> ThenInclude<TNextProperty>(
        Expression<Func<TProperty, TNextProperty>> navigationPropertyPath
    )
    {
        var query = _query1 != null ? _query1.ThenInclude(navigationPropertyPath) : _query2!.ThenInclude(navigationPropertyPath);

        return new ThenIncludableQuery<TEntity, TNextProperty>(query);
    }

    public IThenIncludableQuery<TEntity, TNextProperty> ThenInclude<TNextProperty>(
        Expression<Func<TProperty, List<TNextProperty>>> navigationPropertyPath
    )
    {
        var query = _query1 != null ? _query1.ThenInclude(navigationPropertyPath) : _query2!.ThenInclude(navigationPropertyPath);

        return new ThenIncludableQuery<TEntity, TNextProperty>(query);
    }
}
