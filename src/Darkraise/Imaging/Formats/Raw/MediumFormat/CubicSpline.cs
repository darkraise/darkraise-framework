// Origin: https://dechifro.org/dcraw/dcraw.c (cubic_spline)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>A smooth curve through a few points, for each of the 65,536 samples.</summary>
internal static class CubicSpline
{
    private const int Values = ushort.MaxValue + 1;
    private const float Most = ushort.MaxValue;

    /// <summary>
    /// The natural cubic spline through the points, clipped to 0-65535; a sample outside the points becomes 0. The numbers are
    /// floats in the order dcraw has them, because the last bit shows in the samples.
    /// </summary>
    /// <param name="from">The points' samples, rising from 0 to 65535.</param>
    /// <param name="to">What each becomes.</param>
    public static ushort[] Curve(ReadOnlySpan<int> from, ReadOnlySpan<int> to)
    {
        int last = from.Length - 1;
        Span<float> x = stackalloc float[from.Length];
        Span<float> y = stackalloc float[from.Length];
        Span<float> slope = stackalloc float[from.Length];
        Span<float> width = stackalloc float[from.Length];
        for (int i = 0; i <= last; i++)
        {
            x[i] = from[i] / Most;
            y[i] = to[i] / Most;
        }

        for (int i = 1; i <= last; i++)
        {
            width[i - 1] = x[i] - x[i - 1];
            slope[i] = (y[i] - y[i - 1]) / width[i - 1];
        }

        Span<float> bend = stackalloc float[from.Length];
        bend.Clear();
        Bends(slope, width, bend);

        ushort[] curve = AllocationHook.Allocate<ushort>(Values);
        for (int value = 0; value < curve.Length; value++)
        {
            float at = value / Most;
            float result = 0;
            for (int j = 0; j < last; j++)
            {
                if (!(x[j] <= at && at <= x[j + 1]))
                    continue;

                float v = at - x[j];
                float d = width[j];
                result =
                    y[j]
                    + ((y[j + 1] - y[j]) / d - (2 * d * bend[j] + bend[j + 1] * d) / 6) * v
                    + bend[j] * 0.5f * v * v
                    + (bend[j + 1] - bend[j]) / (6 * d) * v * v * v;
            }

            curve[value] =
                result < 0 ? (ushort)0
                : result >= 1 ? ushort.MaxValue
                : (ushort)(result * Most + 0.5f);
        }

        return curve;
    }

    // The second derivatives at the inner points, by elimination; those at both ends are 0.
    private static void Bends(ReadOnlySpan<float> slope, ReadOnlySpan<float> width, Span<float> bend)
    {
        int last = bend.Length - 1;
        int columns = bend.Length;
        Span<float> system = stackalloc float[columns * columns];
        system.Clear();
        for (int i = 1; i < last; i++)
        {
            system[i * columns + i] = 2 * (width[i - 1] + width[i]);
            if (i > 1)
            {
                system[i * columns + i - 1] = width[i - 1];
                system[(i - 1) * columns + i] = width[i - 1];
            }

            system[i * columns + last] = 6 * (slope[i + 1] - slope[i]);
        }

        for (int i = 1; i < last - 1; i++)
        {
            float factor = system[(i + 1) * columns + i] / system[i * columns + i];
            for (int j = 1; j <= last; j++)
                system[(i + 1) * columns + j] -= factor * system[i * columns + j];
        }

        for (int i = last - 1; i > 0; i--)
        {
            float known = 0;
            for (int j = i; j < last; j++)
                known += system[i * columns + j] * bend[j];
            bend[i] = (system[i * columns + last] - known) / system[i * columns + i];
        }
    }
}
