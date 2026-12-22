namespace Darkraise.Text.Shaping;

/// <summary>What is known of where a run may be broken or joined at a glyph.</summary>
[Flags]
public enum ShapedGlyphFlags
{
    /// <summary>Nothing set.</summary>
    None = 0,

    /// <summary>
    /// Breaking the text at the start of this glyph's cluster and shaping each side alone may give other glyphs, so a
    /// line breaker reshapes there.
    /// </summary>
    UnsafeToBreak = 0x1,

    /// <summary>
    /// Shaping the text on either side of this glyph's cluster alone and putting the runs together may give other
    /// glyphs. Computed only with <see cref="ShapingFlags.ProduceUnsafeToConcat"/>.
    /// </summary>
    UnsafeToConcat = 0x2,
}

/// <summary>One glyph of a shaped run.</summary>
/// <param name="GlyphId">The glyph in the font.</param>
/// <param name="Cluster">The UTF-16 index, in the text given to the shaper, of the first code unit of its cluster.</param>
/// <param name="XAdvance">How far the pen moves right after the glyph, in font units.</param>
/// <param name="YAdvance">How far the pen moves up after the glyph, in font units; negative in top-to-bottom text.</param>
/// <param name="XOffset">How far right of the pen the glyph is drawn, in font units.</param>
/// <param name="YOffset">How far above the pen the glyph is drawn, in font units.</param>
/// <param name="Flags">Where the run may be broken or joined.</param>
public readonly record struct ShapedGlyph(
    ushort GlyphId,
    int Cluster,
    float XAdvance,
    float YAdvance,
    float XOffset,
    float YOffset,
    ShapedGlyphFlags Flags
);
