namespace Darkraise.Text.Fonts.Subsetting;

/// <summary>A glyph of a font at a place of its own in a <see cref="ComposedGlyph"/>, in the font's units.</summary>
internal readonly record struct GlyphPart(ushort GlyphId, int X, int Y);

/// <summary>A glyph that a subset has and its font has not: some of the font's in one, or a blank when it has no parts.</summary>
/// <param name="advance">What the pen moves after it, in the font's units.</param>
/// <param name="parts">The glyphs it is drawn as.</param>
internal sealed class ComposedGlyph(int advance, GlyphPart[] parts) : IEquatable<ComposedGlyph>
{
    public int Advance => advance;

    public ReadOnlySpan<GlyphPart> Parts => parts;

    public bool Equals(ComposedGlyph? other) => other is not null && Advance == other.Advance && Parts.SequenceEqual(other.Parts);

    public override bool Equals(object? obj) => Equals(obj as ComposedGlyph);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(advance);
        foreach (GlyphPart part in parts)
            hash.Add(part);
        return hash.ToHashCode();
    }
}
