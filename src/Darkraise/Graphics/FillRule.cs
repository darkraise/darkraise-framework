namespace Darkraise.Graphics;

/// <summary>Which points a path encloses.</summary>
public enum FillRule
{
    /// <summary>A point is inside when the contours wind around it a number of times other than zero.</summary>
    NonZero,

    /// <summary>A point is inside when a ray from it crosses the contours an odd number of times.</summary>
    EvenOdd,
}
