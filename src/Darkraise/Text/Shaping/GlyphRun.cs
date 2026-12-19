using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping;

/// <summary>The glyphs of a shaped run of text, in visual order for horizontal text.</summary>
public sealed class GlyphRun
{
    internal GlyphRun(
        ShapingFont font,
        ShapingDirection direction,
        UnicodeScript script,
        int start,
        int length,
        ShapedGlyph[] glyphs
    )
    {
        Font = font;
        Direction = direction;
        Script = script;
        Start = start;
        Length = length;
        Glyphs = glyphs;
    }

    /// <summary>The font the run was shaped with.</summary>
    public ShapingFont Font { get; }

    /// <summary>The direction it was shaped in, given or taken from the script.</summary>
    public ShapingDirection Direction { get; }

    /// <summary>The script it was shaped as, given or found in the text; <see cref="UnicodeScript.None"/> for none.</summary>
    public UnicodeScript Script { get; }

    /// <summary>The UTF-16 index of the run in the text given to the shaper.</summary>
    public int Start { get; }

    /// <summary>The run's length in UTF-16 code units.</summary>
    public int Length { get; }

    /// <summary>
    /// The glyphs: left to right for horizontal text, whatever its direction, and in the order of the text for vertical
    /// text.
    /// </summary>
    public ReadOnlyMemory<ShapedGlyph> Glyphs { get; }
}
