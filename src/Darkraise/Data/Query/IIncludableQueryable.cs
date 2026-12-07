using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Darkraise.Data.Query;

/// <summary>
/// A query whose last operator is an <c>Include</c> or a <c>ThenInclude</c>, so that a <c>ThenInclude</c> may follow it;
/// EF Core's <c>IIncludableQueryable</c>.
/// </summary>
/// <typeparam name="TEntity">The query's element type.</typeparam>
/// <typeparam name="TProperty">The type of the navigation the last <c>Include</c> or <c>ThenInclude</c> named.</typeparam>
[Experimental("DRDATA001")]
public interface IIncludableQueryable<out TEntity, out TProperty> : IQueryable<TEntity>;

/// <summary>An includable query over a query of the provider that built it.</summary>
[Experimental("DRDATA001")]
internal sealed class IncludableQueryable<TEntity, TProperty>(IQueryable<TEntity> query)
    : IIncludableQueryable<TEntity, TProperty>
{
    /// <inheritdoc/>
    public Type ElementType => query.ElementType;

    /// <inheritdoc/>
    public Expression Expression => query.Expression;

    /// <inheritdoc/>
    public IQueryProvider Provider => query.Provider;

    /// <inheritdoc/>
    public IEnumerator<TEntity> GetEnumerator() => query.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
