namespace Darkraise.Graphics.Text;

/// <summary>What is done to a font's outlines when it has no bold or slanted face of its own.</summary>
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
}
