namespace Darkraise.Text.Unicode;

/// <summary>
/// A run of a line in visual order (UAX #9, rule L2): code units <paramref name="Start"/> to
/// <paramref name="Start"/> + <paramref name="Length"/> of the paragraph, all at <paramref name="Level"/>. A
/// right-to-left run's code units are displayed in reverse order, and its mirrored characters with their mirrored
/// glyphs (rule L4, <see cref="BidiParagraph.TryGetMirror"/>).
/// </summary>
/// <param name="Start">The paragraph index of the run's first code unit in logical order.</param>
/// <param name="Length">The number of code units in the run.</param>
/// <param name="Level">The run's resolved embedding level after rule L1.</param>
public readonly record struct BidiRun(int Start, int Length, byte Level)
{
    /// <summary>Whether the level is odd, so the run is displayed right to left.</summary>
    public bool IsRightToLeft => (Level & 1) != 0;
}
