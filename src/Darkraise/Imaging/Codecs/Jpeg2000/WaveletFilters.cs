// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/dwt.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// Lines of Length samples, Stride samples apart: a group of a plane's columns, one line a row.
internal readonly ref struct WaveletLines<T>(Span<T> samples, int stride, int length)
{
    private readonly Span<T> _samples = samples;

    internal Span<T> this[int row] => _samples.Slice(row * stride, length);
}

// One wavelet in one dimension. low: how many samples the low-pass band has; in band order they stand before the
// high-pass ones. phase: 1 where the first sample has an odd coordinate, which makes it a high-pass one, else 0. So low
// sample i has place 2i + phase and high sample i place 2i + 1 - phase. A sample at an edge has its one neighbour twice.
internal interface IWaveletFilter<T>
    where T : unmanaged
{
    // row: one row in band order, turned into samples. scratch: at least row's length.
    static abstract void InverseRow(Span<T> row, int low, int phase, Span<T> scratch, SimdWidth width);

    // The same down several columns. work: rows lines for the samples in their own order.
    static abstract void InverseColumns(
        WaveletLines<T> plane,
        WaveletLines<T> work,
        int rows,
        int low,
        int phase,
        SimdWidth width
    );

    static abstract void ForwardRow(Span<T> row, int low, int phase, Span<T> scratch, SimdWidth width);

    static abstract void ForwardColumns(
        WaveletLines<T> plane,
        WaveletLines<T> work,
        int rows,
        int low,
        int phase,
        SimdWidth width
    );
}

// The reversible 5/3 wavelet.
internal readonly struct ReversibleFilter : IWaveletFilter<int>
{
    public static void InverseRow(Span<int> row, int low, int phase, Span<int> scratch, SimdWidth width)
    {
        if (row.Length == 1)
        {
            if (phase == 1)
                row[0] /= 2;
            return;
        }

        Span<int> lows = scratch[..low];
        Span<int> highs = scratch[low..row.Length];
        LiftBand(lows, row[..low], row[low..], 1 - phase, LiftingStep.SubtractQuarter, width);
        LiftBand(highs, row[low..], lows, phase, LiftingStep.AddHalf, width);
        ReadOnlySpan<uint> even = MemoryMarshal.Cast<int, uint>(phase == 0 ? lows : highs);
        ReadOnlySpan<uint> odd = MemoryMarshal.Cast<int, uint>(phase == 0 ? highs : lows);
        WaveletKernels.Interleave(even, odd, MemoryMarshal.Cast<int, uint>(row), width);
    }

    public static void InverseColumns(
        WaveletLines<int> plane,
        WaveletLines<int> work,
        int rows,
        int low,
        int phase,
        SimdWidth width
    )
    {
        if (rows == 1)
        {
            if (phase == 1)
            {
                foreach (ref int sample in plane[0])
                    sample /= 2;
            }

            return;
        }

        // The low row at y first, then the high row above it, whose two neighbours are then complete.
        int lastHigh = rows - low - 1;
        for (int y = phase; y <= rows; y += 2)
        {
            if (y < rows)
            {
                int i = y / 2;
                Span<int> above = plane[low + Math.Max(i + phase - 1, 0)];
                Span<int> below = plane[low + Math.Min(i + phase, lastHigh)];
                WaveletKernels.Lift(work[y], plane[i], above, below, LiftingStep.SubtractQuarter, width);
            }

            if (y > 0)
            {
                (int above, int below) = WaveletEdges.Neighbours(y - 1, rows);
                WaveletKernels.Lift(
                    work[y - 1],
                    plane[low + ((y - 1) / 2)],
                    work[above],
                    work[below],
                    LiftingStep.AddHalf,
                    width
                );
            }
        }

        for (int y = 0; y < rows; y++)
            work[y].CopyTo(plane[y]);
    }

    public static void ForwardRow(Span<int> row, int low, int phase, Span<int> scratch, SimdWidth width)
    {
        if (row.Length == 1)
        {
            if (phase == 1)
                row[0] *= 2;
            return;
        }

        Span<int> lows = scratch[..low];
        Span<int> highs = scratch[low..row.Length];
        Span<uint> even = MemoryMarshal.Cast<int, uint>(phase == 0 ? lows : highs);
        Span<uint> odd = MemoryMarshal.Cast<int, uint>(phase == 0 ? highs : lows);
        WaveletKernels.Deinterleave(MemoryMarshal.Cast<int, uint>(row), even, odd, width);
        LiftBand(row[low..], highs, lows, phase, LiftingStep.SubtractHalf, width);
        LiftBand(row[..low], lows, row[low..], 1 - phase, LiftingStep.AddQuarter, width);
    }

    public static void ForwardColumns(
        WaveletLines<int> plane,
        WaveletLines<int> work,
        int rows,
        int low,
        int phase,
        SimdWidth width
    )
    {
        if (rows == 1)
        {
            if (phase == 1)
            {
                foreach (ref int sample in plane[0])
                    sample *= 2;
            }

            return;
        }

        // The high row at y first, then the low row above it, whose two neighbours are then complete.
        for (int y = 1 - phase; y <= rows; y += 2)
        {
            if (y < rows)
            {
                (int above, int below) = WaveletEdges.Neighbours(y, rows);
                WaveletKernels.Lift(work[y], plane[y], plane[above], plane[below], LiftingStep.SubtractHalf, width);
            }

            if (y > 0)
            {
                (int above, int below) = WaveletEdges.Neighbours(y - 1, rows);
                WaveletKernels.Lift(work[y - 1], plane[y - 1], work[above], work[below], LiftingStep.AddQuarter, width);
            }
        }

        for (int i = 0; i < low; i++)
            work[(2 * i) + phase].CopyTo(plane[i]);
        for (int i = low; i < rows; i++)
            work[(2 * (i - low)) + 1 - phase].CopyTo(plane[i]);
    }

    // One lifting step over a whole band. lead: 1 where target's first sample stands before the other band's first one.
    private static void LiftBand(
        Span<int> target,
        ReadOnlySpan<int> source,
        ReadOnlySpan<int> other,
        int lead,
        LiftingStep step,
        SimdWidth width
    )
    {
        int between = other.Length - 1;
        if (lead == 1)
            WaveletKernels.Lift(target[..1], source, other, other, step, width);
        WaveletKernels.Lift(target.Slice(lead, between), source[lead..], other, other[1..], step, width);
        if (lead + between < target.Length)
            WaveletKernels.Lift(
                target[(lead + between)..],
                source[(lead + between)..],
                other[between..],
                other[between..],
                step,
                width
            );
    }
}

