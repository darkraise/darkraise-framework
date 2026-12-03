using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Darkraise.Data;

/// <summary>The query provider of a context: it composes queries and refuses to execute them synchronously.</summary>
[Experimental("DRDATA001")]
internal sealed class ContextQueryProvider : IQueryProvider
{
    // The operators Execute refuses by naming their asynchronous counterpart (spec §3.1).
    private static readonly HashSet<string> AsyncCounterparts =
    [
        nameof(Queryable.First),
        nameof(Queryable.FirstOrDefault),
        nameof(Queryable.Single),
        nameof(Queryable.SingleOrDefault),
        nameof(Queryable.Any),
        nameof(Queryable.All),
        nameof(Queryable.Count),
        nameof(Queryable.LongCount),
        nameof(Queryable.Sum),
        nameof(Queryable.Average),
        nameof(Queryable.Min),
        nameof(Queryable.Max),
    ];

    /// <summary>A provider over <paramref name="context"/>.</summary>
    /// <param name="context">The context whose sets the queries read.</param>
    // A query over decimal binds decimal's operator methods, which trimming would otherwise remove (architecture §3.5).
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, typeof(decimal))]
    public ContextQueryProvider(DbContext context) => Context = context;

    /// <summary>The context the queries run on.</summary>
    internal DbContext Context { get; }

    /// <inheritdoc/>
    public IQueryable CreateQuery(Expression expression) =>
        throw new NotSupportedException(
            "CreateQuery(Expression) is not supported by Darkraise.Data queries: compose them with the generic operators of System.Linq.Queryable."
        );

    /// <inheritdoc/>
    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        return new ContextQueryable<TElement>(this, expression);
    }

    /// <inheritdoc/>
    public object? Execute(Expression expression) => throw ExecutionRefused(expression);

    /// <inheritdoc/>
    public TResult Execute<TResult>(Expression expression) => throw ExecutionRefused(expression);

    /// <summary>The refusal of enumerating a query.</summary>
    internal static NotSupportedException EnumerationRefused() =>
        new(
            "Queries of a Darkraise.Data context execute asynchronously: use ToListAsync or AsAsyncEnumerable instead of enumerating the query."
        );

    private static NotSupportedException ExecutionRefused(Expression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        string op = expression is MethodCallExpression call ? call.Method.Name : nameof(Execute);
        return AsyncCounterparts.Contains(op)
            ? new NotSupportedException(
                $"Queries of a Darkraise.Data context execute asynchronously: use {op}Async instead of {op}."
            )
            : new NotSupportedException($"{op} is not supported by Darkraise.Data queries.");
    }
}
