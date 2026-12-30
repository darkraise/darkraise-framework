using Darkraise.Text.Fonts;

namespace Darkraise.Text.FontCollections;

/// <summary>The font a <see cref="FontCollection"/> gives for a request.</summary>
public sealed record FontMatch
{
    internal FontMatch(CollectionFont font, FontRequest request, bool isSubstitute)
    {
        Font = font;
        IsSubstitute = isSubstitute;
        var axes = new List<FontVariation>();
        int weight = Vary("wght", request.Weight) ?? font.Weight;
        Vary("wdth", WidthPercent(request.Width));
        bool isSlanted = font.IsSlanted;
        if (request.IsItalic && !isSlanted)
        {
            isSlanted = Vary("ital", 1) > 0 || (font.Axis("slnt") is { Minimum: < 0 } && Vary("slnt", -12) < 0);
        }

        Variations = axes.ToArray();
        NeedsBold = request.Weight >= 600 && weight < 600;
        NeedsSlant = request.IsItalic && !isSlanted;

        int? Vary(string tag, float value)
        {
            if (font.Axis(tag) is not { } axis)
            {
                return null;
            }

            float set = Math.Clamp(value, axis.Minimum, axis.Maximum);
            axes.Add(new FontVariation(tag, set));
            return (int)set;
        }
    }

    /// <summary>The face.</summary>
    public CollectionFont Font { get; }

    /// <summary>Where a variable font is set for the request; empty for one that does not vary.</summary>
    public IReadOnlyList<FontVariation> Variations { get; }

    /// <summary>Whether the family asked for is missing and this one stands in.</summary>
    public bool IsSubstitute { get; }

    /// <summary>Whether bold text was asked for and the font has none, so that it is to be made bold.</summary>
    public bool NeedsBold { get; }

    /// <summary>Whether italic text was asked for and the font has none, so that it is to be slanted.</summary>
    public bool NeedsSlant { get; }

    /// <summary>Loads the face and sets it for the request.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The font.</returns>
    /// <inheritdoc cref="CollectionFont.Load" path="/exception"/>
    public FontInstance Load(CancellationToken cancellationToken = default)
    {
        FontFace face = Font.Load(cancellationToken);
        return Variations.Count == 0 ? face.DefaultInstance : face.CreateInstance([.. Variations]);
    }

    /// <summary>Whether both are the same face, set and changed alike.</summary>
    /// <param name="other">The other match.</param>
    /// <returns>True when they draw alike.</returns>
    public bool Equals(FontMatch? other) =>
        other is not null
        && Font == other.Font
        && (NeedsBold, NeedsSlant) == (other.NeedsBold, other.NeedsSlant)
        && Variations.SequenceEqual(other.Variations);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Font);
        hash.Add(NeedsBold);
        hash.Add(NeedsSlant);
        foreach (FontVariation variation in Variations)
        {
            hash.Add(variation);
        }

        return hash.ToHashCode();
    }

    // OpenType's percentages of the width classes.
    private static float WidthPercent(int width) =>
        width switch
        {
            <= 1 => 50,
            2 => 62.5f,
            3 => 75,
            4 => 87.5f,
            5 => 100,
            6 => 112.5f,
            7 => 125,
            8 => 150,
            _ => 200,
        };
}
