using Darkraise.Imaging;

namespace Darkraise.Text.Fonts;

/// <summary>
/// A face at one location of its variation axes, whose metrics and outlines can be asked for, all in font units. Safe to
/// use from several threads at once. A glyph id the font does not hold has no advance and no bearing: it answers 0, or null
/// where the member can.
/// </summary>
public sealed class FontInstance
{
    private readonly InstanceData _data;

    internal FontInstance(FontFace face, InstanceData data)
    {
        Face = face;
        _data = data;
    }

    /// <summary>The face.</summary>
    public FontFace Face { get; }

    // The normalized coordinates, from -1 to 1 on each axis; empty for a face that does not vary.
    internal ReadOnlySpan<float> Location => _data.Location.Span;

    /// <summary>The line metrics.</summary>
    public FontMetrics Metrics => _data.Metrics;

    /// <summary>The distance to the next glyph's origin in horizontal text.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The advance.</returns>
    /// <exception cref="MalformedFileException">
    /// The glyph is damaged, away from the default of a variable font without an <c>HVAR</c> table.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// The glyph passes one of the limits the font was loaded with, away from the default of a variable font without an
    /// <c>HVAR</c> table.
    /// </exception>
    public float GetAdvanceWidth(ushort glyphId) => _data.GetAdvanceWidth(glyphId);

    /// <summary>
    /// The distance from the glyph's origin to the left edge of its outline, as the font states it. A CFF font that stands
    /// alone states none, and few variable fonts do away from their default, so the glyph is then outlined to find the edge,
    /// control points included.
    /// </summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The side bearing.</returns>
    /// <exception cref="MalformedFileException">The glyph has to be outlined and is damaged.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The glyph has to be outlined and passes one of the limits the font was loaded with.
    /// </exception>
    public float GetLeftSideBearing(ushort glyphId) => _data.GetLeftSideBearing(glyphId);

    /// <summary>The distance to the next glyph's origin in vertical text.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The advance, or null when the font has no vertical metrics.</returns>
    /// <exception cref="MalformedFileException">
    /// The glyph is damaged, away from the default of a variable font without a <c>VVAR</c> table.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// The glyph passes one of the limits the font was loaded with, away from the default of a variable font without a
    /// <c>VVAR</c> table.
    /// </exception>
    public float? GetAdvanceHeight(ushort glyphId) => _data.GetAdvanceHeight(glyphId);

    /// <summary>The distance from the glyph's vertical origin down to the top edge of its outline.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The side bearing, or null when the font has no vertical metrics.</returns>
    /// <exception cref="MalformedFileException">The glyph has to be outlined and is damaged.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The glyph has to be outlined and passes one of the limits the font was loaded with.
    /// </exception>
    public float? GetTopSideBearing(ushort glyphId) => _data.GetTopSideBearing(glyphId);

    /// <summary>
    /// The y coordinate of the glyph's origin in vertical text, from the <c>VORG</c> table, or without one from the
    /// vertical metrics and the glyph's top edge: the one a TrueType glyph declares, or the highest point of a PostScript
    /// outline, control points included.
    /// </summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The origin, or null when the font has neither.</returns>
    /// <exception cref="MalformedFileException">The glyph is damaged, in a font without a <c>VORG</c> table.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The glyph passes one of the limits the font was loaded with, in a font without a <c>VORG</c> table.
    /// </exception>
    public float? GetVerticalOrigin(ushort glyphId) => _data.GetVerticalOrigin(glyphId);

    // Shaping's metric reads (shaping plan D11): each charges `work` a unit and the outline work it needs, and throws
    // ImageLimitExceededException, MalformedFileException naming the glyph, or OperationCanceledException.
    internal float GetAdvanceWidth(ushort glyphId, MetricWork work)
    {
        work.Charge(1);
        return _data.GetAdvanceWidth(glyphId, work);
    }

    internal float? GetAdvanceHeight(ushort glyphId, MetricWork work)
    {
        work.Charge(1);
        return _data.GetAdvanceHeight(glyphId, work);
    }

    internal float? GetDeclaredVerticalOrigin(ushort glyphId, MetricWork work)
    {
        work.Charge(1);
        return _data.GetDeclaredVerticalOrigin(glyphId);
    }

    internal float? GetPhantomTop(ushort glyphId, MetricWork work)
    {
        work.Charge(1);
        return _data.GetPhantomTop(glyphId, work);
    }

    internal bool TryGetExtentBox(ushort glyphId, MetricWork work, out FontBounds box)
    {
        work.Charge(1);
        return _data.TryGetExtentBox(glyphId, work, out box);
    }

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
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public FontBounds? GetOutline(ushort glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sink);
        cancellationToken.ThrowIfCancellationRequested();
        return _data.SendOutline(glyphId, sink, cancellationToken);
    }

    internal FontBounds? GetOutline(ushort glyphId, IGlyphOutlineSink sink, MetricWork work)
    {
        work.Charge(1);
        return _data.SendOutline(glyphId, sink, work.CancellationToken, work);
    }

    /// <summary>
    /// Makes the font's glyphs ready for one size with its own hinting programs. PostScript outlines are not hinted.
    /// </summary>
    /// <param name="size">How many pixels an em takes, <see cref="HintedFont.MinSize"/> to <see cref="HintedFont.MaxSize"/>, in steps of a 64th.
    /// Many fonts ask for a whole number, which <see cref="HintedFont.Size"/> then tells.</param>
    /// <param name="cancellationToken">Stops the font's programs.</param>
    /// <returns>
    /// The hinted font, or null when there is nothing to hint its glyphs by at this size: it has no TrueType outlines, its
    /// programs are damaged, or they ask for the glyphs to be left as they are. The plain outlines then serve.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is out of range.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The font's programs take more steps than a glyph may with the limits the font was loaded with.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public HintedFont? Hint(double size, CancellationToken cancellationToken = default)
    {
        if (!(size is >= HintedFont.MinSize and <= HintedFont.MaxSize))
        {
            throw new ArgumentOutOfRangeException(
                nameof(size),
                size,
                $"Glyphs are hinted for {HintedFont.MinSize} to {HintedFont.MaxSize} pixels an em."
            );
        }

        cancellationToken.ThrowIfCancellationRequested();
        return _data.Hint((int)Math.Round(size * 64), cancellationToken) is { } glyphs ? new HintedFont(this, glyphs) : null;
    }
}
