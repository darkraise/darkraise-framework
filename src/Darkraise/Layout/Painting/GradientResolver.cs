using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout.Painting;

/// <summary>
/// Resolves a CSS gradient for one image size (CSS Images 3 §3): its line, ellipse or centre, and its colour stops with
/// the fix-up of §3.5.3 (missing positions filled, positions kept in order) and colour hints expanded into stops.
/// </summary>
internal static class GradientResolver
{
    // The stops a colour hint becomes, sampling its curve, as Chrome does.
    private const int HintSamples = 9;

    internal static DisplayGradient? Resolve(CssGradient gradient, ComputedStyle style, float width, float height)
    {
        if (width <= 0 || height <= 0)
            return null;
        return gradient.Kind switch
        {
            CssGradientKind.Linear => Linear(gradient, style, width, height),
            CssGradientKind.Radial => Radial(gradient, style, width, height),
            _ => Conic(gradient, style, width, height),
        };
    }

    private static DisplayGradient? Linear(CssGradient gradient, ComputedStyle style, float width, float height)
    {
        double angle;
        if (gradient.Angle is { } a)
            angle = a.Resolve(style.Lengths, 0) * Math.PI / 180;
        else if (gradient.SideX != 0 || gradient.SideY != 0)
            // Towards a corner the line is perpendicular to the diagonal joining the two neighbouring corners.
            angle = gradient.JoinsCorners
                ? Math.Atan2(gradient.SideX * width, -gradient.SideY * height)
                : Math.Atan2(gradient.SideX * height, -gradient.SideY * width);
        else
            angle = Math.PI;
        float sin = (float)Math.Sin(angle);
        float cos = (float)Math.Cos(angle);
        float length = Math.Abs(width * sin) + Math.Abs(height * cos);
        if (Stops(gradient, style, length, conic: false) is not { } stops)
            return null;
        float cx = width / 2;
        float cy = height / 2;
        return new DisplayGradient(GradientKind.Linear, gradient.Repeating, stops, width, height)
        {
            StartX = cx - sin * length / 2,
            StartY = cy + cos * length / 2,
            EndX = cx + sin * length / 2,
            EndY = cy - cos * length / 2,
        };
    }

    private static DisplayGradient? Radial(CssGradient gradient, ComputedStyle style, float width, float height)
    {
        float cx = (float)gradient.Position.X.Resolve(style.Lengths, width);
        float cy = (float)gradient.Position.Y.Resolve(style.Lengths, height);
        float rx;
        float ry;
        if (gradient.RadiusX is { } explicitX)
        {
            rx = (float)explicitX.Resolve(style.Lengths, width);
            ry = gradient.Circle || gradient.RadiusY is null ? rx : (float)gradient.RadiusY.Resolve(style.Lengths, height);
        }
        else
            (rx, ry) = Extent(gradient.SizeKeyword ?? "farthest-corner", gradient.Circle, cx, cy, width, height);
        if (Stops(gradient, style, rx, conic: false) is not { } stops)
            return null;
        return new DisplayGradient(GradientKind.Radial, gradient.Repeating, stops, width, height)
        {
            CenterX = cx,
            CenterY = cy,
            RadiusX = Math.Max(0, rx),
            RadiusY = Math.Max(0, ry),
        };
    }

    // The ending shape's radii for a size keyword (CSS Images 3 §3.2.2).
    private static (float X, float Y) Extent(string keyword, bool circle, float cx, float cy, float width, float height)
    {
        float left = Math.Abs(cx);
        float right = Math.Abs(width - cx);
        float top = Math.Abs(cy);
        float bottom = Math.Abs(height - cy);
        bool farthest = keyword.StartsWith("farthest", StringComparison.Ordinal);
        float sideX = farthest ? Math.Max(left, right) : Math.Min(left, right);
        float sideY = farthest ? Math.Max(top, bottom) : Math.Min(top, bottom);
        if (keyword.EndsWith("side", StringComparison.Ordinal))
        {
            if (!circle)
                return (sideX, sideY);
            float r = farthest ? Math.Max(sideX, sideY) : Math.Min(sideX, sideY);
            return (r, r);
        }
        // The corner nearest or farthest from the centre: an ellipse keeps the side keyword's ratio through it.
        float distance = MathF.Sqrt(sideX * sideX + sideY * sideY);
        if (circle || sideX <= 0 || sideY <= 0)
            return (distance, distance);
        float ratio = sideX / sideY;
        float ry = MathF.Sqrt(sideY * sideY + sideX / ratio * (sideX / ratio));
        return (ratio * ry, ry);
    }

