using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sql;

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
}
