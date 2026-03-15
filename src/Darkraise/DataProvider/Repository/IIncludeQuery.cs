using System.Linq.Expressions;

namespace Darkraise.DataProvider.Repository;

/// <summary>
/// Provides Include capabilities for eager loading navigation properties.
/// </summary>
public interface IIncludableQuery<TEntity> : IQueryable<TEntity>
    where TEntity : class
{
    IThenIncludableQuery<TEntity, TProperty> Include<TProperty>(
        Expression<Func<TEntity, TProperty>> navigationPropertyPath
    );

    IThenIncludableQuery<TEntity, TProperty> Include<TProperty>(
        Expression<Func<TEntity, List<TProperty>>> navigationPropertyPath
    );
}

/// <summary>
/// Provides ThenInclude capabilities for chained eager loading.
/// </summary>
public interface IThenIncludableQuery<TEntity, TProperty> : IIncludableQuery<TEntity>
    where TEntity : class
{
    IThenIncludableQuery<TEntity, TNextProperty> ThenInclude<TNextProperty>(
        Expression<Func<TProperty, TNextProperty>> navigationPropertyPath
    );

    IThenIncludableQuery<TEntity, TNextProperty> ThenInclude<TNextProperty>(
        Expression<Func<TProperty, List<TNextProperty>>> navigationPropertyPath
    );
}
