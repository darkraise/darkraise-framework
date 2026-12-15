namespace Darkraise.Text.Fonts;

/// <summary>
/// A face whose metrics can be asked for, all in font units. Safe to use from several threads at once. A glyph id the
/// font does not hold has no advance and no bearing: it answers 0, or null where the member can.
/// </summary>
public sealed class FontInstance
{
    internal FontInstance(FontFace face) => Face = face;

    /// <summary>The face.</summary>
    public FontFace Face { get; }

    /// <summary>The line metrics.</summary>
    public FontMetrics Metrics => Face.Sfnt.Metrics;

    /// <summary>The distance to the next glyph's origin in horizontal text.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The advance.</returns>
    public float GetAdvanceWidth(ushort glyphId) => Face.Sfnt.GetAdvanceWidth(glyphId);

    /// <summary>The distance from the glyph's origin to the left edge of its outline.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The side bearing.</returns>
    public float GetLeftSideBearing(ushort glyphId) => Face.Sfnt.GetLeftSideBearing(glyphId);

    /// <summary>The distance to the next glyph's origin in vertical text.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The advance, or null when the font has no vertical metrics.</returns>
    public float? GetAdvanceHeight(ushort glyphId) => Face.Sfnt.GetAdvanceHeight(glyphId);

    /// <summary>The distance from the glyph's vertical origin down to the top edge of its outline.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The side bearing, or null when the font has no vertical metrics.</returns>
    public float? GetTopSideBearing(ushort glyphId) => Face.Sfnt.GetTopSideBearing(glyphId);

    /// <summary>The y coordinate of the glyph's origin in vertical text, from the <c>VORG</c> table.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The origin, or null when the font has no <c>VORG</c> table.</returns>
    public float? GetVerticalOrigin(ushort glyphId) => Face.Sfnt.GetVerticalOrigin(glyphId);
}
