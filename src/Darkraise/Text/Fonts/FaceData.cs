using Darkraise.Text.Fonts.Color;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts;

// What a face answers from: the tables of an sfnt font, or a font program that stands alone.
internal abstract class FaceData : InstanceData
{
    public abstract FontFormat Format { get; }

    public abstract int UnitsPerEm { get; }

    public abstract FontMatrix Matrix { get; }

    public abstract FontBounds Bounds { get; }

    public abstract int GlyphCount { get; }

    public abstract FontNames Names { get; }

    public abstract FontStyle Style { get; }

    public virtual CmapTable CharacterMaps => CmapTable.None;

    public ColrTable? ColorGlyphs { get; protected init; }

    public CpalTable? Palettes { get; protected init; }

    public virtual IReadOnlyList<FontAxis> Axes => [];

    public virtual IReadOnlyList<FontNamedInstance> NamedInstances => [];

    // The face itself when the settings leave it at its default.
    public virtual InstanceData At(ReadOnlySpan<FontVariation> settings) => this;

    public virtual bool TryGetTable(uint tag, out ReadOnlyMemory<byte> data)
    {
        data = default;
        return false;
    }

    public abstract string? GetGlyphName(int glyphId);
}
