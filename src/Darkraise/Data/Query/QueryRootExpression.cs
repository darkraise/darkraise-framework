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
