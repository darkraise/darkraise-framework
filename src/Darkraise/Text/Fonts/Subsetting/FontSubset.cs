namespace Darkraise.Text.Fonts.Subsetting;

/// <summary>What kind of file a <see cref="FontSubset"/> is.</summary>
public enum FontSubsetFormat
{
    /// <summary>A TrueType font file. PDF embeds it as <c>FontFile2</c> of a CIDFontType2 font.</summary>
    TrueType,

    /// <summary>
    /// A CID-keyed CFF font without a font file around it, whose glyph ids are its CIDs. PDF embeds it as <c>FontFile3</c> of
    /// the subtype CIDFontType0C.
    /// </summary>
    Cff,
}

/// <summary>A font that holds a few glyphs of another.</summary>
public sealed class FontSubset
{
    private readonly GlyphSet _glyphs;

    internal FontSubset(FontSubsetFormat format, byte[] data, GlyphSet glyphs)
    {
        Format = format;
        Data = data;
        _glyphs = glyphs;
    }

    /// <summary>What kind of file <see cref="Data"/> is.</summary>
    public FontSubsetFormat Format { get; }

    /// <summary>The font.</summary>
    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>The id each of the font's glyphs had, by its new id. The first is always 0.</summary>
    public IReadOnlyList<ushort> Glyphs => _glyphs.Glyphs;

    /// <summary>The new id of a glyph.</summary>
    /// <param name="glyphId">The id it had.</param>
    /// <param name="subsetId">The id it has here.</param>
    /// <returns>False when the subset does not hold it.</returns>
    public bool TryGetGlyph(ushort glyphId, out ushort subsetId) => _glyphs.TryGet(glyphId, out subsetId);
}
