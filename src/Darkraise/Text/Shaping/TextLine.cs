namespace Darkraise.Text.Shaping;

/// <summary>One line of a <see cref="TextBlock"/>, its sizes in the units the line width was given in.</summary>
public sealed class TextLine
{
    internal TextLine(int start, int length, float width, float ascent, float descent, LineRun[] runs, bool emergency)
    {
        Start = start;
        Length = length;
        Width = width;
        Ascent = ascent;
        Descent = descent;
        Runs = Array.AsReadOnly(runs);
        EndsInEmergencyBreak = emergency;
    }

    /// <summary>The UTF-16 index of the line's first code unit in the block's text.</summary>
    public int Start { get; }

    /// <summary>The line's length in UTF-16 code units, the line or paragraph separator that ends it included.</summary>
    public int Length { get; }

    /// <summary>
    /// The advance of the line's glyphs without its trailing white space, which is what must fit the width asked for.
    /// </summary>
    public float Width { get; }

    /// <summary>The greatest ascender of the line's fonts at their sizes, above the baseline.</summary>
    public float Ascent { get; }

    /// <summary>The greatest descender of the line's fonts at their sizes, below the baseline, as a positive distance.</summary>
    public float Descent { get; }

    /// <summary>
    /// The runs in visual order, left to right after UAX #9 rules L1 and L2, each placed at its <see cref="LineRun.X"/>;
    /// the line or paragraph separator that ends the line has none.
    /// </summary>
    public IReadOnlyList<LineRun> Runs { get; }

    /// <summary>
    /// Whether no break opportunity fitted: the line ends between two grapheme clusters
    /// (<see cref="LineOverflow.BreakClusters"/>) or is wider than asked (<see cref="LineOverflow.Overflow"/>).
    /// </summary>
    public bool EndsInEmergencyBreak { get; }
}
