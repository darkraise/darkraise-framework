using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>Writes gradients along a line and between two circles.</summary>
internal static class ShadingWriter
{
    // How far a gradient is made longer, as a part of it, for a colour that is only painted before its start or after its end.
    // Programs keep 256 colours of a gradient, of which this has to be more than one.
    private const double Longer = 1.0 / 32;

    /// <summary>The shading of a gradient; null when PDF has none like it.</summary>
    /// <param name="paint">The gradient.</param>
    /// <param name="isAlpha">Whether its alpha is written, as a gray, and not its colours.</param>
    internal static PdfDictionary? Create(GradientPaint paint, bool isAlpha)
    {
        (bool before, bool after) = paint.Spread switch
        {
            GradientSpread.Pad => (true, true),
            GradientSpread.PadStart => (true, false),
            GradientSpread.PadEnd => (false, true),
            _ => (false, false),
        };
        if (paint.Spread is GradientSpread.Repeat or GradientSpread.Reflect)
            return null;
        ReadOnlySpan<GradientStop> stops = paint.Stops.AsSpan();
        double from = before && stops.Length > 1 && stops[1].Offset <= 0 && stops[1].Color != stops[0].Color ? -Longer : 0,
            to = after && stops.Length > 1 && stops[^2].Offset >= 1 && stops[^2].Color != stops[^1].Color ? 1 + Longer : 1;
        int kind;
        double[] place;
        switch (paint)
        {
            case LinearGradientPaint line when line.Start != line.End:
                (PointD start, PointD end) = (Between(line.Start, line.End, from), Between(line.Start, line.End, to));
                (kind, place) = (2, [start.X, start.Y, end.X, end.Y]);
                break;
            case RadialGradientPaint circles
                when circles.StartCenter != circles.EndCenter || circles.StartRadius != circles.EndRadius:
                double grown = circles.EndRadius - circles.StartRadius;
                // Nothing is painted where a circle would have less than no radius.
                if (circles.StartRadius + (grown * from) < 0)
                    from = 0;
                if (circles.StartRadius + (grown * to) < 0)
                    to = 1;
                (start, end) = (
                    Between(circles.StartCenter, circles.EndCenter, from),
                    Between(circles.StartCenter, circles.EndCenter, to)
                );
                (kind, place) = (
                    3,
                    [start.X, start.Y, circles.StartRadius + (grown * from), end.X, end.Y, circles.StartRadius + (grown * to)]
                );
                break;
            default:
                return null;
        }

        return Values.Dictionary(
            ("ShadingType", Values.Integer(kind)),
            ("ColorSpace", Values.Name(isAlpha ? "DeviceGray" : "DeviceRGB")),
            ("Coords", Values.Numbers(place)),
            ("Function", CreateFunction(stops, from, to, isAlpha)),
            ("Extend", Values.Array(before ? PdfBoolean.True : PdfBoolean.False, after ? PdfBoolean.True : PdfBoolean.False))
        );

        static PointD Between(PointD start, PointD end, double part) =>
            part == 1 ? end : new PointD(start.X + ((end.X - start.X) * part), start.Y + ((end.Y - start.Y) * part));
    }

    private static PdfDictionary CreateFunction(ReadOnlySpan<GradientStop> stops, double from, double to, bool isAlpha)
    {
        var parts = new List<(double End, Vector4 From, Vector4 To)>();
        double at = from,
            offset = 0;
        Vector4 color = stops[0].Color;
        foreach (GradientStop stop in stops)
        {
            offset = Math.Clamp(stop.Offset, offset, 1);
            if (offset > at)
                parts.Add((offset, color, at < 0 ? color : stop.Color));
            (at, color) = (offset, stop.Color);
        }

        if (at < to)
            parts.Add((to, color, color));
        PdfDictionary[] functions = [.. parts.Select(part => CreatePart(part.From, part.To, isAlpha))];
        if (functions.Length == 1)
            return functions[0];
        return Values.Dictionary(
            ("FunctionType", Values.Integer(3)),
            ("Domain", Values.Numbers(0, 1)),
            ("Functions", Values.Array(functions)),
            ("Bounds", Values.Numbers(parts.SkipLast(1).Select(part => Math.Round((part.End - from) / (to - from), 8)))),
            ("Encode", Values.Numbers(parts.SelectMany(_ => (double[])[0, 1])))
        );
    }

    private static PdfDictionary CreatePart(Vector4 from, Vector4 to, bool isAlpha)
    {
        return Values.Dictionary(
            ("FunctionType", Values.Integer(2)),
            ("Domain", Values.Numbers(0, 1)),
            ("C0", GetComponents(from)),
            ("C1", GetComponents(to)),
            ("N", Values.Integer(1))
        );

        PdfArray GetComponents(Vector4 color) =>
            isAlpha ? Values.Numbers(Part(color.W)) : Values.Numbers(Part(color.X), Part(color.Y), Part(color.Z));

        static double Part(float value) => Math.Round(Math.Clamp(value, 0, 1), 5);
    }
}
