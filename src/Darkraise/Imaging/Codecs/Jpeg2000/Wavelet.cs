// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/dwt.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The wavelet transforms of ITU-T T.800 Annex F over one tile-component, in place. Every result is bit for bit
// OpenJPEG's, but for a single 9/7 sample at an odd place (WaveletFilters): the float ones without fused multiply-add, in
// OpenJPEG's order of operations, on every instruction set.
// plane: TileComponentLayout.Plane's values, stride = its width, at most int.MaxValue / 4 of them. levels: the halvings
// to undo or do, 0 to Coding.Levels; a reduced inverse stops early and leaves the smaller picture in the top left
// corner, stride unchanged. scratch lines are rented inside. Cancellation is checked once in 64 rows or columns. width:
// the vectors to use, the processor's best where none is given.
internal static class Wavelet
{
    // The columns the vertical passes transform together, and the rows or columns between two cancellation checks. A
    // group's working lines stay in the processor's caches, which single columns of a tall plane do not.
    private const int GroupSize = 64;

    // csharpier-ignore
    private static ReadOnlySpan<double> ReversibleNorms =>
    [
        1.000, 1.500, 2.750, 5.375, 10.68, 21.34, 42.67, 85.33, 170.7, 341.3,
        1.038, 1.592, 2.919, 5.703, 11.33, 22.64, 45.25, 90.48, 180.9, 0,
        1.038, 1.592, 2.919, 5.703, 11.33, 22.64, 45.25, 90.48, 180.9, 0,
        .7186, .9218, 1.586, 3.043, 6.019, 12.01, 24.00, 47.97, 95.93, 0,
    ];

    // csharpier-ignore
    private static ReadOnlySpan<double> IrreversibleNorms =>
    [
        1.000, 1.965, 4.177, 8.403, 16.90, 33.84, 67.69, 135.3, 270.6, 540.9,
        2.022, 3.989, 8.355, 17.04, 34.27, 68.63, 137.3, 274.6, 549.0, 0,
        2.022, 3.989, 8.355, 17.04, 34.27, 68.63, 137.3, 274.6, 549.0, 0,
        2.080, 3.865, 8.307, 17.18, 34.71, 69.59, 139.3, 278.6, 557.2, 0,
    ];

    internal static void Inverse53(
        Span<int> plane,
        TileComponentLayout component,
        int levels,
        CancellationToken cancellationToken
    ) => Inverse53(plane, component, levels, SimdSupport.Detected, cancellationToken);

    internal static void Inverse53(
        Span<int> plane,
        TileComponentLayout component,
        int levels,
        SimdWidth width,
        CancellationToken cancellationToken
    ) => Inverse<int, ReversibleFilter>(plane, component, levels, width, cancellationToken);

    internal static void Inverse97(
        Span<float> plane,
        TileComponentLayout component,
        int levels,
        CancellationToken cancellationToken
    ) => Inverse97(plane, component, levels, SimdSupport.Detected, cancellationToken);

    internal static void Inverse97(
        Span<float> plane,
        TileComponentLayout component,
        int levels,
        SimdWidth width,
        CancellationToken cancellationToken
    ) => Inverse<float, IrreversibleFilter>(plane, component, levels, width, cancellationToken);

    internal static void Forward53(Span<int> plane, TileComponentLayout component, CancellationToken cancellationToken) =>
        Forward53(plane, component, SimdSupport.Detected, cancellationToken);

    internal static void Forward53(
        Span<int> plane,
        TileComponentLayout component,
        SimdWidth width,
        CancellationToken cancellationToken
    ) => Forward<int, ReversibleFilter>(plane, component, width, cancellationToken);

    internal static void Forward97(Span<float> plane, TileComponentLayout component, CancellationToken cancellationToken) =>
        Forward97(plane, component, SimdSupport.Detected, cancellationToken);

    internal static void Forward97(
        Span<float> plane,
        TileComponentLayout component,
        SimdWidth width,
        CancellationToken cancellationToken
    ) => Forward<float, IrreversibleFilter>(plane, component, width, cancellationToken);

