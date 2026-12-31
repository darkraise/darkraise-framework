using Darkraise.Text.Fonts.TrueType.Hinting;

namespace Darkraise.Text.Fonts;

// What an instance answers from: the face itself at its default, or the face at another location. A glyph id past the
// last glyph answers 0, null or nothing sent.
internal abstract class InstanceData
{
    // The normalized coordinates, one per axis; empty for a face that does not vary.
    public virtual ReadOnlyMemory<float> Location => default;

    public abstract FontMetrics Metrics { get; }

    public abstract float GetAdvanceWidth(int glyphId);

    public abstract float GetLeftSideBearing(int glyphId);

    public virtual float? GetAdvanceHeight(int glyphId) => null;

    public virtual float? GetTopSideBearing(int glyphId) => null;

    public virtual float? GetVerticalOrigin(int glyphId) => null;

    public abstract FontBounds? SendOutline(
        int glyphId,
        IGlyphOutlineSink sink,
        CancellationToken cancellationToken,
        MetricWork? work = null
    );

    // Shaping's metric reads (shaping plan D11), each charged to `work`, the outline work a read needs included. A face
    // whose metrics never outline a glyph keeps the plain reads.
    public virtual float GetAdvanceWidth(int glyphId, MetricWork work) => GetAdvanceWidth(glyphId);

    public virtual float? GetAdvanceHeight(int glyphId, MetricWork work) => GetAdvanceHeight(glyphId);

    // The VORG origin, varied by VVAR; null without VORG.
    public virtual float? GetDeclaredVerticalOrigin(int glyphId) => null;

    // The top phantom point of a TrueType glyph in a face with vertical metrics (vmtx's side bearing above the glyph's
    // declared top, varied by gvar); null for a face without vmtx or TrueType outlines, 0 past the last glyph.
    public virtual float? GetPhantomTop(int glyphId, MetricWork work) => null;

    // The box HarfBuzz takes a glyph's extents from: a TrueType glyph's declared box with its left edge at the side
    // bearing hmtx states, or away from the default the box of its varied points, and a PostScript glyph's control
    // points. Empty for a glyph without an outline; false past the last glyph and for a face without outlines.
    public virtual bool TryGetExtentBox(int glyphId, MetricWork work, out FontBounds box)
    {
        box = default;
        return false;
    }

    // The glyphs hinted for an em of `size` 64ths of a pixel; null when the font has nothing to hint them by.
    public virtual HintedGlyphs? Hint(int size, CancellationToken cancellationToken) => null;
}
