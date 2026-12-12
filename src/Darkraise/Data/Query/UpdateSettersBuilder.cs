using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Darkraise.Data.Query;

/// <summary>
/// Collects the properties an <c>ExecuteUpdateAsync</c> call sets; EF Core's <c>UpdateSettersBuilder</c>. The call
/// creates one builder and runs its delegate on it once, so the delegate's side effects happen once per call, whether or
/// not the statement's text is already cached.
/// </summary>
/// <typeparam name="TSource">The element type of the query the statement updates.</typeparam>
[Experimental("DRDATA001")]
public sealed class UpdateSettersBuilder<TSource>
{
    private readonly List<(MethodInfo Marker, Expression Property, Expression Value)> setters = [];

    internal UpdateSettersBuilder() { }

    /// <summary>Sets a property to a value computed from each row.</summary>
    /// <typeparam name="TProperty">The property's type.</typeparam>
    /// <param name="propertyExpression">The property, written <c>e =&gt; e.Property</c>.</param>
    /// <param name="valueExpression">
    /// The value, which may read the row's columns. It is translated to SQL; a value it captures is sent as a parameter and
    /// never reaches the statement's text.
    /// </param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public UpdateSettersBuilder<TSource> SetProperty<TProperty>(
        Expression<Func<TSource, TProperty>> propertyExpression,
        Expression<Func<TSource, TProperty>> valueExpression
    )
    {
        ArgumentNullException.ThrowIfNull(propertyExpression);
        ArgumentNullException.ThrowIfNull(valueExpression);
        // The method of a delegate over the closed marker, so that NativeAOT keeps the instantiation.
        Func<
            IQueryable<TSource>,
            Expression<Func<TSource, TProperty>>,
            Expression<Func<TSource, TProperty>>,
            IQueryable<TSource>
        > marker = BulkMarkers.Set;
        setters.Add((marker.Method, Expression.Quote(propertyExpression), Expression.Quote(valueExpression)));
        return this;
    }

    /// <summary>Sets a property to one value for every row.</summary>
    /// <typeparam name="TProperty">The property's type.</typeparam>
    /// <param name="propertyExpression">The property, written <c>e =&gt; e.Property</c>.</param>
    /// <param name="valueExpression">The value. It is sent as a parameter and never reaches the statement's text.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="propertyExpression"/> is null.</exception>
    public UpdateSettersBuilder<TSource> SetProperty<TProperty>(
        Expression<Func<TSource, TProperty>> propertyExpression,
        TProperty valueExpression
    )
    {
        ArgumentNullException.ThrowIfNull(propertyExpression);
        Func<IQueryable<TSource>, Expression<Func<TSource, TProperty>>, TProperty, IQueryable<TSource>> marker =
            BulkMarkers.SetValue;
        setters.Add(
            (marker.Method, Expression.Quote(propertyExpression), Expression.Constant(valueExpression, typeof(TProperty)))
        );
        return this;
    }

    /// <summary>Wraps <paramref name="source"/> in one marker call per setter, in call order.</summary>
    /// <param name="source">The expression of the query the statement updates.</param>
    /// <returns>The tree of the bulk update; <paramref name="source"/> itself when nothing is set.</returns>
    internal Expression Apply(Expression source)
    {
        foreach ((MethodInfo marker, Expression property, Expression value) in setters)
            source = Expression.Call(marker, source, property, value);
        return source;
    }
}
