using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts;

/// <summary>One face of a loaded font. It never changes, so several threads may use it at once.</summary>
public sealed class FontFace
{
    internal FontFace(FaceData data, IReadOnlyList<FontWarning> warnings)
    {
        Data = data;
        Warnings = warnings;
        DefaultInstance = new FontInstance(this, data);
    }

    internal FaceData Data { get; }

    // False for an sfnt without hhea or hmtx, whose advances read as 0.
    internal bool HasHorizontalMetrics => Data is not SfntFace sfnt || sfnt.HasHorizontalMetrics;

    // Whether the font says how high its glyphs are; else upright text takes the height of a line for each.
    internal bool HasVerticalMetrics => Data is SfntFace { HasVerticalMetrics: true };

    // The tables, for a face that has some.
    internal SfntFace Sfnt => (SfntFace)Data;

    /// <summary>The outline format.</summary>
    public FontFormat Format => Data.Format;

    /// <summary>How many font units make one em.</summary>
    public int UnitsPerEm => Data.UnitsPerEm;

    /// <summary>The transform from font units to text space.</summary>
    public FontMatrix FontMatrix => Data.Matrix;

    /// <summary>The box the font declares around all its glyphs.</summary>
    public FontBounds Bounds => Data.Bounds;

    /// <summary>How many glyphs the face holds; glyph ids run from 0 to one less.</summary>
    public int GlyphCount => Data.GlyphCount;

    /// <summary>The names.</summary>
    public FontNames Names => Data.Names;

    /// <summary>The style.</summary>
    public FontStyle Style => Data.Style;

    /// <summary>
    /// The map to look Unicode code points up in, the one with the largest repertoire, or null when the font has no
    /// Unicode map. A Type1 font's is made from its glyph names. A symbol font has none: its codes are in the map of
    /// <see cref="CharacterMaps"/> for platform 3, encoding 0.
    /// </summary>
    public CharacterMap? CharacterMap => Data.CharacterMaps.Best;

    /// <summary>Every character map that can be read, in the font's order.</summary>
    public IReadOnlyList<CharacterMap> CharacterMaps => Data.CharacterMaps.Maps;

    /// <summary>The axes the face varies along; empty for a font that does not vary.</summary>
    public IReadOnlyList<FontAxis> Axes => Data.Axes;

    /// <summary>The locations the font names, such as Light or Condensed Bold.</summary>
    public IReadOnlyList<FontNamedInstance> NamedInstances => Data.NamedInstances;

    /// <summary>The damaged tables loading left out or read only in part.</summary>
    public IReadOnlyList<FontWarning> Warnings { get; }

    /// <summary>The face as it is designed, at the default of every variation axis.</summary>
    public FontInstance DefaultInstance { get; }

    /// <summary>
    /// The face at a location, such as weight 650. An axis that is not set stays at its default.
    /// </summary>
    /// <param name="settings">
    /// The values, each brought into its axis's range. Of two for one axis the last counts, and one for an axis the face
    /// does not have changes nothing. A named instance is created with <c>[.. named.Variations]</c>.
    /// </param>
    /// <returns>The instance: <see cref="DefaultInstance"/> when nothing differs from the default.</returns>
    /// <exception cref="ArgumentException">A value is not a number.</exception>
    public FontInstance CreateInstance(params ReadOnlySpan<FontVariation> settings)
    {
        foreach (FontVariation setting in settings)
        {
            if (float.IsNaN(setting.Value))
            {
                throw new ArgumentException($"The value of the axis {setting.Tag} is not a number.", nameof(settings));
            }
        }

        InstanceData data = Data.At(settings);
        return ReferenceEquals(data, Data) ? DefaultInstance : new FontInstance(this, data);
    }

    /// <summary>
    /// The PostScript name the font gives a glyph, such as <c>Aacute</c>. A CID-keyed font numbers its glyphs instead.
    /// </summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The name, or null when the font names no glyphs or not this one.</returns>
    public string? GetGlyphName(ushort glyphId) => Data.GetGlyphName(glyphId);

    /// <summary>The bytes of a table, for the tables this module does not interpret.</summary>
    /// <param name="tag">The four-character tag, trailing spaces included, such as <c>GSUB</c> or <c>cvt </c>.</param>
    /// <param name="table">Receives the table's bytes.</param>
    /// <returns>False when the face has no such table.</returns>
    /// <exception cref="ArgumentException"><paramref name="tag"/> is not four characters long.</exception>
    public bool TryGetTable(string tag, out ReadOnlyMemory<byte> table)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (tag.Length != 4)
        {
            throw new ArgumentException($"A table tag has four characters, not {tag.Length}.", nameof(tag));
        }

        table = default;
        return SfntTag.TryParse(tag, out uint value) && Data.TryGetTable(value, out table);
    }
}
