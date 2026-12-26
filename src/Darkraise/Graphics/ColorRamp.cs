using System.Numerics;

namespace Darkraise.Graphics;

// The colour between a gradient's stops as a line, bias + factor * t, for each part.
internal sealed class ColorRamp
{
    private readonly float[] _starts;
    private readonly (Vector4 Bias, Vector4 Factor)[] _lines;

    internal ColorRamp(ReadOnlySpan<GradientStop> stops)
    {
        if (stops.IsEmpty)
            throw new ArgumentException("A gradient has at least one stop.", nameof(stops));
        var starts = new List<float> { float.NegativeInfinity };
        var lines = new List<(Vector4, Vector4)>();
        float previous = 0;
        Vector4 color = default;
        for (int i = 0; i < stops.Length; i++)
        {
            if (!double.IsFinite(stops[i].Offset))
                throw new ArgumentOutOfRangeException(nameof(stops), stops[i].Offset, "A stop's offset is a finite number.");
            Vector4 next = Paint.Checked(stops[i].Color, nameof(stops));
            float offset = Math.Clamp((float)stops[i].Offset, previous, 1);
            if (i == 0)
            {
                lines.Add((next, Vector4.Zero));
            }
            else if (offset > previous)
            {
                Vector4 factor = (next - color) / (offset - previous);
                starts.Add(previous);
                lines.Add((color - (factor * previous), factor));
            }

            (previous, color) = (offset, next);
        }

        starts.Add(previous);
        lines.Add((color, Vector4.Zero));
        _starts = [.. starts];
        _lines = [.. lines];
        First = Paint.Premultiply(stops[0].Color);
        Last = Paint.Premultiply(color);
    }

    internal Vector4 First { get; }

    internal Vector4 Last { get; }

    // The colour, multiplied by its alpha.
    internal Vector4 At(float t)
    {
        int index = _starts.Length - 1;
        if (index < 8)
        {
            while (t < _starts[index])
                index--;
        }
        else
        {
            index = Array.BinarySearch(_starts, t);
            if (index < 0)
                index = ~index - 1;
            // Of several lines that start at one place the last one counts.
            while (index + 1 < _starts.Length && _starts[index + 1] <= t)
                index++;
        }

        (Vector4 bias, Vector4 factor) = _lines[index];
        return Paint.Premultiply(Vector4.Max(bias + (factor * t), Vector4.Zero));
    }
}
