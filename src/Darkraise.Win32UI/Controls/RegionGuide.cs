namespace Darkraise.Win32UI.Controls;

using Darkraise.Imaging.Primitives;

/// <summary>
/// Marks drawn over a region of an <see cref="ImageInspector"/>'s image: a pivot and nine-slice border lines, all in the
/// image's pixels.
/// </summary>
public readonly record struct RegionGuide(RectI Bounds)
{
    /// <summary>The pivot, in the image's pixels; none when null.</summary>
    public PointD? Pivot { get; init; }

    /// <summary>The border line's distance inside the left edge of <see cref="Bounds"/>; none when 0.</summary>
    public double BorderLeft { get; init; }

    /// <summary>The border line's distance inside the top edge of <see cref="Bounds"/>; none when 0.</summary>
    public double BorderTop { get; init; }

    /// <summary>The border line's distance inside the right edge of <see cref="Bounds"/>; none when 0.</summary>
    public double BorderRight { get; init; }

    /// <summary>The border line's distance inside the bottom edge of <see cref="Bounds"/>; none when 0.</summary>
    public double BorderBottom { get; init; }
}
