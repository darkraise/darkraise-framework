using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Darkraise.Data.Query;

/// <summary>
/// The root of a query over a set: it holds the entity type and nothing else, so a cached tree never keeps a context alive.
/// </summary>
[Experimental("DRDATA001")]
internal abstract class QueryRootExpression : Expression
{
    /// <summary>The entity type the query reads.</summary>
    public abstract Type EntityType { get; }

    /// <summary>
    /// The context whose set or raw SQL query this root is, or null for a root no context made; a query runs only the roots
    /// of its own context.
    /// Weak, because the query cache keeps the roots of the trees it saw and must not keep their contexts alive.
    /// </summary>
    public WeakReference<object>? Owner { get; init; }

    /// <summary>Whether this root is a set of a context other than <paramref name="context"/>.</summary>
    public bool IsForeign(object context) =>
        Owner is { } owner && !(owner.TryGetTarget(out object? target) && ReferenceEquals(target, context));

    /// <inheritdoc/>
    public sealed override ExpressionType NodeType => ExpressionType.Extension;

    /// <inheritdoc/>
    public sealed override bool CanReduce => false;

    /// <inheritdoc/>
    public override string ToString() => EntityType.Name;

    /// <inheritdoc/>
    // The default throws for a node that cannot be reduced.
    protected sealed override Expression VisitChildren(ExpressionVisitor visitor) => this;
}

/// <summary>The root of a query over the set of <typeparamref name="TEntity"/>.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class QueryRootExpression<TEntity> : QueryRootExpression
    where TEntity : class
{
    /// <inheritdoc/>
    public override Type EntityType => typeof(TEntity);

    /// <inheritdoc/>
    public override Type Type => typeof(IQueryable<TEntity>);
}
