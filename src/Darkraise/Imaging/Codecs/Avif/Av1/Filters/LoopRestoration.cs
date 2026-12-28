// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/restoration.c, av1/common/restoration.h, av1/common/blockd.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Filters;

// RestorationInfo of one plane: the frame's restoration type, the unit size, the units over the upscaled plane
// (av1_alloc_restoration_struct) and each unit's type and filter as the tiles code them.
internal sealed class RestorationPlane
{
    // WienerInfo's taps per direction (SUBPEL_TAPS): seven coded taps and a zero.
    internal const int WienerTaps = 8;

    internal RestorationPlane(int frameType, int unitSize, int width, int height)
    {
        FrameType = frameType;
        UnitSize = unitSize;
        Width = width;
        Height = height;
        HorzUnits = CountUnits(unitSize, width);
        VertUnits = CountUnits(unitSize, height);
        long units = (long)HorzUnits * VertUnits;
        Types = AllocationHook.Allocate<byte>(units);
        Wiener = AllocationHook.Allocate<short>(units * 2 * WienerTaps);
        SgrSets = AllocationHook.Allocate<byte>(units);
        SgrProjections = AllocationHook.Allocate<short>(units * 2);
    }

    internal int FrameType { get; }

    internal int UnitSize { get; }

    // The plane's size after superres.
    internal int Width { get; }

    internal int Height { get; }

    internal int HorzUnits { get; }

    internal int VertUnits { get; }

    // Each unit's RestorationType (none, Wiener or self-guided).
    internal byte[] Types { get; }

    // Each unit's Wiener filter: hfilter's eight taps, then vfilter's.
    internal short[] Wiener { get; }

    // Each unit's self-guided parameter set (ep) and projection (xqd[0], xqd[1]).
    internal byte[] SgrSets { get; }

    internal short[] SgrProjections { get; }

    // av1_lr_count_units: the size over the unit size, rounded to nearest (a last unit is up to 1.5 units), at least 1.
    internal static int CountUnits(int unitSize, int size) => Math.Max((size + (unitSize >> 1)) / unitSize, 1);
}

// RestorationStripeBoundaries of one plane: for each processing stripe, the two deblocked rows above it and the two
// below it at the upscaled plane's width, saved before CDEF (save_deblock_boundary_lines). Rows a stripe at the
// frame's top or bottom has no use for are left zero.
internal sealed class StripeBoundaries
{
    internal StripeBoundaries(int width, int stripes)
    {
        Width = width;
        Above = AllocationHook.Allocate<ushort>((long)stripes * 2 * width);
        Below = AllocationHook.Allocate<ushort>((long)stripes * 2 * width);
    }

    internal int Width { get; }

    // Row (stripe * 2 + line) of Width samples.
    internal ushort[] Above { get; }

    internal ushort[] Below { get; }
}

// The loop restoration filter (av1_loop_restoration_filter_frame on one thread): each restoration unit of each plane,
// in stripes of 64 rows offset 8 rows up (both halved for subsampled chroma), Wiener-filtered or self-guided from the
// post-CDEF, post-superres frame, with 3 rows of context above and below each stripe that come from the saved
// deblocked rows at a stripe boundary inside the frame and from the frame's edge row at its top and bottom.
internal static class LoopRestoration
{
    // RESTORATION_PROC_UNIT_SIZE, RESTORATION_UNIT_OFFSET and RESTORATION_BORDER.
    internal const int StripeHeight = 64;
    internal const int StripeOffset = 8;
    internal const int Border = 3;

    // RESTORATION_UNITSIZE_MAX.
    internal const int MaxUnitSize = 256;

    // A test seam: called with each plane's unit row before it is filtered and the token checked.
    [ThreadStatic]
    internal static Action<int, int>? RowHook;

    // save_boundary_lines with after_cdef 0: the deblocked rows each stripe boundary inside the plane needs, at the
    // plane's width after superres. deblocked is the plane at the coded size; superres, when set, upscales each row.
    internal static StripeBoundaries SaveBoundaries(Av1Plane deblocked, int width, int height, int ssY, SuperResolution? superres)
    {
        int stripeHeight = StripeHeight >> ssY;
        int offset = StripeOffset >> ssY;
        int stripes = 0;
        while (Math.Max(0, stripes * stripeHeight - offset) < height)
            stripes++;
        var boundaries = new StripeBoundaries(width, stripes);
        for (int stripe = 0; stripe < stripes; stripe++)
        {
            int y0 = Math.Max(0, stripe * stripeHeight - offset);
            int y1 = Math.Min((stripe + 1) * stripeHeight - offset, height);
            if (stripe > 0)
            {
                for (int line = 0; line < 2; line++)
                    SaveRow(deblocked, y0 - 2 + line, boundaries.Above.AsSpan((stripe * 2 + line) * width, width), superres);
            }

            // A stripe ending one row above the plane's bottom repeats that row (lines_to_save 1).
            if (y1 < height)
            {
                for (int line = 0; line < 2; line++)
                {
                    int row = Math.Min(y1 + line, height - 1);
                    SaveRow(deblocked, row, boundaries.Below.AsSpan((stripe * 2 + line) * width, width), superres);
                }
            }
        }

        return boundaries;
    }