    private static DisplayGradient? Conic(CssGradient gradient, ComputedStyle style, float width, float height)
    {
        if (Stops(gradient, style, 0, conic: true) is not { } stops)
            return null;
        return new DisplayGradient(GradientKind.Conic, gradient.Repeating, stops, width, height)
        {
            CenterX = (float)gradient.Position.X.Resolve(style.Lengths, width),
            CenterY = (float)gradient.Position.Y.Resolve(style.Lengths, height),
            StartAngle = gradient.Angle is { } from ? (float)from.Resolve(style.Lengths, 0) : 0,
        };
    }

    // The stops as offsets of the gradient's length, fixed up (§3.5.3), with hints expanded.
    private static GradientStop[]? Stops(CssGradient gradient, ComputedStyle style, float length, bool conic)
    {
        IReadOnlyList<CssColorStop> source = gradient.Stops;
        int count = Math.Min(source.Count, LayoutLimits.MaxGradientStops);
        if (count < 2)
            return null;
        var offsets = new float?[count];
        for (int i = 0; i < count; i++)
            if (source[i].Position is { } position)
                offsets[i] = Offset(position, style, length, conic);
        int firstColor = 0;
        int lastColor = count - 1;
        offsets[firstColor] ??= 0;
        offsets[lastColor] ??= 1;
        float max = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
            if (offsets[i] is { } value)
                offsets[i] = max = Math.Max(max, value);
        for (int i = 1; i < count; i++)
        {
            if (offsets[i] is not null)
                continue;
            int end = i;
            while (offsets[end] is null)
                end++;
            float start = offsets[i - 1]!.Value;
            float step = (offsets[end]!.Value - start) / (end - i + 1);
            for (int k = i; k < end; k++)
                offsets[k] = start + step * (k - i + 1);
            i = end;
        }
        var stops = new List<GradientStop>(count + HintSamples);
        for (int i = 0; i < count; i++)
        {
            CssColorStop stop = source[i];
            if (!stop.IsHint)
            {
                stops.Add(new GradientStop(offsets[i]!.Value, Color(stop.Color!, style)));
                continue;
            }
            if (i == 0 || i == count - 1 || source[i - 1].IsHint || source[i + 1].IsHint)
                continue;
            AddHint(
                stops,
                offsets[i - 1]!.Value,
                offsets[i]!.Value,
                offsets[i + 1]!.Value,
                Color(source[i - 1].Color!, style),
                Color(source[i + 1].Color!, style)
            );
        }
        return [.. stops];
    }

    // Between two stops a hint at h puts the colour halfway at h: the mix at t is t^(ln 0.5 / ln h), h relative.
    private static void AddHint(List<GradientStop> stops, float from, float hint, float to, DisplayColor a, DisplayColor b)
    {
        float span = to - from;
        if (span <= 0)
            return;
        float h = (hint - from) / span;
        if (h <= 0)
        {
            stops.Add(new GradientStop(from, b));
            return;
        }
        if (h >= 1)
        {
            stops.Add(new GradientStop(to, a));
            return;
        }
        float exponent = MathF.Log(0.5f) / MathF.Log(h);
        for (int k = 1; k <= HintSamples; k++)
        {
            float t = k / (HintSamples + 1f);
            stops.Add(new GradientStop(from + t * span, DisplayGradient.Mix(a, b, MathF.Pow(t, exponent))));
        }
    }

    private static float Offset(CssNumeric position, ComputedStyle style, float length, bool conic)
    {
        if (conic)
            return position.Kind == CssNumericKind.Angle
                ? (float)(position.Resolve(style.Lengths, 0) / 360)
                : (float)(position.Resolve(style.Lengths, 100) / 100);
        if (length <= 0)
            return position.HasPercent ? (float)(position.Resolve(style.Lengths, 100) / 100) : 0;
        return (float)(position.Resolve(style.Lengths, length) / length);
    }

    private static DisplayColor Color(CssColorValue color, ComputedStyle style) => DisplayColor.Of(style.ResolveColor(color));
}
