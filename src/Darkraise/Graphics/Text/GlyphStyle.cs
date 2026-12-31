namespace Darkraise.Graphics.Text;

/// <summary>How a font's glyphs are drawn: a bold or slanted look for a font without such a face, the
/// colours, and whether they are fitted to the pixels.</summary>
public sealed record GlyphStyle
{
    /// <summary>The outlines as they are.</summary>
    public static GlyphStyle Regular { get; } = new();

    /// <summary>How much thicker every stem becomes, in ems; a 24th looks bold. The advances stay as they are.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from 0 to 1.</exception>
    public double Embolden
    {
        get;
        init =>
            field = value is >= 0 and <= 1
                ? value
                : throw new ArgumentOutOfRangeException(nameof(value), value, "Stems are widened by 0 to 1 em.");
    }

    /// <summary>How far to the right a point one em above the baseline moves, in ems; 0.2 looks slanted.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not from -4 to 4.</exception>
    public double Slant
    {
        get;
        init =>
            field = value is >= -4 and <= 4
                ? value
                : throw new ArgumentOutOfRangeException(nameof(value), value, "Glyphs are slanted by -4 to 4.");
    }

    /// <summary>Which of a colour font's palettes its glyphs take, from 0; a font without that many takes its first.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int Palette
    {
        get;
        init =>
            field = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "Palettes count from 0.");
    }

    /// <summary>
    /// Whether outlines are fitted to the canvas's pixels by the font's own hinting programs, which makes small text crisper;
    /// see <see cref="Darkraise.Text.Fonts.HintedFont"/>. Baselines then lie on whole pixels and advances stay as they are. It
    /// serves upright text on a canvas scaled the same both ways, and is left out for other text, for <see cref="Embolden"/>
    /// and <see cref="Slant"/>, and for a font without TrueType outlines, or for a glyph
    /// whose programs are damaged or take too long. A font that knows whole sizes alone is drawn as tall as the nearest one.
    /// </summary>
    public bool Hint { get; init; }
}
