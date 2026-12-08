using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>Functions a LINQ query translates; outside a query they throw.</summary>
[Experimental("DRDATA001")]
public static class EF
{
    /// <summary>
    /// Reads the property named <paramref name="propertyName"/> of <paramref name="entity"/> inside a LINQ query: a
    /// shadow property, a CLR property or a reference navigation. The name must be a constant.
    /// </summary>
    /// <typeparam name="TProperty">The property's type, or its <see cref="Nullable{T}"/>.</typeparam>
    /// <param name="entity">The entity the query reads.</param>
    /// <param name="propertyName">The property's name, a constant.</param>
    /// <returns>Nothing: the query translates the call to the property's column.</returns>
    /// <exception cref="InvalidOperationException">Always, since the call has a meaning only inside a query.</exception>
    public static TProperty Property<TProperty>(object entity, string propertyName) =>
        throw new InvalidOperationException("EF.Property can only be used inside a LINQ query.");
}
