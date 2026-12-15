using Darkraise.Imaging;

namespace Darkraise.Text.Fonts;

/// <summary>
/// A face whose metrics and outlines can be asked for, all in font units. Safe to use from several threads at once. A glyph id the
/// font does not hold has no advance and no bearing: it answers 0, or null where the member can.
/// </summary>
public sealed class FontInstance
{
    internal FontInstance(FontFace face) => Face = face;

    /// <summary>The face.</summary>
    public FontFace Face { get; }

    /// <summary>The line metrics.</summary>
    public FontMetrics Metrics => Face.Data.Metrics;

    /// <summary>The distance to the next glyph's origin in horizontal text.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The advance.</returns>
    public float GetAdvanceWidth(ushort glyphId) => Face.Data.GetAdvanceWidth(glyphId);

    /// <summary>
    /// The distance from the glyph's origin to the left edge of its outline, as the font states it. A CFF font that stands
    /// alone states none, so its glyph is outlined to find the edge, control points included.
    /// </summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The side bearing.</returns>
    /// <exception cref="MalformedFileException">The glyph is damaged, in a CFF font that stands alone.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The glyph passes one of the limits the font was loaded with, in a CFF font that stands alone.
    /// </exception>
    public float GetLeftSideBearing(ushort glyphId) => Face.Data.GetLeftSideBearing(glyphId);

    /// <summary>The distance to the next glyph's origin in vertical text.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The advance, or null when the font has no vertical metrics.</returns>
    public float? GetAdvanceHeight(ushort glyphId) => Face.Data.GetAdvanceHeight(glyphId);

    /// <summary>The distance from the glyph's vertical origin down to the top edge of its outline.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The side bearing, or null when the font has no vertical metrics.</returns>
    public float? GetTopSideBearing(ushort glyphId) => Face.Data.GetTopSideBearing(glyphId);

    /// <summary>
    /// The y coordinate of the glyph's origin in vertical text, from the <c>VORG</c> table, or without one from the
    /// vertical metrics and the glyph's top edge: the one a TrueType glyph declares, or the highest point of a PostScript
    /// outline, control points included.
    /// </summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The origin, or null when the font has neither.</returns>
    /// <exception cref="MalformedFileException">The glyph is damaged, in a font without a <c>VORG</c> table.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The PostScript glyph passes one of the limits the font was loaded with, in a font without a <c>VORG</c> table.
    /// </exception>
    public float? GetVerticalOrigin(ushort glyphId) => Face.Data.GetVerticalOrigin(glyphId);

    /// <summary>
    /// Sends a glyph's outline to <paramref name="sink"/>. TrueType outlines are lines and quadratic curves, PostScript
    /// ones lines and cubic curves; nothing is sent for a glyph that is damaged.
    /// </summary>
    /// <param name="glyphId">The glyph.</param>
    /// <param name="sink">Receives the outline.</param>
    /// <param name="cancellationToken">Stops the outlining.</param>
    /// <returns>
    /// The box around every point sent, control points included, so it may be larger than the curves; null when the
    /// glyph has no outline, such as a space, or the font does not hold it.
    /// </returns>
    /// <exception cref="MalformedFileException">The glyph is damaged. The font's other glyphs may still be sound.</exception>
    /// <exception cref="ImageLimitExceededException">The glyph passes one of the limits the font was loaded with.</exception>
    /// <exception cref="UnsupportedFormatException">The face has CFF2 outlines, which are not read yet.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public FontBounds? GetOutline(ushort glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sink);
        cancellationToken.ThrowIfCancellationRequested();
        return Face.Data.SendOutline(glyphId, sink, cancellationToken);
    }
}
