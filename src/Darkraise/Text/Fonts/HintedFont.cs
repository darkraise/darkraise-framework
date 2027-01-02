using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.TrueType.Hinting;

namespace Darkraise.Text.Fonts;

/// <summary>
/// A TrueType font whose glyphs its own hinting programs have fitted to the pixels of one size, which makes small text
/// crisper. A glyph is moved up and down only and keeps its width, as in FreeType and DirectWrite, unless its font was made
/// to be moved across as well. One thread uses it at a time.
/// </summary>
public sealed class HintedFont
{
    private readonly HintedGlyphs _glyphs;

    internal HintedFont(FontInstance font, HintedGlyphs glyphs)
    {
        Font = font;
        Size = glyphs.Size / 64.0;
        _glyphs = glyphs;
    }

    /// <summary>The smallest size glyphs are hinted for, in pixels for each em.</summary>
    public const double MinSize = 0.5;

    /// <summary>The largest size glyphs are hinted for, in pixels for each em.</summary>
    public const double MaxSize = 2048;

    /// <summary>The font.</summary>
    public FontInstance Font { get; }

    /// <summary>
    /// How many pixels an em takes: the size asked for in steps of a 64th, or the nearest whole one for a font that asks for
    /// whole sizes, as many hinted fonts do.
    /// </summary>
    public double Size { get; }

    /// <summary>
    /// Sends a glyph's hinted outline to <paramref name="sink"/>, in pixels with y pointing up, its origin at 0. It is to be
    /// drawn with its baseline on the edge between two rows of pixels, and may start anywhere across.
    /// </summary>
    /// <param name="glyphId">The glyph.</param>
    /// <param name="sink">Receives the outline; nothing is sent for a glyph that is damaged.</param>
    /// <param name="cancellationToken">Stops the outlining.</param>
    /// <returns>
    /// The box around every point sent, control points included; null when the glyph has no outline, such as a space, or the
    /// font does not hold it.
    /// </returns>
    /// <exception cref="MalformedFileException">The glyph is damaged. The font's other glyphs may still be sound.</exception>
    /// <exception cref="LimitExceededException">
    /// The glyph, its program included, passes one of the limits the font was loaded with.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public FontBounds? GetOutline(ushort glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sink);
        cancellationToken.ThrowIfCancellationRequested();
        var bounded = new BoundingSink(sink);
        Load(glyphId, cancellationToken).Send(bounded);
        return bounded.Bounds;
    }

    /// <summary>
    /// The distance to the next glyph's origin, in pixels. It is the font's own advance at <see cref="Size"/>, except for a font that
    /// moves its glyphs across, whose advances are most often whole pixels.
    /// </summary>
    /// <param name="glyphId">The glyph.</param>
    /// <param name="cancellationToken">Stops the hinting.</param>
    /// <returns>The advance; 0 for a glyph the font does not hold.</returns>
    /// <exception cref="MalformedFileException">The glyph is damaged. The font's other glyphs may still be sound.</exception>
    /// <exception cref="LimitExceededException">
    /// The glyph, its program included, passes one of the limits the font was loaded with.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled.</exception>
    public float GetAdvanceWidth(ushort glyphId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Load(glyphId, cancellationToken).Advance;
    }

    internal HintedGlyph Load(ushort glyphId, CancellationToken cancellationToken) => _glyphs.Load(glyphId, cancellationToken);
}
