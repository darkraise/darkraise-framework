using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

/// <summary>
/// Fonts in the order text falls back through them: each extended grapheme cluster takes the first font that maps all
/// of it, else the first that maps its base, else the first font, whose <c>.notdef</c> glyph shows it. Default-ignorable
/// characters, such as zero width joiners and variation selectors, need not be mapped. A cluster with the emoji
/// presentation selector (U+FE0F) prefers a font with colour glyphs (<c>COLR</c>, <c>CBDT</c>, <c>sbix</c> or
/// <c>SVG </c>), one with the text presentation selector (U+FE0E) a font without. An instance is immutable and may be
/// shared between threads.
/// </summary>
public sealed class FontFallback
{
    private const int TextPresentation = 0xFE0E;
    private const int EmojiPresentation = 0xFE0F;

    private readonly ShapingFont[] _fonts;
    private readonly bool[] _colour;

    /// <summary>Creates a fallback list.</summary>
    /// <param name="fonts">The fonts, first tried first; at least one.</param>
    /// <exception cref="ArgumentNullException"><paramref name="fonts"/> or one of its fonts is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="fonts"/> is empty.</exception>
    public FontFallback(IReadOnlyList<ShapingFont> fonts)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        if (fonts.Count == 0)
        {
            throw new ArgumentException("A fallback list needs at least one font.", nameof(fonts));
        }

        _fonts = [.. fonts];
        _colour = new bool[_fonts.Length];
        for (int i = 0; i < _fonts.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(_fonts[i], nameof(fonts));
            _colour[i] = HasColourGlyphs(_fonts[i]);
        }

        Fonts = Array.AsReadOnly(_fonts);
    }

    /// <summary>The fonts, first tried first.</summary>
    public IReadOnlyList<ShapingFont> Fonts { get; }

    /// <summary>The font one extended grapheme cluster takes.</summary>
    /// <param name="cluster">The cluster, as <see cref="Graphemes"/> gives it.</param>
    /// <returns>
    /// The index of the font in <see cref="Fonts"/>, or -1 when the cluster is empty or holds only default-ignorable
    /// characters, which keep the font of the text around them.
    /// </returns>
    public int SelectFont(ReadOnlySpan<char> cluster)
    {
        int baseCharacter = -1;
        bool emoji = false;
        bool text = false;
        for (int i = 0; i < cluster.Length; )
        {
            int codePoint = Utf16.Read(cluster, i, out int width);
            i += width;
            emoji |= codePoint == EmojiPresentation;
            text |= codePoint == TextPresentation;
            if (baseCharacter < 0 && !UnicodeFunctions.IsDefaultIgnorable(codePoint))
            {
                baseCharacter = codePoint;
            }
        }

        if (baseCharacter < 0)
        {
            return -1;
        }

        // Neither selector, or both, leaves no preference.
        bool? wantColour = emoji == text ? null : emoji;
        return (wantColour is null ? null : Find(cluster, wantColour, wholeCluster: true))
            ?? Find(cluster, null, wholeCluster: true)
            ?? (wantColour is null ? null : Find(cluster, wantColour, wholeCluster: false, baseCharacter))
            ?? Find(cluster, null, wholeCluster: false, baseCharacter)
            ?? 0;
    }

    private int? Find(ReadOnlySpan<char> cluster, bool? wantColour, bool wholeCluster, int baseCharacter = 0)
    {
        for (int f = 0; f < _fonts.Length; f++)
        {
            if (wantColour is { } wanted && _colour[f] != wanted)
            {
                continue;
            }

            if (wholeCluster ? MapsAll(_fonts[f], cluster) : _fonts[f].HasGlyph(baseCharacter))
            {
                return f;
            }
        }

        return null;
    }

    private static bool MapsAll(ShapingFont font, ReadOnlySpan<char> cluster)
    {
        for (int i = 0; i < cluster.Length; )
        {
            int codePoint = Utf16.Read(cluster, i, out int width);
            i += width;
            if (!UnicodeFunctions.IsDefaultIgnorable(codePoint) && !font.HasGlyph(codePoint))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasColourGlyphs(ShapingFont font)
    {
        foreach (string tag in (ReadOnlySpan<string>)["COLR", "CBDT", "sbix", "SVG "])
        {
            if (font.Face.TryGetTable(tag, out _))
            {
                return true;
            }
        }

        return false;
    }
}
