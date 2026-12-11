using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Query;

/// <summary>Which public operator a raw SQL root came from; part of its shape.</summary>
[Experimental("DRDATA001")]
internal enum RawOrigin
{
    Set,
    FromSql,
    SqlQuery,
}

/// <summary>
/// The root of a query over a raw SQL text: the text and its origin are structure, each hole is a value. The text is
/// the caller's and holds no value; every argument is a hole, sent as a parameter.
/// </summary>
[Experimental("DRDATA001")]
internal abstract class RawQueryRootExpression : QueryRootExpression
{
    private protected RawQueryRootExpression(string text, IReadOnlyList<Expression> holes, RawOrigin origin)
    {
        Text = text;
        Holes = holes;
        Origin = origin;
    }

    /// <summary>The text, with <c>{n}</c> holes and <c>{{</c>/<c>}}</c> for literal braces.</summary>
    public string Text { get; }

    /// <summary>
    /// One node per argument, in argument order: a <see cref="ConstantExpression"/> typed by the value's runtime type
    /// (<see cref="object"/> for null) in a live tree, a <see cref="SlotExpression"/> in a shape.
    /// </summary>
    public IReadOnlyList<Expression> Holes { get; }

    /// <summary>The operator the root came from.</summary>
    public RawOrigin Origin { get; }

    /// <summary>
    /// Parses <paramref name="format"/> against <paramref name="arguments"/> (failing before any I/O) and builds the root,
    /// one constant per argument.
    /// </summary>
    /// <typeparam name="T">The row type.</typeparam>
    /// <param name="format">The text, with <c>{n}</c> holes.</param>
    /// <param name="arguments">The arguments, one per hole number.</param>
    /// <param name="origin">The operator the root comes from.</param>
    /// <param name="owner">The context whose query the root starts.</param>
    /// <returns>The root.</returns>
    /// <exception cref="ArgumentException">The text and the arguments do not match (<see cref="RawSqlText.Parse"/>).</exception>
    public static RawQueryRootExpression<T> Create<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
        )]
            T
    >(string format, object?[] arguments, RawOrigin origin, object owner)
    {
        RawSqlText.Parse(format, arguments.Length);
        Expression[] holes = [.. arguments.Select(value => Constant(value, value?.GetType() ?? typeof(object)))];
        return new RawQueryRootExpression<T>(format, holes, origin) { Owner = new WeakReference<object>(owner) };
    }

    /// <summary>The same root, with its owner, over other hole nodes.</summary>
    /// <param name="holes">The holes, one per argument.</param>
    /// <returns>The new root.</returns>
    public abstract RawQueryRootExpression WithHoles(IReadOnlyList<Expression> holes);

    /// <summary>The ad hoc row type of <see cref="QueryRootExpression.EntityType"/>, through the root's own type argument.</summary>
    /// <param name="rowTypes">The model's row types.</param>
    /// <returns>The projection, its columns read from ordinal 0 on.</returns>
    /// <exception cref="InvalidOperationException">The type cannot be a row type (<see cref="RowTypes.For{T}(int)"/>).</exception>
    public abstract NewProjection RowType(RowTypes rowTypes);
}

/// <summary>The root of a raw SQL query whose rows are <typeparamref name="T"/>.</summary>
/// <typeparam name="T">The row type: an entity type, an ad hoc row type or a scalar.</typeparam>
[Experimental("DRDATA001")]
internal sealed class RawQueryRootExpression<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor
    )]
        T
>(string text, IReadOnlyList<Expression> holes, RawOrigin origin) : RawQueryRootExpression(text, holes, origin)
{
    /// <inheritdoc/>
    public override Type EntityType => typeof(T);

    /// <inheritdoc/>
    public override Type Type => typeof(IQueryable<T>);

    /// <inheritdoc/>
    public override RawQueryRootExpression WithHoles(IReadOnlyList<Expression> holes) =>
        new RawQueryRootExpression<T>(Text, holes, Origin) { Owner = Owner };

    /// <inheritdoc/>
    public override NewProjection RowType(RowTypes rowTypes) => rowTypes.For<T>(0);
}
