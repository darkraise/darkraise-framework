// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/resvg/src/filter/lighting.rs
// Version: resvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.
// The convolution is of convolve_matrix.rs beside it.

using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Graphics.Svg.Scene;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Filters;

/// <summary>The effects that make a pixel from those around it.</summary>
internal static class FilterKernels
{
    internal static FilterPixel[] Convolve(FilterImage image, SvgFilterConvolve step, SvgWork work)
    {
        int width = image.Area.Width,
            height = image.Area.Height;
        var result = new FilterPixel[image.Pixels.Length];
        for (int y = 0; y < height; y++)
        {
            work.Charge((long)width * step.Kernel.Length);
            for (int x = 0; x < width; x++)
            {
                Vector4 sum = Vector4.Zero;
                for (int row = 0; row < step.Rows; row++)
                {
                    int fromY = Place(y - step.TargetY + row, height, step.Edge);
                    if (fromY < 0)
                        continue;
                    for (int column = 0; column < step.Columns; column++)
                    {
                        int fromX = Place(x - step.TargetX + column, width, step.Edge);
                        if (fromX < 0)
                            continue;
                        FilterPixel pixel = image.Pixels[(fromY * width) + fromX];
                        if (step.KeepsAlpha)
                            pixel = pixel.Divide();
                        // The kernel is applied turned by half a turn.
                        sum += pixel.ToVector() * step.Kernel[step.Kernel.Length - 1 - ((row * step.Columns) + column)];
                    }
                }

                float alpha = step.KeepsAlpha
                    ? image.Pixels[(y * width) + x].A / 255f
                    : Math.Clamp((sum.W / step.Divisor) + step.Bias, 0, 1);
                Vector4 color = (sum / step.Divisor) + new Vector4(step.Bias * (step.KeepsAlpha ? 1 : alpha));
                color = step.KeepsAlpha
                    ? Vector4.Clamp(color, Vector4.Zero, Vector4.One) * alpha
                    : Vector4.Clamp(color, Vector4.Zero, new Vector4(alpha));
                result[(y * width) + x] = FilterPixel.From(color with { W = alpha });
            }
        }

        return result;
    }

    // Where a pixel beyond the edge is taken from, or -1 for nowhere.
    private static int Place(int at, int size, SvgFilterEdge edge) =>
        (uint)at < (uint)size
            ? at
            : edge switch
            {
                SvgFilterEdge.Duplicate => Math.Clamp(at, 0, size - 1),
                SvgFilterEdge.Wrap => ((at % size) + size) % size,
                _ => -1,
            };

    /// <summary>The largest or the smallest value of each channel in a rectangle around each pixel.</summary>
    internal static FilterPixel[] Spread(FilterImage image, bool isDilation, int radiusX, int radiusY, SvgWork work)
    {
        int width = image.Area.Width,
            height = image.Area.Height;
        work.Charge(image.Pixels.Length * 16L);
        FilterPixel[] result = [.. image.Pixels];
        Span<byte> bytes = MemoryMarshal.AsBytes(result.AsSpan());
        radiusX = Math.Min(radiusX, width);
        radiusY = Math.Min(radiusY, height);
        if (radiusX > 0)
        {
            var line = new Extremes(width, radiusX, isDilation);
            for (int y = 0; y < height; y++)
            {
                for (int channel = 0; channel < 4; channel++)
                    line.Apply(bytes.Slice(y * width * 4, width * 4), channel, 4);
            }
        }

        if (radiusY > 0)
        {
            var line = new Extremes(height, radiusY, isDilation);
            for (int column = 0; column < width * 4; column++)
                line.Apply(bytes, column, width * 4);
        }

        return result;
    }

    // The extreme of every window of a line, in a time that does not depend on the window (van Herk, 1992).
    private sealed class Extremes(int length, int radius, bool isLargest)
    {
        private readonly int _window = (2 * radius) + 1;
        private readonly byte[] _values = new byte[length + (2 * radius)];
        private readonly byte[] _before = new byte[length + (2 * radius)];
        private readonly byte[] _after = new byte[length + (2 * radius)];

        internal void Apply(Span<byte> line, int start, int step)
        {
            // Beyond the picture there is nothing that could be the extreme.
            _values.AsSpan().Fill(isLargest ? (byte)0 : (byte)255);
            for (int i = 0; i < length; i++)
                _values[radius + i] = line[start + (i * step)];
            for (int i = 0; i < _values.Length; i++)
                _before[i] = i % _window == 0 ? _values[i] : Pick(_before[i - 1], _values[i]);
            for (int i = _values.Length - 1; i >= 0; i--)
                _after[i] = i == _values.Length - 1 || (i + 1) % _window == 0 ? _values[i] : Pick(_after[i + 1], _values[i]);
            for (int i = 0; i < length; i++)
                line[start + (i * step)] = Pick(_after[i], _before[i + _window - 1]);
        }

