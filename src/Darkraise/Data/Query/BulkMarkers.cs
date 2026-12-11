using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Darkraise.Data.Query;

/// <summary>
/// The calls a bulk update's tree holds, one per <c>SetProperty</c>, around the source's expression. They exist to be
/// read by the translator and the shape key and are never invoked.
/// </summary>
[Experimental("DRDATA001")]
internal static class BulkMarkers
{
    /// <summary>Marks a property set to a value computed from the row.</summary>
    /// <typeparam name="TSource">The source's element type.</typeparam>
    /// <typeparam name="TProperty">The property's type.</typeparam>
    /// <param name="source">The source, or the marker of the setter before this one.</param>
    /// <param name="property">The property.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never.</returns>
    /// <exception cref="InvalidOperationException">Always: the call is a node of a tree.</exception>
    public static IQueryable<TSource> Set<TSource, TProperty>(
        IQueryable<TSource> source,
        Expression<Func<TSource, TProperty>> property,
        Expression<Func<TSource, TProperty>> value
    ) => throw Invoked();

    /// <summary>Marks a property set to a value the caller gave.</summary>
    /// <typeparam name="TSource">The source's element type.</typeparam>
    /// <typeparam name="TProperty">The property's type.</typeparam>
    /// <param name="source">The source, or the marker of the setter before this one.</param>
    /// <param name="property">The property.</param>
    /// <param name="value">The value.</param>
    /// <returns>Never.</returns>
    /// <exception cref="InvalidOperationException">Always: the call is a node of a tree.</exception>
    public static IQueryable<TSource> SetValue<TSource, TProperty>(
        IQueryable<TSource> source,
        Expression<Func<TSource, TProperty>> property,
        TProperty value
    ) => throw Invoked();

    private static InvalidOperationException Invoked() =>
        new("A bulk update's setter is a node of the statement's tree and is never called.");
}
