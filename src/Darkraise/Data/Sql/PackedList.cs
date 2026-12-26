using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Sql;

/// <summary>
/// Collects the values of a list <c>Contains</c> for the one parameter that holds them all, where the statement has no
/// room for a placeholder per element (<see cref="SqlDialect.PackList"/>).
/// </summary>
[Experimental("DRDATA001")]
internal abstract class PackedList : ParameterWriter
{
    /// <summary>
    /// The types the values are read in, one bit each, never 0 once a value is added; the statement's text depends on them
    /// (<see cref="SqlDialect.AnyOfPacked"/>).
    /// </summary>
    public abstract int Groups { get; }

    /// <summary>The parameter's value.</summary>
    public abstract string Text { get; }
}
