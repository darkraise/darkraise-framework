using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Syntax;

/// <summary>A <c>preserveAspectRatio</c>.</summary>
/// <param name="IsStretched">Whether it is <c>none</c>: each axis has a scale of its own.</param>
/// <param name="AlignX">The share of the free width that lies left of the picture.</param>
/// <param name="AlignY">The share of the free height that lies above it.</param>
/// <param name="Slice">Whether the picture covers the area instead of fitting into it.</param>
internal readonly record struct SvgAspect(bool IsStretched, double AlignX, double AlignY, bool Slice)
{
    internal static readonly SvgAspect Default = new(false, 0.5, 0.5, false);

    internal static SvgAspect? Parse(string text)
    {
        var reader = new SvgReader(text);
        reader.SkipSpaces();
        if (reader.TryTake("defer") && !reader.TryTake(' '))
            return null;
        reader.SkipSpaces();
        (bool stretched, double x, double y) = reader.TakeName() switch
        {
            "none" => (true, 0, 0),
            "xMinYMin" => (false, 0, 0),
            "xMidYMin" => (false, 0.5, 0),
            "xMaxYMin" => (false, 1, 0),
            "xMinYMid" => (false, 0, 0.5),
            "xMidYMid" => (false, 0.5, 0.5),
            "xMaxYMid" => (false, 1, 0.5),
            "xMinYMax" => (false, 0, 1),
            "xMidYMax" => (false, 0.5, 1),
            "xMaxYMax" => (false, 1, 1),
            _ => (false, double.NaN, 0),
        };
        if (double.IsNaN(x))
            return null;
        reader.SkipSpaces();
        return reader.TakeName() switch
        {
            "" or "meet" => new SvgAspect(stretched, x, y, false),
            "slice" => new SvgAspect(stretched, x, y, true),
            _ => null,
        };
    }
}

/// <summary>A <c>viewBox</c> and how it is fitted into an area.</summary>
internal readonly record struct SvgViewBox(RectD Area, SvgAspect Aspect)
{
    internal static RectD? ParseArea(string text)
    {
        var reader = new SvgReader(text);
        return
            reader.TryReadListNumber(out double x)
            && reader.TryReadListNumber(out double y)
            && reader.TryReadListNumber(out double width)
            && reader.TryReadListNumber(out double height)
            && width > 0
            && height > 0
            ? new RectD(x, y, width, height)
            : null;
    }

    /// <summary>The matrix that puts the box into an area at the origin.</summary>
    internal Matrix3x2D FitInto(double width, double height)
    {
        double x = width / Area.Width,
            y = height / Area.Height;
        if (!Aspect.IsStretched)
            x = y = Aspect.Slice ? Math.Max(x, y) : Math.Min(x, y);
        double left = (width - (Area.Width * x)) * Aspect.AlignX,
            top = (height - (Area.Height * y)) * Aspect.AlignY;
        return new Matrix3x2D(x, 0, 0, y, left - (Area.X * x), top - (Area.Y * y));
    }
}