        private byte Pick(byte a, byte b) => isLargest ? Math.Max(a, b) : Math.Min(a, b);
    }

    /// <summary>Lights the picture's alpha as if it were a surface.</summary>
    /// <param name="image">The picture.</param>
    /// <param name="step">The light, with its place in pixels.</param>
    /// <param name="work">What the drawing may cost.</param>
    internal static FilterPixel[] Light(FilterImage image, SvgFilterLighting step, SvgWork work)
    {
        RectI area = image.Area;
        var result = new FilterPixel[image.Pixels.Length];
        var color = new Vector4(step.Color.R, step.Color.G, step.Color.B, 0);
        color /= 255;
        float scale = (float)step.SurfaceScale / 255,
            constant = (float)step.Constant;
        Vector3 axis = default;
        if (step.Light is SvgSpotLight spot)
            axis = Unit(new Vector3((float)(spot.AtX - spot.X), (float)(spot.AtY - spot.Y), (float)(spot.AtZ - spot.Z)));
        for (int y = 0; y < area.Height; y++)
        {
            work.Charge(area.Width * 16L);
            for (int x = 0; x < area.Width; x++)
            {
                Vector3 toLight = step.Light switch
                {
                    SvgDistantLight distant => distant.Direction,
                    SvgPointLight point => Unit(
                        new Vector3(
                            (float)(point.X - x - area.X),
                            (float)(point.Y - y - area.Y),
                            (float)(point.Z - (image.Pixels[(y * area.Width) + x].A * scale))
                        )
                    ),
                    _ => Vector3.UnitZ,
                };
                float light = constant * GetLight(GetNormal(image, x, y, scale), toLight, step.Exponent);
                if (step.Light is SvgSpotLight cone)
                    light *= GetCone(cone, toLight, axis);
                Vector4 lit = Vector4.Clamp(color * light, Vector4.Zero, Vector4.One);
                lit.W = step.Exponent is null ? 1 : Math.Max(Math.Max(lit.X, lit.Y), lit.Z);
                result[(y * area.Width) + x] = FilterPixel.From(lit);
            }
        }

        return result;
    }

    private static float GetLight(Vector3 normal, Vector3 toLight, double? exponent)
    {
        if (exponent is not { } sharpness)
            return Vector3.Dot(normal, toLight);
        Vector3 half = Unit(toLight + Vector3.UnitZ);
        float shine = Vector3.Dot(normal, half);
        return shine <= 0 ? 0 : MathF.Pow(shine, (float)sharpness);
    }

    private static float GetCone(SvgSpotLight light, Vector3 toLight, Vector3 axis)
    {
        float along = -Vector3.Dot(toLight, axis);
        if (along <= 0 || (light.ConeAngle is { } angle && along < Math.Cos(Math.Abs(angle) * Math.PI / 180)))
            return 0;
        return MathF.Pow(along, (float)light.Exponent);
    }

    // The surface's direction by Sobel's operator, with what there is of it at the picture's edge.
    private static Vector3 GetNormal(FilterImage image, int x, int y, float scale)
    {
        int width = image.Area.Width,
            left = Math.Max(x - 1, 0),
            right = Math.Min(x + 1, width - 1),
            top = Math.Max(y - 1, 0),
            bottom = Math.Min(y + 1, image.Area.Height - 1);
        int slopeX = 2 * (Alpha(right, y) - Alpha(left, y)),
            slopeY = 2 * (Alpha(x, bottom) - Alpha(x, top)),
            rows = 2,
            columns = 2;
        if (top < y)
            (slopeX, rows) = (slopeX + Alpha(right, top) - Alpha(left, top), rows + 1);
        if (bottom > y)
            (slopeX, rows) = (slopeX + Alpha(right, bottom) - Alpha(left, bottom), rows + 1);
        if (left < x)
            (slopeY, columns) = (slopeY + Alpha(left, bottom) - Alpha(left, top), columns + 1);
        if (right > x)
            (slopeY, columns) = (slopeY + Alpha(right, bottom) - Alpha(right, top), columns + 1);
        if (slopeX == 0 && slopeY == 0)
            return Vector3.UnitZ;
        float across = right == left ? 0 : 2f * slopeX / (rows * (right - left)),
            down = bottom == top ? 0 : 2f * slopeY / (columns * (bottom - top));
        return Unit(new Vector3(-across * scale, -down * scale, 1));

        int Alpha(int column, int row) => image.Pixels[(row * width) + column].A;
    }

    private static Vector3 Unit(Vector3 vector)
    {
        float length = vector.Length();
        return length > 0 && float.IsFinite(length) ? vector / length : Vector3.Zero;
    }
}
