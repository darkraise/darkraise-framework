namespace Darkraise.Graphics;

/// <summary>How a stroke turns a corner of its contour.</summary>
public enum LineJoin
{
    /// <summary>The edges run on to a point, or are cut like <see cref="Bevel"/> past the miter limit.</summary>
    Miter,

    /// <summary>The edges run on to a point, which is cut off at the miter limit.</summary>
    MiterClip,

    /// <summary>A circle around the corner.</summary>
    Round,

    /// <summary>A straight line from edge to edge.</summary>
    Bevel,
}
