using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts;

/// <summary>One face of a loaded font. It never changes, so several threads may use it at once.</summary>
public sealed class FontFace
{
    internal FontFace(SfntFace sfnt, IReadOnlyList<FontWarning> warnings)
    {
        Sfnt = sfnt;
        Style = sfnt.Description.Style;
        Warnings = warnings;
        DefaultInstance = new FontInstance(this);
    }

    internal SfntFace Sfnt { get; }

    /// <summary>The outline format.</summary>
    public FontFormat Format => Sfnt.Description.Format;

    /// <summary>How many font units make one em.</summary>
    public int UnitsPerEm => Sfnt.Description.Head.UnitsPerEm;

    /// <summary>The transform from font units to text space.</summary>
    public FontMatrix FontMatrix => new(1.0 / UnitsPerEm, 0, 0, 1.0 / UnitsPerEm, 0, 0);

    /// <summary>The box the font declares around all its glyphs.</summary>
    public FontBounds Bounds => Sfnt.Description.Head.Bounds;

    /// <summary>How many glyphs the face holds; glyph ids run from 0 to one less.</summary>
    public int GlyphCount => Sfnt.GlyphCount;

    /// <summary>The names.</summary>
    public FontNames Names => Sfnt.Description.Names;

    /// <summary>The style.</summary>
    public FontStyle Style { get; }

    /// <summary>
    /// The map to look Unicode code points up in, the one with the largest repertoire, or null when the font has no
    /// Unicode map. A symbol font has none: its codes are in the map of <see cref="CharacterMaps"/> for platform 3,
    /// encoding 0.
    /// </summary>
    public CharacterMap? CharacterMap => Sfnt.CharacterMaps.Best;

    /// <summary>Every character map that can be read, in the font's order.</summary>
    public IReadOnlyList<CharacterMap> CharacterMaps => Sfnt.CharacterMaps.Maps;

    /// <summary>The damaged tables loading left out or read only in part.</summary>
    public IReadOnlyList<FontWarning> Warnings { get; }

    /// <summary>The face as it is designed, at the default of every variation axis.</summary>
    public FontInstance DefaultInstance { get; }

    /// <summary>The PostScript name the font gives a glyph, such as <c>Aacute</c>.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <returns>The name, or null when the font names no glyphs or not this one.</returns>
    public string? GetGlyphName(ushort glyphId) => Sfnt.GetGlyphName(glyphId);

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
        return SfntTag.TryParse(tag, out uint value) && Sfnt.TryGetTable(value, out table);
    }
}
