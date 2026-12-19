namespace Darkraise.Text.Unicode;

/// <summary>The base direction a bidi paragraph is resolved in (UAX #9, rules P2 and P3, or HL1).</summary>
public enum BidiDirection
{
    /// <summary>The direction of the paragraph's first strong character outside isolates; left to right without one.</summary>
    Auto,

    /// <summary>Paragraph embedding level 0.</summary>
    LeftToRight,

    /// <summary>Paragraph embedding level 1.</summary>
    RightToLeft,
}