    // The L2 norm of a band's synthesis basis vectors (opj_dwt_getnorm, opj_dwt_getnorm_real), level 0 the finest. The
    // tables end at level 9 for the LL band and 8 for the others; coarser levels take the last value, as OpenJPEG does.
    internal static double Norm(bool reversible, int level, BandOrientation orientation)
    {
        int last = orientation == BandOrientation.LowLow ? 9 : 8;
        return (reversible ? ReversibleNorms : IrreversibleNorms)[((int)orientation * 10) + Math.Min(level, last)];
    }

    private static void Inverse<T, TFilter>(
        Span<T> plane,
        TileComponentLayout component,
        int levels,
        SimdWidth width,
        CancellationToken cancellationToken
    )
        where T : unmanaged
        where TFilter : struct, IWaveletFilter<T>
    {
        RectI finest = component.Resolutions[levels].Area;
        if (levels == 0 || finest.IsEmpty)
            return;

        int stride = component.Plane.Width;
        byte[] rented = CodecBuffers.Rent(ScratchLength(finest) * Unsafe.SizeOf<T>());
        try
        {
            Span<T> scratch = MemoryMarshal.Cast<byte, T>(rented.AsSpan());
            for (int level = 1; level <= levels; level++)
            {
                RectI low = component.Resolutions[level - 1].Area;
                RectI area = component.Resolutions[level].Area;
                if (area.IsEmpty)
                    continue;
                for (int y = 0; y < area.Height; y++)
                {
                    if (y % GroupSize == 0)
                        Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Wavelet, y, cancellationToken);
                    TFilter.InverseRow(plane.Slice(y * stride, area.Width), low.Width, area.X & 1, scratch, width);
                }

                for (int x = 0; x < area.Width; x += GroupSize)
                {
                    Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Wavelet, x, cancellationToken);
                    int columns = Math.Min(GroupSize, area.Width - x);
                    TFilter.InverseColumns(
                        new WaveletLines<T>(plane[x..], stride, columns),
                        new WaveletLines<T>(scratch, columns, columns),
                        area.Height,
                        low.Height,
                        area.Y & 1,
                        width
                    );
                }
            }
        }
        finally
        {
            CodecBuffers.Return(rented);
        }
    }

    private static void Forward<T, TFilter>(
        Span<T> plane,
        TileComponentLayout component,
        SimdWidth width,
        CancellationToken cancellationToken
    )
        where T : unmanaged
        where TFilter : struct, IWaveletFilter<T>
    {
        RectI finest = component.Plane;
        int levels = component.Resolutions.Count - 1;
        if (levels == 0 || finest.IsEmpty)
            return;

        int stride = finest.Width;
        byte[] rented = CodecBuffers.Rent(ScratchLength(finest) * Unsafe.SizeOf<T>());
        try
        {
            Span<T> scratch = MemoryMarshal.Cast<byte, T>(rented.AsSpan());
            for (int level = levels; level > 0; level--)
            {
                RectI low = component.Resolutions[level - 1].Area;
                RectI area = component.Resolutions[level].Area;
                // opj_dwt_encode still runs its rows here and, at an odd origin, writes over a sample of the band beside,
                // so that its lossless pictures come back changed.
                if (area.IsEmpty)
                    continue;
                for (int x = 0; x < area.Width; x += GroupSize)
                {
                    Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Wavelet, x, cancellationToken);
                    int columns = Math.Min(GroupSize, area.Width - x);
                    TFilter.ForwardColumns(
                        new WaveletLines<T>(plane[x..], stride, columns),
                        new WaveletLines<T>(scratch, columns, columns),
                        area.Height,
                        low.Height,
                        area.Y & 1,
                        width
                    );
                }

                for (int y = 0; y < area.Height; y++)
                {
                    if (y % GroupSize == 0)
                        Jpeg2000Checkpoints.Check(Jpeg2000Checkpoint.Wavelet, y, cancellationToken);
                    TFilter.ForwardRow(plane.Slice(y * stride, area.Width), low.Width, area.X & 1, scratch, width);
                }
            }
        }
        finally
        {
            CodecBuffers.Return(rented);
        }
    }

    // The values a transform up to the resolution finest rents: one row, or one group of columns; never more than the plane
    // holds.
    internal static int ScratchLength(RectI finest) => Math.Max(finest.Width, finest.Height * Math.Min(finest.Width, GroupSize));
}
