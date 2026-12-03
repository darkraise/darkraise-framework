using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Darkraise.Data;

/// <summary>The query operators of a Darkraise.Data context, named as EF Core's <c>EntityFrameworkQueryableExtensions</c>.</summary>
[Experimental("DRDATA001")]
public static class DataQueryableExtensions
{
    /// <summary>The query, its entities returned untracked; it applies to the whole query, wherever it appears.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <returns>The untracked query.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static IQueryable<TEntity> AsNoTracking<TEntity>(this IQueryable<TEntity> source)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ContextQueryProvider provider = ProviderOf(source, nameof(AsNoTracking));
        // The closed method is taken from a delegate, so no generic method is constructed at run time.
        Func<IQueryable<TEntity>, IQueryable<TEntity>> self = AsNoTracking;
        return provider.CreateQuery<TEntity>(Expression.Call(null, self.Method, source.Expression));
    }

    private static ContextQueryProvider ProviderOf(IQueryable source, string method) =>
        source.Provider as ContextQueryProvider
        ?? throw new InvalidOperationException(
            $"The source is not a query of a Darkraise.Data context: {method} applies only to a DbSet<T> or a query composed from one."
        );
}
