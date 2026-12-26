namespace Darkraise.Text.Shaping;

/// <summary>One run of glyphs of a <see cref="TextLine"/>, all of one font, size and embedding level.</summary>
public sealed class LineRun
{
    internal LineRun(GlyphRun run, byte level, float size, float x, float width)
    {
        Run = run;
        Level = level;
        Size = size;
        X = x;
        Width = width;
    }

    /// <summary>The glyphs, left to right; their positions are in font units.</summary>
    public GlyphRun Run { get; }

    /// <summary>The run's embedding level after UAX #9 rule L1: odd for right-to-left text.</summary>
    public byte Level { get; }

    /// <summary>The size of an em, in line units: a font unit is <c>Size / UnitsPerEm</c> line units.</summary>
    public float Size { get; }

    /// <summary>Where the run starts on the line, in line units from the line's left edge.</summary>
    public float X { get; }

    /// <summary>The run's advance, in line units.</summary>
    public float Width { get; }
}
