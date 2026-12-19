namespace Darkraise.Layout.Painting;

/// <summary>The shape of a gradient.</summary>
public enum GradientKind
{
    /// <summary>Colours change along a line.</summary>
    Linear,

    /// <summary>Colours change outward from a centre along ellipses.</summary>
    Radial,

    /// <summary>Colours change around a centre.</summary>
    Conic,
}

/// <summary>A colour at an offset along a gradient.</summary>
/// <param name="Offset">
/// The offset as a fraction of the gradient's length: the line from start to end for a linear gradient, the ray from the
/// centre to the ending ellipse for a radial one, a full turn for a conic one. It may lie outside 0 to 1.
/// </param>
/// <param name="Color">The colour.</param>
public readonly record struct GradientStop(float Offset, DisplayColor Color);

/// <summary>
/// A gradient resolved for one image size (<see cref="Width"/> by <see cref="Height"/> CSS pixels): its geometry in the
/// image's coordinates and its stops in increasing offset order, with colour hints already expanded into stops. Colours
/// are interpolated in premultiplied sRGB, as CSS does for colours in the legacy syntaxes.
/// </summary>
public sealed class DisplayGradient
{
    private readonly GradientStop[] _stops;

    // The colour of a repeating gradient whose stops share one offset: their average (CSS Images 3 §3.5.3).
    private readonly DisplayColor? _flat;

    internal DisplayGradient(GradientKind kind, bool repeating, GradientStop[] stops, float width, float height)
    {
        _stops = stops;
        _flat = repeating && stops[^1].Offset <= stops[0].Offset ? Average() : null;
        Kind = kind;
        IsRepeating = repeating;
        Width = width;
        Height = height;
    }

    /// <summary>The gradient's shape.</summary>
    public GradientKind Kind { get; }

    /// <summary>Whether the stops repeat beyond the first and last one (<c>repeating-*-gradient</c>).</summary>
    public bool IsRepeating { get; }

    /// <summary>The stops, at least two, in increasing (or equal) offset order.</summary>
    public IReadOnlyList<GradientStop> Stops => _stops;

    /// <summary>The image's width.</summary>
    public float Width { get; }

    /// <summary>The image's height.</summary>
    public float Height { get; }

    /// <summary>A linear gradient's start point (offset 0) on the x axis.</summary>
    public float StartX { get; init; }

    /// <summary>A linear gradient's start point on the y axis.</summary>
    public float StartY { get; init; }

    /// <summary>A linear gradient's end point (offset 1) on the x axis.</summary>
    public float EndX { get; init; }

    /// <summary>A linear gradient's end point on the y axis.</summary>
    public float EndY { get; init; }

    /// <summary>A radial or conic gradient's centre on the x axis.</summary>
    public float CenterX { get; init; }

    /// <summary>A radial or conic gradient's centre on the y axis.</summary>
    public float CenterY { get; init; }

    /// <summary>A radial gradient's horizontal radius at offset 1.</summary>
    public float RadiusX { get; init; }

    /// <summary>A radial gradient's vertical radius at offset 1.</summary>
    public float RadiusY { get; init; }

    /// <summary>A conic gradient's starting angle in degrees, clockwise from straight up.</summary>
    public float StartAngle { get; init; }

    // The offset of a point of the image, before repetition or clamping.
    internal float OffsetAt(float x, float y)
    {
        switch (Kind)
        {
            case GradientKind.Linear:
                float dx = EndX - StartX;
                float dy = EndY - StartY;
                float length = dx * dx + dy * dy;
                return length <= 0 ? 0 : ((x - StartX) * dx + (y - StartY) * dy) / length;
            case GradientKind.Radial:
                if (RadiusX <= 0 || RadiusY <= 0)
                    return float.PositiveInfinity;
                float rx = (x - CenterX) / RadiusX;
                float ry = (y - CenterY) / RadiusY;
                return MathF.Sqrt(rx * rx + ry * ry);
            default:
                float angle = MathF.Atan2(x - CenterX, -(y - CenterY)) * (180 / MathF.PI) - StartAngle;
                float turn = angle / 360;
                return turn - MathF.Floor(turn);
        }
    }

    /// <summary>The colour at an offset along the gradient, straight alpha.</summary>
    /// <param name="offset">The offset, as <see cref="GradientStop.Offset"/> measures it.</param>
    /// <returns>The colour.</returns>
    public DisplayColor ColorAt(float offset)
    {
        if (_flat is { } flat)
            return flat;
        GradientStop[] stops = _stops;
        if (float.IsNaN(offset))
            offset = 0;
        if (IsRepeating)
        {
            float first = stops[0].Offset;
            float period = stops[^1].Offset - first;
            float t = (offset - first) / period;
            offset = first + (t - MathF.Floor(t)) * period;
        }
        if (offset <= stops[0].Offset)
            return stops[0].Color;
        // The first stop at or past the offset.
        int low = 1;
        int high = stops.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (offset > stops[middle].Offset)
                low = middle + 1;
            else
                high = middle;
        }
        if (low == stops.Length)
            return stops[^1].Color;
        GradientStop next = stops[low];
        GradientStop previous = stops[low - 1];
        float span = next.Offset - previous.Offset;
        return span <= 0 ? next.Color : Mix(previous.Color, next.Color, (offset - previous.Offset) / span);
    }

    // The average of the stops' colours, premultiplied.
    internal DisplayColor Average()
    {
        float r = 0;
        float g = 0;
        float b = 0;
        float a = 0;
        foreach (GradientStop stop in _stops)
        {
            r += stop.Color.R * stop.Color.A;
            g += stop.Color.G * stop.Color.A;
            b += stop.Color.B * stop.Color.A;
            a += stop.Color.A;
        }
        return a <= 0 ? default : new DisplayColor(r / a, g / a, b / a, a / _stops.Length);
    }

    // Premultiplied interpolation, so a fade to transparent keeps the hue.
    internal static DisplayColor Mix(DisplayColor from, DisplayColor to, float t)
    {
        float a = from.A + (to.A - from.A) * t;
        if (a <= 0)
            return new DisplayColor(0, 0, 0, 0);
        float r = (from.R * from.A + (to.R * to.A - from.R * from.A) * t) / a;
        float g = (from.G * from.A + (to.G * to.A - from.G * from.A) * t) / a;
        float b = (from.B * from.A + (to.B * to.A - from.B * from.A) * t) / a;
        return new DisplayColor(Math.Clamp(r, 0, 1), Math.Clamp(g, 0, 1), Math.Clamp(b, 0, 1), a);
    }
}
