// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/resvg/src/filter/iir_blur.rs
// Version: resvg 0.45.1, ported to C#.
// Licence: BSD 2-Clause and MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.
// The box blur is of box_blur.rs beside it.

using System.Runtime.InteropServices;

namespace Darkraise.Graphics.Svg.Filters;

/// <summary>Blurs pictures as a Gaussian does, with nothing around them.</summary>
internal static class FilterBlur
{
    // Below it, and at this size of the deviation, boxes are too coarse.
    private const double SmallestBoxBlur = 2;
    private const double SmallestDeviation = 0.05;
    private const int Boxes = 5;
    private const int Steps = 4;

    /// <summary>How far a blur carries a pixel.</summary>
    internal static double GetReach(double deviation) => (4 * deviation) + (2 * Boxes);

    /// <summary>The blurred picture.</summary>
    internal static FilterPixel[] Apply(FilterPixel[] pixels, int width, double deviationX, double deviationY, SvgWork work)
    {
        deviationX = deviationX < SmallestDeviation ? 0 : deviationX;
        deviationY = deviationY < SmallestDeviation ? 0 : deviationY;
        var blurred = (FilterPixel[])pixels.Clone();
        if (deviationX == 0 && deviationY == 0)
            return blurred;
        work.Charge(pixels.Length * 32L);
        if (Math.Max(deviationX, deviationY) >= SmallestBoxBlur)
            BlurWithBoxes(blurred, width, deviationX, deviationY, work.CancellationToken);
        else
            BlurRecursively(MemoryMarshal.AsBytes(blurred.AsSpan()), width * 4, deviationX, deviationY, work.CancellationToken);
        return blurred;
    }

    private static void BlurWithBoxes(FilterPixel[] pixels, int width, double x, double y, CancellationToken ct)
    {
        int[] across = GetBoxes(x),
            down = GetBoxes(y);
        var other = new FilterPixel[pixels.Length];
        for (int i = 0; i < Boxes; i++)
        {
            ct.ThrowIfCancellationRequested();
            Span<byte> from = MemoryMarshal.AsBytes(pixels.AsSpan()),
                to = MemoryMarshal.AsBytes(other.AsSpan());
            BoxDown(from, to, width * 4, down[i]);
            for (int row = 0; row < from.Length; row += width * 4)
                BoxAcross(to.Slice(row, width * 4), from.Slice(row, width * 4), across[i]);
        }
    }

    // The radii of the boxes that come closest to a Gaussian together.
    private static int[] GetBoxes(double deviation)
    {
        var radii = new int[Boxes];
        if (!(deviation > 0))
            return radii;
        double spread = 12 * deviation * deviation;
        int smaller = (int)Math.Floor(Math.Sqrt((spread / Boxes) + 1));
        smaller -= smaller % 2 == 0 ? 1 : 0;
        double count =
            (spread - ((double)Boxes * smaller * smaller) - (4d * Boxes * smaller) - (3 * Boxes)) / ((-4d * smaller) - 4);
        for (int i = 0; i < radii.Length; i++)
            radii[i] = ((i < Math.Round(count, MidpointRounding.AwayFromZero) ? smaller : smaller + 2) - 1) / 2;
        return radii;
    }

    private static void BoxDown(ReadOnlySpan<byte> from, Span<byte> to, int stride, int radius)
    {
        if (radius == 0)
        {
            from.CopyTo(to);
            return;
        }

        int rows = from.Length / stride;
        float share = 1f / ((2f * radius) + 1);
        var sums = new int[stride];
        for (int row = 0; row < Math.Min(radius, rows); row++)
            Add(from.Slice(row * stride, stride), sums);
        for (int row = 0; row < rows; row++)
        {
            if (row + (long)radius < rows)
                Add(from.Slice((row + radius) * stride, stride), sums);
            if (row > radius)
            {
                ReadOnlySpan<byte> gone = from.Slice((row - radius - 1) * stride, stride);
                for (int i = 0; i < sums.Length; i++)
                    sums[i] -= gone[i];
            }

            Span<byte> line = to.Slice(row * stride, stride);
            for (int i = 0; i < line.Length; i++)
                line[i] = (byte)MathF.Round(sums[i] * share);
        }

        static void Add(ReadOnlySpan<byte> line, int[] sums)
        {
            for (int i = 0; i < sums.Length; i++)
                sums[i] += line[i];
        }
    }

    private static void BoxAcross(ReadOnlySpan<byte> from, Span<byte> to, int radius)
    {
        if (radius == 0)
        {
            from.CopyTo(to);
            return;
        }

        int columns = from.Length / 4;
        float share = 1f / ((2f * radius) + 1);
        for (int channel = 0; channel < 4; channel++)
        {
            int sum = 0;
            for (int x = 0; x < Math.Min(radius, columns); x++)
                sum += from[(x * 4) + channel];
            for (int x = 0; x < columns; x++)
            {
                if (x + (long)radius < columns)
                    sum += from[((x + radius) * 4) + channel];
                if (x > radius)
                    sum -= from[((x - radius - 1) * 4) + channel];
                to[(x * 4) + channel] = (byte)MathF.Round(sum * share);
            }
        }
    }

    // A cascade of first-order recursive filters (Alvarez and Mazorra, 1994).
    private static void BlurRecursively(Span<byte> bytes, int stride, double x, double y, CancellationToken ct)
    {
        var values = new float[bytes.Length];
        for (int i = 0; i < values.Length; i++)
            values[i] = bytes[i];
        double scale = 1;
        if (x > 0)
        {
            float keep = GetFeedback(x, ref scale);
            for (int row = 0; row < values.Length; row += stride)
            {
                Span<float> line = values.AsSpan(row, stride);
                for (int step = 0; step < Steps; step++)
                {
                    for (int i = 4; i < line.Length; i++)
                        line[i] += keep * line[i - 4];
                    for (int i = line.Length - 1; i >= 4; i--)
                        line[i - 4] += keep * line[i];
                }
            }
        }

        if (y > 0)
        {
            float keep = GetFeedback(y, ref scale);
            for (int step = 0; step < Steps; step++)
            {
                ct.ThrowIfCancellationRequested();
                for (int i = stride; i < values.Length; i++)
                    values[i] += keep * values[i - stride];
                for (int i = values.Length - 1; i >= stride; i--)
                    values[i - stride] += keep * values[i];
            }
        }

        float all = (float)scale;
        for (int i = 0; i < values.Length; i++)
            bytes[i] = (byte)Math.Clamp((values[i] * all) + 0.5f, 0, 255);
    }

    private static float GetFeedback(double deviation, ref double scale)
    {
        double lambda = deviation * deviation / (2 * Steps),
            keep = (1 + (2 * lambda) - Math.Sqrt(1 + (4 * lambda))) / (2 * lambda);
        scale *= Math.Pow(keep / lambda, Steps);
        return (float)keep;
    }
}
