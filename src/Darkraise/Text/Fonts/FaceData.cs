using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts;

// What a face answers from: the tables of an sfnt font, or a font program that stands alone. A glyph id past the last
// glyph answers 0, null or nothing sent.
internal abstract class FaceData
{
    public abstract FontFormat Format { get; }

    public abstract int UnitsPerEm { get; }

    public abstract FontMatrix Matrix { get; }

    public abstract FontBounds Bounds { get; }

    public abstract int GlyphCount { get; }

    public abstract FontNames Names { get; }

    public abstract FontStyle Style { get; }

    public abstract FontMetrics Metrics { get; }

    public virtual CmapTable CharacterMaps => CmapTable.None;

    public virtual bool TryGetTable(uint tag, out ReadOnlyMemory<byte> data)
    {
        data = default;
        return false;
    }

    public abstract string? GetGlyphName(int glyphId);

    public abstract float GetAdvanceWidth(int glyphId);

    public abstract float GetLeftSideBearing(int glyphId);

    public virtual float? GetAdvanceHeight(int glyphId) => null;

    public virtual float? GetTopSideBearing(int glyphId) => null;

    public virtual float? GetVerticalOrigin(int glyphId) => null;

    public abstract FontBounds? SendOutline(int glyphId, IGlyphOutlineSink sink, CancellationToken cancellationToken);
}
