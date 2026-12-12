using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata;

/// <summary>
/// The CLR class of every implicit many-to-many join entity type: a row holds its values by property index, and the
/// join type's <see cref="RuntimeEntityType.Name"/> tells one join entity from another.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class JoinRow
{
    /// <summary>The row's values in property order; empty until the first is read or set.</summary>
    public ScalarValue[] Values { get; private set; } = [];

    /// <summary>The row's values, made <paramref name="count"/> long when there are none yet.</summary>
    internal ScalarValue[] ValuesFor(int count)
    {
        if (Values.Length == 0)
            Values = new ScalarValue[count];
        return Values;
    }
}
