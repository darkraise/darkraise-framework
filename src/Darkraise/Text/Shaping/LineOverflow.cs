namespace Darkraise.Text.Shaping;

/// <summary>What <see cref="TextBlock.BreakLines"/> does with a segment between two break opportunities that is wider than a line.</summary>
public enum LineOverflow
{
    /// <summary>Cuts it between grapheme clusters, putting as many on a line as fit and at least one.</summary>
    BreakClusters,

    /// <summary>Keeps it whole on a line wider than asked.</summary>
    Overflow,
}