    private static void SaveRow(Av1Plane deblocked, int row, Span<ushort> destination, SuperResolution? superres)
    {
        if (superres is null)
            deblocked.Samples.AsSpan(row * deblocked.Width, destination.Length).CopyTo(destination);
        else
            superres.UpscaleRow(deblocked, row, destination);
    }

    // Filters each plane with a restoration type: frame holds the planes at their final size, filtered into new
    // planes; a plane without restoration is returned as it is.
    internal static Av1Plane[] Apply(
        Av1Plane[] frame,
        RestorationPlane?[] restoration,
        StripeBoundaries?[] boundaries,
        int subX,
        int subY,
        CancellationToken cancellationToken,
        int threads = 1
    )
    {
        var result = new Av1Plane[frame.Length];
        for (int p = 0; p < frame.Length; p++)
        {
            RestorationPlane? info = restoration[p];
            if (info is null || info.FrameType == RestorationType.None)
            {
                result[p] = frame[p];
                continue;
            }

            int ssX = p == 0 ? 0 : subX;
            int ssY = p == 0 ? 0 : subY;
            var output = new Av1Plane(frame[p].Width, frame[p].Height, frame[p].BitDepth);
            FilterPlane(frame[p], output, info, boundaries[p]!, p, ssX, ssY, threads, cancellationToken);
            result[p] = output;
        }

        return result;
    }

    // foreach_rest_unit_in_plane and av1_foreach_rest_unit_in_row: units of UnitSize (the last of a row or column up
    // to 1.5 times that), each but the first row moved up by the stripe offset so units start on stripe boundaries.
    private static void FilterPlane(
        Av1Plane source,
        Av1Plane output,
        RestorationPlane info,
        StripeBoundaries boundaries,
        int plane,
        int ssX,
        int ssY,
        int threads,
        CancellationToken cancellationToken
    )
    {
        int width = source.Width;
        int height = source.Height;
        int unitSize = info.UnitSize;
        int extended = unitSize * 3 / 2;
        int offset = StripeOffset >> ssY;

        // The last row of units is up to half as high again.
        int rows = info.VertUnits;
        Av1Rows.Run(rows, threads, static _ => new Scratch(), FilterRow);

        void FilterRow(Scratch scratch, int row)
        {
            int y0 = row * unitSize;
            RowHook?.Invoke(plane, row);
            AvifCheckpoints.Check(AvifCheckpoint.Restoration, row, cancellationToken);
            int unitHeight = row == rows - 1 ? height - y0 : unitSize;
            int vStart = Math.Max(0, y0 - offset);
            int vEnd = y0 + unitHeight;
            if (vEnd < height)
                vEnd -= offset;
            int column = 0;
            for (int x0 = 0; x0 < width; column++)
            {
                int unitWidth = width - x0 < extended ? width - x0 : unitSize;
                int unit = row * info.HorzUnits + column;
                var limits = new UnitLimits(x0, x0 + unitWidth, vStart, vEnd);
                FilterUnit(source, output, info, unit, boundaries, limits, ssY, scratch);
                x0 += unitWidth;
            }
        }
    }

    // RestorationTileLimits.
    private readonly record struct UnitLimits(int HStart, int HEnd, int VStart, int VEnd);

