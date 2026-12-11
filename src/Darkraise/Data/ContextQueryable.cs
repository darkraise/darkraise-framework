using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Darkraise.Data;

/// <summary>A query composed over a context's set; it executes only through the asynchronous operators.</summary>
/// <typeparam name="T">The query's element type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class ContextQueryable<T>(ContextQueryProvider provider, Expression expression) : IOrderedQueryable<T>
{
    /// <inheritdoc/>
    public Type ElementType => typeof(T);

    /// <inheritdoc/>
    public Expression Expression { get; } = expression;

    /// <inheritdoc/>
    public IQueryProvider Provider => provider;

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator() => throw ContextQueryProvider.EnumerationRefused();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
