using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata;

/// <summary>The values of a composite key in key order, equal when every value is equal, usable as a dictionary key.</summary>
[Experimental("DRDATA001")]
internal readonly struct CompositeKey : IEquatable<CompositeKey>
{
    private readonly ScalarValue[]? values;

    /// <param name="values">The key's values in key order; the key keeps the array, so it must not change afterwards.</param>
    public CompositeKey(ScalarValue[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        this.values = values;
    }

    public int Count => Values.Length;

    public ScalarValue this[int index] => Values[index];

    private ScalarValue[] Values => values ?? [];

    public bool Equals(CompositeKey other)
    {
        ScalarValue[] mine = Values;
        ScalarValue[] theirs = other.Values;
        if (mine.Length != theirs.Length)
            return false;
        for (int i = 0; i < mine.Length; i++)
        {
            if (!mine[i].Equals(theirs[i]))
                return false;
        }
        return true;
    }

    public override bool Equals(object? obj) => obj is CompositeKey other && Equals(other);

    /// <summary>The key's values as invariant text, in key order.</summary>
    public string ToInvariantText() => string.Join(", ", Values.Select(value => value.ToInvariantText()));

    public override int GetHashCode()
    {
        HashCode hash = default;
        foreach (ScalarValue value in Values)
            hash.Add(value);
        return hash.ToHashCode();
    }

    public static bool operator ==(CompositeKey left, CompositeKey right) => left.Equals(right);

    public static bool operator !=(CompositeKey left, CompositeKey right) => !left.Equals(right);
}