// The irreversible 9/7 wavelet.
internal readonly struct IrreversibleFilter : IWaveletFilter<float>
{
    private const float Alpha = -1.586134342f;
    private const float Beta = -0.052980118f;
    private const float Gamma = 0.882911075f;
    private const float Delta = 0.443506852f;

    private const float K = 1.230174105f;
    private const float InverseK = (float)(1.0 / 1.230174105);

    // OpenJPEG scales the high-pass samples of an inverse by 2 / K, not by the standard's 1 / K, and leaves the band's
    // gain out of the decoder's quantiser step instead (BandLayout.StepSize).
    private const float TwoInverseK = 1.625732422f;

    public static void InverseRow(Span<float> row, int low, int phase, Span<float> scratch, SimdWidth width)
    {
        if (row.Length == 1)
            return;

        Span<float> lows = scratch[..low];
        Span<float> highs = scratch[low..row.Length];
        WaveletKernels.Scale(lows, row, K, width);
        WaveletKernels.Scale(highs, row[low..], TwoInverseK, width);
        LiftBand(lows, highs, 1 - phase, -Delta, width);
        LiftBand(highs, lows, phase, -Gamma, width);
        LiftBand(lows, highs, 1 - phase, -Beta, width);
        LiftBand(highs, lows, phase, -Alpha, width);
        ReadOnlySpan<uint> even = MemoryMarshal.Cast<float, uint>(phase == 0 ? lows : highs);
        ReadOnlySpan<uint> odd = MemoryMarshal.Cast<float, uint>(phase == 0 ? highs : lows);
        WaveletKernels.Interleave(even, odd, MemoryMarshal.Cast<float, uint>(row), width);
    }

    public static void InverseColumns(
        WaveletLines<float> plane,
        WaveletLines<float> work,
        int rows,
        int low,
        int phase,
        SimdWidth width
    )
    {
        if (rows == 1)
            return;

        if (phase == 1)
            WaveletKernels.Scale(work[0], plane[low], TwoInverseK, width);

        // Each turn takes in the low row at y and the high row after it, and moves the four rows up to y one step on.
        for (int y = phase; y < rows + 3; y += 2)
        {
            if (y < rows)
                WaveletKernels.Scale(work[y], plane[y / 2], K, width);
            if (y + 1 < rows)
                WaveletKernels.Scale(work[y + 1], plane[low + ((y + 1) / 2)], TwoInverseK, width);
            LiftRow(work, y, rows, -Delta, width);
            LiftRow(work, y - 1, rows, -Gamma, width);
            LiftRow(work, y - 2, rows, -Beta, width);
            LiftRow(work, y - 3, rows, -Alpha, width);
        }

        for (int y = 0; y < rows; y++)
            work[y].CopyTo(plane[y]);
    }

    public static void ForwardRow(Span<float> row, int low, int phase, Span<float> scratch, SimdWidth width)
    {
        if (row.Length == 1)
        {
            // OpenJPEG leaves out this doubling of ITU-T T.800 F.4.6, here and in a single row, and with it half of what
            // such samples hold. An inverse has nothing to undo: the decoder's step is half the encoder's for them.
            if (phase == 1)
                row[0] *= 2;
            return;
        }

        Span<float> lows = scratch[..low];
        Span<float> highs = scratch[low..row.Length];
        Span<uint> even = MemoryMarshal.Cast<float, uint>(phase == 0 ? lows : highs);
        Span<uint> odd = MemoryMarshal.Cast<float, uint>(phase == 0 ? highs : lows);
        WaveletKernels.Deinterleave(MemoryMarshal.Cast<float, uint>(row), even, odd, width);
        LiftBand(highs, lows, phase, Alpha, width);
        LiftBand(lows, highs, 1 - phase, Beta, width);
        LiftBand(highs, lows, phase, Gamma, width);
        LiftBand(lows, highs, 1 - phase, Delta, width);
        WaveletKernels.Scale(row[..low], lows, InverseK, width);
        WaveletKernels.Scale(row[low..], highs, K, width);
    }

    public static void ForwardColumns(
        WaveletLines<float> plane,
        WaveletLines<float> work,
        int rows,
        int low,
        int phase,
        SimdWidth width
    )
    {
        if (rows == 1)
        {
            if (phase == 1)
            {
                foreach (ref float sample in plane[0])
                    sample *= 2;
            }

            return;
        }

        if (phase == 0)
            plane[0].CopyTo(work[0]);

        // Each turn takes in the high row at y and the low row after it, and moves the four rows up to y one step on.
        for (int y = 1 - phase; y < rows + 3; y += 2)
        {
            if (y < rows)
                plane[y].CopyTo(work[y]);
            if (y + 1 < rows)
                plane[y + 1].CopyTo(work[y + 1]);
            LiftRow(work, y, rows, Alpha, width);
            LiftRow(work, y - 1, rows, Beta, width);
            LiftRow(work, y - 2, rows, Gamma, width);
            LiftRow(work, y - 3, rows, Delta, width);
        }

        for (int i = 0; i < low; i++)
            WaveletKernels.Scale(plane[i], work[(2 * i) + phase], InverseK, width);
        for (int i = low; i < rows; i++)
            WaveletKernels.Scale(plane[i], work[(2 * (i - low)) + 1 - phase], K, width);
    }

    private static void LiftRow(WaveletLines<float> work, int y, int rows, float factor, SimdWidth width)
    {
        if (y < 0 || y >= rows)
            return;
        (int above, int below) = WaveletEdges.Neighbours(y, rows);
        WaveletKernels.Lift(work[y], work[y], work[above], work[below], factor, width);
    }

    // One lifting step over a whole band. lead: 1 where band's first sample stands before the other band's first one.
    private static void LiftBand(Span<float> band, ReadOnlySpan<float> other, int lead, float factor, SimdWidth width)
    {
        int between = other.Length - 1;
        if (lead == 1)
            WaveletKernels.Lift(band[..1], band, other, other, factor, width);
        Span<float> inner = band.Slice(lead, between);
        WaveletKernels.Lift(inner, inner, other, other[1..], factor, width);
        Span<float> last = band[(lead + between)..];
        if (!last.IsEmpty)
            WaveletKernels.Lift(last, last, other[between..], other[between..], factor, width);
    }
}

internal static class WaveletEdges
{
    // The places before and after place y among count samples, count at least 2.
    internal static (int Before, int After) Neighbours(int y, int count) =>
        (y > 0 ? y - 1 : 1, y < count - 1 ? y + 1 : count - 2);
}
