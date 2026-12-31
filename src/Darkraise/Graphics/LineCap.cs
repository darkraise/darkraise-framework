namespace Darkraise.Graphics;

/// <summary>How a stroke ends where its contour does.</summary>
public enum LineCap
{
    /// <summary>Straight, at the contour's end.</summary>
    Butt,

    /// <summary>A half circle around the end.</summary>
    Round,

    /// <summary>Straight, half the stroke's width past the end.</summary>
    Square,
}
