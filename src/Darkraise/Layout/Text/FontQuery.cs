namespace Darkraise.Layout.Text;

/// <summary>A font as CSS asks for it: the families in order of preference, the size, the weight and the slant.</summary>
public readonly record struct FontQuery
{
    /// <summary>Creates a query.</summary>
    /// <param name="families">Family names, the generic ones (<c>serif</c>, <c>sans-serif</c>, <c>monospace</c> …) lowercased.</param>
    /// <param name="size">The size in CSS pixels.</param>
    /// <param name="weight">The weight, 1 to 1000.</param>
    /// <param name="slant">The slant.</param>
    /// <exception cref="ArgumentNullException"><paramref name="families"/> is null.</exception>
    public FontQuery(IReadOnlyList<string> families, float size, float weight = 400, FontSlant slant = FontSlant.Normal)
    {
        ArgumentNullException.ThrowIfNull(families);
        Families = families;
        Size = size;
        Weight = weight;
        Slant = slant;
    }

    /// <summary>The family names in order of preference.</summary>
    public IReadOnlyList<string> Families { get; }

    /// <summary>The size in CSS pixels.</summary>
    public float Size { get; }

    /// <summary>The weight, 1 to 1000.</summary>
    public float Weight { get; }

    /// <summary>The slant.</summary>
    public FontSlant Slant { get; }

    /// <summary>What else the style says of the font, which the fonts of a page follow; null for nothing.</summary>
    internal FontTraits? Traits { get; init; }

    /// <summary>Whether two queries ask for the same font: the same families in order, size, weight, slant and settings.</summary>
    /// <param name="other">The other query.</param>
    /// <returns>True when they are equal.</returns>
    public bool Equals(FontQuery other)
    {
        if (Size != other.Size || Weight != other.Weight || Slant != other.Slant || Traits != other.Traits)
            return false;
        IReadOnlyList<string> a = Families ?? [];
        IReadOnlyList<string> b = other.Families ?? [];
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                return false;
        return true;
    }

    /// <summary>A hash code agreeing with <see cref="Equals(FontQuery)"/>.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Size);
        hash.Add(Weight);
        hash.Add(Slant);
        hash.Add(Traits);
        foreach (string family in Families ?? [])
            hash.Add(family, StringComparer.Ordinal);
        return hash.ToHashCode();
    }
}
