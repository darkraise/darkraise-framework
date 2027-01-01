using Darkraise.Imaging;
using Darkraise.Text.Fonts.Cff;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Subsetting;

/// <summary>
/// Makes a small font of the glyphs a document uses, to be embedded in a PDF file. It holds outlines and widths and no
/// characters, so it is of no use as an installed font.
/// </summary>
public static class FontSubsetter
{
    /// <summary>Makes a font of some glyphs of another.</summary>
    /// <param name="font">The font. A variable one gives its outlines at the instance's place on the axes.</param>
    /// <param name="glyphs">
    /// The glyphs, which get the ids from 1 on in this order. Glyph 0 is added in front, and the parts of composite glyphs
    /// at the end.
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The subset.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The font does not hold a glyph.</exception>
    /// <exception cref="FileFormatException">
    /// A glyph is damaged or past a limit, or the font has no outlines at all.
    /// </exception>
    public static FontSubset Create(
        FontInstance font,
        ReadOnlySpan<ushort> glyphs,
        CancellationToken cancellationToken = default
    ) => Create(font, glyphs, composed: null, cancellationToken);

    /// <summary>
    /// Makes a font of some glyphs of another and of others that are composed of its own, which stand where
    /// <paramref name="composed"/> has one for the index of a glyph, whatever that is.
    /// </summary>
    internal static FontSubset Create(
        FontInstance font,
        ReadOnlySpan<ushort> glyphs,
        IReadOnlyDictionary<int, ComposedGlyph>? composed,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(font);
        int count = font.Face.GlyphCount;
        var set = new GlyphSet();
        set.Add(0);
        for (int i = 0; i < glyphs.Length; i++)
        {
            if (composed?.GetValueOrDefault(i) is { } made)
            {
                set.Add(made);
                continue;
            }

            ushort glyph = glyphs[i];
            if (glyph >= count)
                throw new ArgumentOutOfRangeException(nameof(glyphs), glyph, $"The font has {count} glyphs.");
            set.Add(glyph);
        }

        // Each glyph has a limit of its own; a small font may hold very many that come near it.
        var work = new MetricWork(FontLimits.Default.MaxDecompressedBytes, cancellationToken);
        switch (font.Face.Format)
        {
            case FontFormat.TrueType:
                byte[] file = TrueTypeSubsetter.Subset(font, set, work);
                return new FontSubset(FontSubsetFormat.TrueType, file, set);
            case FontFormat.NoOutlines:
                throw new UnsupportedFormatException("A font without outlines has no subset.");
            default:
                CffFont? cff = font.Face.Data is SfntFace sfnt ? sfnt.Cff : (font.Face.Data as CffFace)?.Font;
                byte[]? table = cff is { IsVersion2: false } ? CffSubsetter.Subset(font, cff, set, work) : null;
                table ??= CffSubsetter.FromOutlines(font, cff, set, work);
                return new FontSubset(FontSubsetFormat.Cff, table, set);
        }
    }
}
