using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sql;

/// <summary>The column a provider maps a row version to.</summary>
/// <param name="Column">The column's name.</param>
/// <param name="StoreType">The column's store type.</param>
/// <param name="Kind">The kind the row version is written and read as.</param>
[Experimental("DRDATA001")]
internal readonly record struct RowVersionColumn(string Column, string StoreType, ScalarKind Kind);

/// <summary>A provider's store type for each scalar kind, used where no store type is configured.</summary>
[Experimental("DRDATA001")]
internal abstract class StoreTypeMapping
{
    /// <summary>The store type of a column of <paramref name="kind"/>.</summary>
    /// <param name="kind">The kind the property's binder writes.</param>
    /// <param name="maxLength">The configured maximum length; null for none.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a scalar kind.</exception>
    public abstract string StoreType(ScalarKind kind, int? maxLength);

    /// <summary>The longest identifier the server keeps, in UTF-8 bytes; a longer one is truncated or refused.</summary>
    public abstract int MaxIdentifierBytes { get; }

    /// <summary>Whether a property of <paramref name="clrType"/> can be the provider's row version, and its column.</summary>
    /// <param name="clrType">The property's type.</param>
    /// <param name="column">The row version's column when the result is true.</param>
    public abstract bool TryRowVersion(Type clrType, out RowVersionColumn column);

    /// <summary>What a row version is on this provider: the problem text of a model that maps it otherwise.</summary>
    public abstract string RowVersionRequirement { get; }

    /// <summary>
    /// Whether a column of <paramref name="storeType"/> can be compared with <c>=</c>, which a concurrency token's
    /// condition needs.
    /// </summary>
    /// <param name="storeType">The column's store type.</param>
    /// <param name="alternative">A store type that can be compared, when the result is false.</param>
    public abstract bool ComparesForEquality(string storeType, out string alternative);
}