    // av1_loop_restoration_filter_unit: a unit without restoration is copied; any other is filtered stripe by stripe,
    // each stripe's context rows built in the scratch input (setup_processing_stripe_boundary).
    private static void FilterUnit(
        Av1Plane source,
        Av1Plane output,
        RestorationPlane info,
        int unit,
        StripeBoundaries boundaries,
        UnitLimits limits,
        int ssY,
        Scratch scratch
    )
    {
        int unitWidth = limits.HEnd - limits.HStart;
        int unitHeight = limits.VEnd - limits.VStart;
        int type = info.Types[unit];
        if (type == RestorationType.None)
        {
            for (int y = limits.VStart; y < limits.VEnd; y++)
            {
                source
                    .Samples.AsSpan(y * source.Width + limits.HStart, unitWidth)
                    .CopyTo(output.Samples.AsSpan(y * output.Width + limits.HStart, unitWidth));
            }

            return;
        }

        int fullStripe = StripeHeight >> ssY;
        int offset = StripeOffset >> ssY;
        for (int i = 0; i < unitHeight; )
        {
            int vStart = limits.VStart + i;
            bool first = vStart == 0;
            bool copyAbove = !first;
            bool copyBelow = vStart + fullStripe - (first ? offset : 0) < source.Height;
            int stripe = (vStart + offset) / fullStripe;
            int nominal = fullStripe - (stripe == 0 ? offset : 0);
            int stripeHeight = Math.Min(nominal, limits.VEnd - vStart);

            int inputWidth = unitWidth + 2 * Border;
            Span<ushort> input = scratch.Input(inputWidth * (stripeHeight + 2 * Border));
            for (int y = -Border; y < stripeHeight + Border; y++)
            {
                Span<ushort> line = input.Slice((y + Border) * inputWidth, inputWidth);
                if (y < 0 && copyAbove)
                    BoundaryLine(boundaries.Above, boundaries.Width, stripe * 2 + Math.Max(y + 2, 0), limits.HStart, line);
                else if (y >= stripeHeight && copyBelow)
                    BoundaryLine(
                        boundaries.Below,
                        boundaries.Width,
                        stripe * 2 + Math.Min(y - stripeHeight, 1),
                        limits.HStart,
                        line
                    );
                else
                    FrameLine(source, Math.Clamp(vStart + y, 0, source.Height - 1), limits.HStart, line);
            }

            int destination = vStart * output.Width + limits.HStart;
            int depth = source.BitDepth;
            if (type == RestorationType.Wiener)
            {
                ReadOnlySpan<short> taps = info.Wiener.AsSpan(
                    unit * 2 * RestorationPlane.WienerTaps,
                    2 * RestorationPlane.WienerTaps
                );
                RestorationSimd.Wiener(
                    input,
                    inputWidth,
                    unitWidth,
                    stripeHeight,
                    taps[..RestorationPlane.WienerTaps],
                    taps[RestorationPlane.WienerTaps..],
                    scratch.Wiener(unitWidth * (stripeHeight + 2 * Border)),
                    output.Samples,
                    destination,
                    output.Width,
                    depth
                );
            }
            else
            {
                int set = info.SgrSets[unit];
                RestorationSimd.SelfGuided(
                    input,
                    inputWidth,
                    unitWidth,
                    stripeHeight,
                    set,
                    info.SgrProjections[unit * 2],
                    info.SgrProjections[unit * 2 + 1],
                    scratch,
                    output.Samples,
                    destination,
                    output.Width,
                    depth
                );
            }

            i += stripeHeight;
        }
    }

    // A frame row from column hStart - 3 on, the plane's edge samples repeated past its sides (av1_extend_frame).
    private static void FrameLine(Av1Plane plane, int row, int hStart, Span<ushort> line)
    {
        ReadOnlySpan<ushort> samples = plane.Samples.AsSpan(row * plane.Width, plane.Width);
        FillClamped(samples, hStart - Border, line);
    }

    // A saved boundary row from column hStart - 3 on, its edge samples repeated (extend_lines).
    private static void BoundaryLine(ushort[] rows, int width, int index, int hStart, Span<ushort> line) =>
        FillClamped(rows.AsSpan(index * width, width), hStart - Border, line);

    private static void FillClamped(ReadOnlySpan<ushort> samples, int start, Span<ushort> line)
    {
        int first = Math.Max(0, -start);
        int end = Math.Min(line.Length, samples.Length - start);
        line[..first].Fill(samples[0]);
        samples.Slice(start + first, end - first).CopyTo(line[first..]);
        line[end..].Fill(samples[^1]);
    }

    // The per-call buffers the filters reuse across units.
    internal sealed class Scratch
    {
        private ushort[] _input = [];
        private ushort[] _wiener = [];
        private int[] _sums = [];

        internal Span<ushort> Input(int length) => Grow(ref _input, length).AsSpan(0, length);

        internal Span<ushort> Wiener(int length) => Grow(ref _wiener, length).AsSpan(0, length);

        internal Span<int> Ints(int length) => Grow(ref _sums, length).AsSpan(0, length);

        private static T[] Grow<T>(ref T[] buffer, int length)
            where T : unmanaged
        {
            if (buffer.Length < length)
                buffer = AllocationHook.Allocate<T>(length);
            return buffer;
        }
    }
}
