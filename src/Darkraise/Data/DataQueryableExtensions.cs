using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.Query;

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

    /// <summary>
    /// The query, loading with each entity it returns the navigation <paramref name="navigationPropertyPath"/> names; EF
    /// Core's <c>Include</c>. The lambda is a navigation, or a chain of reference navigations ending at any navigation; a
    /// collection at its end may compose <c>Where</c>, <c>OrderBy</c>/<c>ThenBy</c>, <c>Skip</c> and <c>Take</c>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type the query returns.</typeparam>
    /// <typeparam name="TProperty">The navigation's type.</typeparam>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="navigationPropertyPath">The navigation to load.</param>
    /// <returns>The query, which a <c>ThenInclude</c> may continue.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static IIncludableQueryable<TEntity, TProperty> Include<TEntity, TProperty>(
        this IQueryable<TEntity> source,
        Expression<Func<TEntity, TProperty>> navigationPropertyPath
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);
        ContextQueryProvider provider = ProviderOf(source, nameof(Include));
        Func<IQueryable<TEntity>, Expression<Func<TEntity, TProperty>>, IIncludableQueryable<TEntity, TProperty>> self = Include;
        return Includable<TEntity, TProperty>(provider, self.Method, source, navigationPropertyPath);
    }

    /// <summary>
    /// The query, loading also the navigation <paramref name="navigationPropertyPath"/> names on each entity of the
    /// collection the previous <c>Include</c> or <c>ThenInclude</c> loaded; EF Core's <c>ThenInclude</c>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type the query returns.</typeparam>
    /// <typeparam name="TPreviousProperty">The element type of the collection included before.</typeparam>
    /// <typeparam name="TProperty">The navigation's type.</typeparam>
    /// <param name="source">A query whose last operator is <c>Include</c> or <c>ThenInclude</c>.</param>
    /// <param name="navigationPropertyPath">The navigation to load.</param>
    /// <returns>The query, which a <c>ThenInclude</c> may continue.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static IIncludableQueryable<TEntity, TProperty> ThenInclude<TEntity, TPreviousProperty, TProperty>(
        this IIncludableQueryable<TEntity, IEnumerable<TPreviousProperty>> source,
        Expression<Func<TPreviousProperty, TProperty>> navigationPropertyPath
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);
        ContextQueryProvider provider = ProviderOf(source, nameof(ThenInclude));
        Func<
            IIncludableQueryable<TEntity, IEnumerable<TPreviousProperty>>,
            Expression<Func<TPreviousProperty, TProperty>>,
            IIncludableQueryable<TEntity, TProperty>
        > self = ThenInclude;
        return Includable<TEntity, TProperty>(provider, self.Method, source, navigationPropertyPath);
    }

    /// <summary>
    /// The query, loading also the navigation <paramref name="navigationPropertyPath"/> names on the entity the previous
    /// <c>Include</c> or <c>ThenInclude</c> loaded; EF Core's <c>ThenInclude</c>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type the query returns.</typeparam>
    /// <typeparam name="TPreviousProperty">The type of the reference included before.</typeparam>
    /// <typeparam name="TProperty">The navigation's type.</typeparam>
    /// <param name="source">A query whose last operator is <c>Include</c> or <c>ThenInclude</c>.</param>
    /// <param name="navigationPropertyPath">The navigation to load.</param>
    /// <returns>The query, which a <c>ThenInclude</c> may continue.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static IIncludableQueryable<TEntity, TProperty> ThenInclude<TEntity, TPreviousProperty, TProperty>(
        this IIncludableQueryable<TEntity, TPreviousProperty> source,
        Expression<Func<TPreviousProperty, TProperty>> navigationPropertyPath
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);
        ContextQueryProvider provider = ProviderOf(source, nameof(ThenInclude));
        Func<
            IIncludableQueryable<TEntity, TPreviousProperty>,
            Expression<Func<TPreviousProperty, TProperty>>,
            IIncludableQueryable<TEntity, TProperty>
        > self = ThenInclude;
        return Includable<TEntity, TProperty>(provider, self.Method, source, navigationPropertyPath);
    }

    /// <summary>
    /// The query, its collection includes loaded by one statement each after the root's; it applies to the whole query,
    /// wherever it appears, and the last of <c>AsSplitQuery</c> and <c>AsSingleQuery</c> written wins.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <returns>The query.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static IQueryable<TEntity> AsSplitQuery<TEntity>(this IQueryable<TEntity> source)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ContextQueryProvider provider = ProviderOf(source, nameof(AsSplitQuery));
        Func<IQueryable<TEntity>, IQueryable<TEntity>> self = AsSplitQuery;
        return provider.CreateQuery<TEntity>(Expression.Call(null, self.Method, source.Expression));
    }

    /// <summary>
    /// The query, its includes loaded by one statement; it applies to the whole query, wherever it appears, and the last
    /// of <c>AsSplitQuery</c> and <c>AsSingleQuery</c> written wins.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <returns>The query.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static IQueryable<TEntity> AsSingleQuery<TEntity>(this IQueryable<TEntity> source)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ContextQueryProvider provider = ProviderOf(source, nameof(AsSingleQuery));
        Func<IQueryable<TEntity>, IQueryable<TEntity>> self = AsSingleQuery;
        return provider.CreateQuery<TEntity>(Expression.Call(null, self.Method, source.Expression));
    }

    /// <summary>
    /// A query over the rows of a SQL text instead of the set's table; operators composed on it wrap the text as a derived
    /// table. Each interpolated value is sent as a parameter, never written into the text; EF Core's <c>FromSql</c>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type; the text returns a column for each of its mapped properties.</typeparam>
    /// <param name="source">The set the rows belong to.</param>
    /// <param name="sql">The text; each <c>{value}</c> is a parameter.</param>
    /// <returns>The query.</returns>
    /// <exception cref="ArgumentException">A hole of <paramref name="sql"/> has an alignment or format.</exception>
    public static IQueryable<TEntity> FromSql<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(this DbSet<TEntity> source, FormattableString sql)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sql);
        return Raw(source, sql.Format, sql.GetArguments());
    }

    /// <summary>
    /// A query over the rows of a SQL text, as <see cref="FromSql"/>, with the holes written <c>{0}</c>, <c>{1}</c>…
    /// and their values given apart; EF Core's <c>FromSqlRaw</c>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type; the text returns a column for each of its mapped properties.</typeparam>
    /// <param name="source">The set the rows belong to.</param>
    /// <param name="sql">The text; <c>{n}</c> is the parameter <paramref name="parameters"/>[n], and <c>{{</c>/<c>}}</c> a literal brace.</param>
    /// <param name="parameters">The values of the holes; every one is used.</param>
    /// <returns>The query.</returns>
    /// <exception cref="ArgumentException">
    /// A hole has an alignment or format or refers past <paramref name="parameters"/>, a brace is unmatched, or a value is
    /// used by no hole.
    /// </exception>
    public static IQueryable<TEntity> FromSqlRaw<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(this DbSet<TEntity> source, string sql, params object?[] parameters)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(parameters);
        return Raw(source, sql, parameters);
    }

    /// <summary>Every row of the query, in order, as a list.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The rows.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<List<TSource>> ToListAsync<TSource>(
        this IQueryable<TSource> source,
        CancellationToken cancellationToken = default
    )
    {
        return Run<TSource, List<TSource>>(source, TerminalOperator.ToList, nameof(ToListAsync), cancellationToken);
    }

    /// <summary>Every row of the query, in order, as an array.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The rows.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource[]> ToArrayAsync<TSource>(
        this IQueryable<TSource> source,
        CancellationToken cancellationToken = default
    )
    {
        return Run<TSource, TSource[]>(source, TerminalOperator.ToArray, nameof(ToArrayAsync), cancellationToken);
    }

    /// <summary>
    /// The rows of the query, read one at a time. Each enumeration executes the query again; from its first row until it
    /// is disposed or reaches its end, it holds the context's connection, and any other operation that needs it throws.
    /// The token of <c>GetAsyncEnumerator</c> (<c>WithCancellation</c>) cancels it.
    /// </summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <returns>The rows, as an asynchronous sequence.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static IAsyncEnumerable<TSource> AsAsyncEnumerable<TSource>(this IQueryable<TSource> source) =>
        ProviderOf(source, nameof(AsAsyncEnumerable)).Stream<TSource>(source.Expression);

    /// <summary>The first row; throws when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The row.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource> FirstAsync<TSource>(
        this IQueryable<TSource> source,
        CancellationToken cancellationToken = default
    )
    {
        return Run<TSource, TSource>(source, TerminalOperator.First, nameof(FirstAsync), cancellationToken);
    }

    /// <summary>The first row; throws when there is none. Rows are filtered by <paramref name="predicate"/> first.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="predicate">The condition the rows are filtered by first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The row.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource> FirstAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(FirstAsync));
        ArgumentNullException.ThrowIfNull(predicate);
        return provider.ExecuteAsync<TSource, TSource>(
            source.Where(predicate).Expression,
            TerminalOperator.First,
            cancellationToken
        );
    }

    /// <summary>The first row, or the default when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The row or the default.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource?> FirstOrDefaultAsync<TSource>(
        this IQueryable<TSource> source,
        CancellationToken cancellationToken = default
    )
    {
        return Run<TSource, TSource?>(source, TerminalOperator.FirstOrDefault, nameof(FirstOrDefaultAsync), cancellationToken);
    }

    /// <summary>The first row, or the default when there is none. Rows are filtered by <paramref name="predicate"/> first.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="predicate">The condition the rows are filtered by first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The row or the default.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource?> FirstOrDefaultAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(FirstOrDefaultAsync));
        ArgumentNullException.ThrowIfNull(predicate);
        return provider.ExecuteAsync<TSource, TSource?>(
            source.Where(predicate).Expression,
            TerminalOperator.FirstOrDefault,
            cancellationToken
        );
    }

    /// <summary>The only row; throws when there is none or more than one.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The row.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource> SingleAsync<TSource>(
        this IQueryable<TSource> source,
        CancellationToken cancellationToken = default
    )
    {
        return Run<TSource, TSource>(source, TerminalOperator.Single, nameof(SingleAsync), cancellationToken);
    }

    /// <summary>The only row; throws when there is none or more than one. Rows are filtered by <paramref name="predicate"/> first.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="predicate">The condition the rows are filtered by first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The row.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource> SingleAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SingleAsync));
        ArgumentNullException.ThrowIfNull(predicate);
        return provider.ExecuteAsync<TSource, TSource>(
            source.Where(predicate).Expression,
            TerminalOperator.Single,
            cancellationToken
        );
    }

    /// <summary>The only row, or the default when there is none; throws when there is more than one.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The row or the default.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource?> SingleOrDefaultAsync<TSource>(
        this IQueryable<TSource> source,
        CancellationToken cancellationToken = default
    )
    {
        return Run<TSource, TSource?>(source, TerminalOperator.SingleOrDefault, nameof(SingleOrDefaultAsync), cancellationToken);
    }

    /// <summary>The only row, or the default when there is none; throws when there is more than one. Rows are filtered by <paramref name="predicate"/> first.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="predicate">The condition the rows are filtered by first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The row or the default.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource?> SingleOrDefaultAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SingleOrDefaultAsync));
        ArgumentNullException.ThrowIfNull(predicate);
        return provider.ExecuteAsync<TSource, TSource?>(
            source.Where(predicate).Expression,
            TerminalOperator.SingleOrDefault,
            cancellationToken
        );
    }

    /// <summary>Whether the query has a row.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Whether a row exists.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<bool> AnyAsync<TSource>(this IQueryable<TSource> source, CancellationToken cancellationToken = default)
    {
        return Run<TSource, bool>(source, TerminalOperator.Any, nameof(AnyAsync), cancellationToken);
    }

    /// <summary>Whether the query has a row. Rows are filtered by <paramref name="predicate"/> first.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="predicate">The condition the rows are filtered by first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Whether a row exists.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<bool> AnyAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AnyAsync));
        ArgumentNullException.ThrowIfNull(predicate);
        return provider.ExecuteAsync<TSource, bool>(source.Where(predicate).Expression, TerminalOperator.Any, cancellationToken);
    }

    /// <summary>The number of rows; throws <see cref="OverflowException"/> past <see cref="int.MaxValue"/>.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The count.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<int> CountAsync<TSource>(this IQueryable<TSource> source, CancellationToken cancellationToken = default)
    {
        return Run<TSource, int>(source, TerminalOperator.Count, nameof(CountAsync), cancellationToken);
    }

    /// <summary>The number of rows; throws <see cref="OverflowException"/> past <see cref="int.MaxValue"/>. Rows are filtered by <paramref name="predicate"/> first.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="predicate">The condition the rows are filtered by first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The count.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<int> CountAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(CountAsync));
        ArgumentNullException.ThrowIfNull(predicate);
        return provider.ExecuteAsync<TSource, int>(source.Where(predicate).Expression, TerminalOperator.Count, cancellationToken);
    }

    /// <summary>The number of rows.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The count.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<long> LongCountAsync<TSource>(
        this IQueryable<TSource> source,
        CancellationToken cancellationToken = default
    )
    {
        return Run<TSource, long>(source, TerminalOperator.LongCount, nameof(LongCountAsync), cancellationToken);
    }

    /// <summary>The number of rows. Rows are filtered by <paramref name="predicate"/> first.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="predicate">The condition the rows are filtered by first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The count.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<long> LongCountAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(LongCountAsync));
        ArgumentNullException.ThrowIfNull(predicate);
        return provider.ExecuteAsync<TSource, long>(
            source.Where(predicate).Expression,
            TerminalOperator.LongCount,
            cancellationToken
        );
    }

    /// <summary>Whether every row satisfies <paramref name="predicate"/>.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="predicate">The condition the rows are filtered by first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Whether no row fails it.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<bool> AllAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AllAsync));
        ArgumentNullException.ThrowIfNull(predicate);
        return provider.ExecuteAsync<TSource, bool>(source.Where(predicate).Expression, TerminalOperator.All, cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<int> SumAsync(this IQueryable<int> source, CancellationToken cancellationToken = default)
    {
        return Run<int, int>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<int> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, int>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<int, int>(source.Select(selector).Expression, TerminalOperator.Sum, cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double> AverageAsync(this IQueryable<int> source, CancellationToken cancellationToken = default)
    {
        return Run<int, double>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, int>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<int, double>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<int?> SumAsync(this IQueryable<int?> source, CancellationToken cancellationToken = default)
    {
        return Run<int?, int?>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<int?> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, int?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<int?, int?>(source.Select(selector).Expression, TerminalOperator.Sum, cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double?> AverageAsync(this IQueryable<int?> source, CancellationToken cancellationToken = default)
    {
        return Run<int?, double?>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double?> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, int?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<int?, double?>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<long> SumAsync(this IQueryable<long> source, CancellationToken cancellationToken = default)
    {
        return Run<long, long>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<long> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, long>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<long, long>(source.Select(selector).Expression, TerminalOperator.Sum, cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double> AverageAsync(this IQueryable<long> source, CancellationToken cancellationToken = default)
    {
        return Run<long, double>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, long>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<long, double>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<long?> SumAsync(this IQueryable<long?> source, CancellationToken cancellationToken = default)
    {
        return Run<long?, long?>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<long?> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, long?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<long?, long?>(source.Select(selector).Expression, TerminalOperator.Sum, cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double?> AverageAsync(this IQueryable<long?> source, CancellationToken cancellationToken = default)
    {
        return Run<long?, double?>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double?> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, long?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<long?, double?>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<float> SumAsync(this IQueryable<float> source, CancellationToken cancellationToken = default)
    {
        return Run<float, float>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<float> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, float>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<float, float>(source.Select(selector).Expression, TerminalOperator.Sum, cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<float> AverageAsync(this IQueryable<float> source, CancellationToken cancellationToken = default)
    {
        return Run<float, float>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<float> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, float>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<float, float>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<float?> SumAsync(this IQueryable<float?> source, CancellationToken cancellationToken = default)
    {
        return Run<float?, float?>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<float?> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, float?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<float?, float?>(source.Select(selector).Expression, TerminalOperator.Sum, cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<float?> AverageAsync(this IQueryable<float?> source, CancellationToken cancellationToken = default)
    {
        return Run<float?, float?>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<float?> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, float?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<float?, float?>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double> SumAsync(this IQueryable<double> source, CancellationToken cancellationToken = default)
    {
        return Run<double, double>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, double>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<double, double>(source.Select(selector).Expression, TerminalOperator.Sum, cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double> AverageAsync(this IQueryable<double> source, CancellationToken cancellationToken = default)
    {
        return Run<double, double>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, double>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<double, double>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double?> SumAsync(this IQueryable<double?> source, CancellationToken cancellationToken = default)
    {
        return Run<double?, double?>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double?> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, double?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<double?, double?>(
            source.Select(selector).Expression,
            TerminalOperator.Sum,
            cancellationToken
        );
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double?> AverageAsync(this IQueryable<double?> source, CancellationToken cancellationToken = default)
    {
        return Run<double?, double?>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<double?> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, double?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<double?, double?>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<decimal> SumAsync(this IQueryable<decimal> source, CancellationToken cancellationToken = default)
    {
        return Run<decimal, decimal>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<decimal> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, decimal>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<decimal, decimal>(
            source.Select(selector).Expression,
            TerminalOperator.Sum,
            cancellationToken
        );
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<decimal> AverageAsync(this IQueryable<decimal> source, CancellationToken cancellationToken = default)
    {
        return Run<decimal, decimal>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<decimal> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, decimal>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<decimal, decimal>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<decimal?> SumAsync(this IQueryable<decimal?> source, CancellationToken cancellationToken = default)
    {
        return Run<decimal?, decimal?>(source, TerminalOperator.Sum, nameof(SumAsync), cancellationToken);
    }

    /// <summary>The sum of the values; 0 when there is none.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<decimal?> SumAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, decimal?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(SumAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<decimal?, decimal?>(
            source.Select(selector).Expression,
            TerminalOperator.Sum,
            cancellationToken
        );
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<decimal?> AverageAsync(this IQueryable<decimal?> source, CancellationToken cancellationToken = default)
    {
        return Run<decimal?, decimal?>(source, TerminalOperator.Average, nameof(AverageAsync), cancellationToken);
    }

    /// <summary>The average of the values; throws when there is none, unless the result is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<decimal?> AverageAsync<TSource>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, decimal?>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(AverageAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<decimal?, decimal?>(
            source.Select(selector).Expression,
            TerminalOperator.Average,
            cancellationToken
        );
    }

    /// <summary>The smallest value; throws when there is none, unless the type is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource> MinAsync<TSource>(this IQueryable<TSource> source, CancellationToken cancellationToken = default)
    {
        return Run<TSource, TSource>(source, TerminalOperator.Min, nameof(MinAsync), cancellationToken);
    }

    /// <summary>The smallest value; throws when there is none, unless the type is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TResult> MinAsync<TSource, TResult>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, TResult>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(MinAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<TResult, TResult>(
            source.Select(selector).Expression,
            TerminalOperator.Min,
            cancellationToken
        );
    }

    /// <summary>The largest value; throws when there is none, unless the type is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TSource> MaxAsync<TSource>(this IQueryable<TSource> source, CancellationToken cancellationToken = default)
    {
        return Run<TSource, TSource>(source, TerminalOperator.Max, nameof(MaxAsync), cancellationToken);
    }

    /// <summary>The largest value; throws when there is none, unless the type is nullable.</summary>
    /// <param name="source">A set, or a query composed from one.</param>
    /// <param name="selector">The value taken from each row first.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The value.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    public static Task<TResult> MaxAsync<TSource, TResult>(
        this IQueryable<TSource> source,
        Expression<Func<TSource, TResult>> selector,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(MaxAsync));
        ArgumentNullException.ThrowIfNull(selector);
        return provider.ExecuteAsync<TResult, TResult>(
            source.Select(selector).Expression,
            TerminalOperator.Max,
            cancellationToken
        );
    }

    /// <summary>
    /// Deletes every row of the query with one <c>DELETE</c> statement, loading none of them. The change tracker is
    /// neither read nor changed: an entity the context tracks keeps its values and its state, and no concurrency token is
    /// checked. Foreign keys are the database's to enforce: a delete the schema restricts fails with its SQLSTATE, a
    /// cascading one cascades on the server, and the model's delete behaviours do not run. Inside a transaction of the
    /// context the statement runs in a savepoint, so a failure leaves the transaction usable.
    /// </summary>
    /// <typeparam name="TSource">The entity type whose rows are deleted.</typeparam>
    /// <param name="source">A set, or a query composed from one, whose elements are entities mapped to a table.</param>
    /// <param name="cancellationToken">Cancels the statement; one cancelled after it was sent may have run.</param>
    /// <returns>The number of rows deleted, at most <see cref="int.MaxValue"/>; 0 when no row matches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="source"/> is not a query of a Darkraise.Data context.</exception>
    /// <exception cref="NotSupportedException">The query's rows cannot be deleted by one statement.</exception>
    /// <exception cref="Drivers.DatabaseException">The statement failed; its flags say whether it may be retried.</exception>
    public static Task<int> ExecuteDeleteAsync<TSource>(
        this IQueryable<TSource> source,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(ExecuteDeleteAsync));
        return provider.Bulk.ExecuteAsync(
            source.Expression,
            TerminalOperator.ExecuteDelete,
            nameof(ExecuteDeleteAsync),
            cancellationToken
        );
    }

    /// <summary>
    /// Updates every row of the query with one <c>UPDATE</c> statement, loading none of them. The change tracker is
    /// neither read nor changed: an entity the context tracks keeps its values, its snapshot and its state, and a later
    /// save writes from them. No concurrency token is checked or advanced: filter on the token in <c>Where</c> and set it
    /// with <c>SetProperty</c> where that is wanted. Foreign keys are the database's to enforce. Inside a transaction of
    /// the context the statement runs in a savepoint, so a failure leaves the transaction usable.
    /// </summary>
    /// <typeparam name="TSource">The entity type whose rows are updated.</typeparam>
    /// <param name="source">A set, or a query composed from one, whose elements are entities mapped to a table.</param>
    /// <param name="setPropertyCalls">
    /// Names the properties to set, one <c>SetProperty</c> call each; it runs once per call of this method.
    /// </param>
    /// <param name="cancellationToken">Cancels the statement; one cancelled after it was sent may have run.</param>
    /// <returns>The number of rows updated, at most <see cref="int.MaxValue"/>; 0 when no row matches.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="setPropertyCalls"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="source"/> is not a query of a Darkraise.Data context; or no property is set, one is set twice, or
    /// one is the row version.
    /// </exception>
    /// <exception cref="NotSupportedException">The query's rows, or a set value, cannot be written as one statement.</exception>
    /// <exception cref="Drivers.DatabaseException">The statement failed; its flags say whether it may be retried.</exception>
    public static Task<int> ExecuteUpdateAsync<TSource>(
        this IQueryable<TSource> source,
        Action<UpdateSettersBuilder<TSource>> setPropertyCalls,
        CancellationToken cancellationToken = default
    )
    {
        ContextQueryProvider provider = ProviderOf(source, nameof(ExecuteUpdateAsync));
        ArgumentNullException.ThrowIfNull(setPropertyCalls);
        var setters = new UpdateSettersBuilder<TSource>();
        setPropertyCalls(setters);
        return provider.Bulk.ExecuteAsync(
            setters.Apply(source.Expression),
            TerminalOperator.ExecuteUpdate,
            nameof(ExecuteUpdateAsync),
            cancellationToken
        );
    }

    private static Task<TResult> Run<TElement, TResult>(
        IQueryable<TElement> source,
        TerminalOperator terminal,
        string method,
        CancellationToken cancellationToken
    ) => ProviderOf(source, method).ExecuteAsync<TElement, TResult>(source.Expression, terminal, cancellationToken);

    private static IQueryable<TEntity> Raw<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            TEntity
    >(DbSet<TEntity> source, string format, object?[] arguments)
        where TEntity : class
    {
        var provider = (ContextQueryProvider)((IQueryable)source).Provider;
        return provider.CreateQuery<TEntity>(
            RawQueryRootExpression.Create<TEntity>(format, arguments, RawOrigin.FromSql, provider.Context)
        );
    }

    private static IncludableQueryable<TEntity, TProperty> Includable<TEntity, TProperty>(
        ContextQueryProvider provider,
        System.Reflection.MethodInfo method,
        IQueryable source,
        LambdaExpression navigationPropertyPath
    ) =>
        new IncludableQueryable<TEntity, TProperty>(
            provider.CreateQuery<TEntity>(
                Expression.Call(null, method, source.Expression, Expression.Quote(navigationPropertyPath))
            )
        );

    private static ContextQueryProvider ProviderOf(IQueryable source, string method) =>
        (source ?? throw new ArgumentNullException(nameof(source))).Provider as ContextQueryProvider
        ?? throw new InvalidOperationException(
            $"The source is not a query of a Darkraise.Data context: {method} applies only to a DbSet<T> or a query composed from one."
        );
}
