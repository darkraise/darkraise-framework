using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Video.Vp9;

/// <summary>Makes blocks from other pictures.</summary>
/// <remarks>After vp9_decodeframe.c, vp9_scale.c and vpx_dsp/vpx_convolve.c of libvpx 1.15.0 (BSD-3-Clause).</remarks>
internal sealed class Vp9Motion
{
    private const int Taps = 8,
        // The most rows and columns a block of 64 x 64 is made from: twice as many, and those the filter needs besides.
        Most = 136,
        Stride = Most + 24;

    private readonly ushort[] _fetched = new ushort[Stride * Most + 64];
    private readonly ushort[] _between = new ushort[Stride * Most + 64];

    /// <summary>Makes the part of a block in one plane.</summary>
    internal void Make(
        Vp9Frame frame,
        in Vp9Block block,
        in Vp9Tile.Part part,
        int row,
        int column,
        int acrossShift,
        int downShift
    )
    {
        for (int i = 0; i < (block.HasTwo ? 2 : 1); i++)
        {
            Vp9Reference reference = frame.References[i == 0 ? block.First : block.Second]!;
            if (block.Size >= Vp9Sizes.Smallest)
            {
                Make(
                    frame,
                    reference,
                    block,
                    part,
                    0,
                    0,
                    4 * part.Width,
                    4 * part.Height,
                    block.Vectors[6 + i],
                    row,
                    column,
                    acrossShift,
                    downShift,
                    i > 0
                );
                continue;
            }

            int number = 0;
            for (int y = 0; y < part.Height; y++)
            {
                for (int x = 0; x < part.Width; x++, number++)
                {
                    Vector vector = VectorOf(block, i, number, acrossShift, downShift);
                    Make(frame, reference, block, part, 4 * x, 4 * y, 4, 4, vector, row, column, acrossShift, downShift, i > 0);
                }
            }
        }
    }

    // Where colours have fewer samples, a block of them stands for several of the brightness, whose vectors are mixed. That the
    // second of two on each other takes those of the parts 1 and 2 is how the format is defined by its decoder.
    private static Vector VectorOf(in Vp9Block block, int picture, int part, int acrossShift, int downShift)
    {
        ReadOnlySpan<Vector> all = block.Vectors;
        if (acrossShift == 0 && downShift == 0)
            return all[2 * part + picture];
        if (acrossShift != 0 && downShift != 0)
        {
            (Vector a, Vector b, Vector c, Vector d) = (all[picture], all[2 + picture], all[4 + picture], all[6 + picture]);
            return new Vector(Quarter(a.X + b.X + c.X + d.X), Quarter(a.Y + b.Y + c.Y + d.Y));
        }

        (Vector first, Vector second) = (all[2 * part + picture], all[2 * (part + (acrossShift != 0 ? 1 : 2)) + picture]);
        return new Vector(Half(first.X + second.X), Half(first.Y + second.Y));

        static short Quarter(int value) => (short)((value < 0 ? value - 2 : value + 2) / 4);

        static short Half(int value) => (short)((value < 0 ? value - 1 : value + 1) / 2);
    }

    private void Make(
        Vp9Frame frame,
        Vp9Reference reference,
        in Vp9Block block,
        in Vp9Tile.Part part,
        int x,
        int y,
        int width,
        int height,
        Vector vector,
        int row,
        int column,
        int acrossShift,
        int downShift,
        bool isSecond
    )
    {
        int plane = part.Plane,
            most = (1 << reference.Format.Depth) - 1;
        Vp9Header header = frame.Header;
        Picture<ushort> picture = frame.Picture;
        int stride = picture.Sizes[plane].Width;
        Span<ushort> to = picture.Planes[plane].AsSpan((part.Y + y) * stride + part.X + x);
        ReadOnlySpan<short> kernels = Vp9Tables.Kernels.Slice(block.Filter * 16 * Taps, 16 * Taps);
        int planeWidth = reference.Width + acrossShift >> acrossShift,
            planeHeight = reference.Height + downShift >> downShift,
            left = part.X + x,
            top = part.Y + y,
            across = vector.X * (2 >> acrossShift),
            down = vector.Y * (2 >> downShift);
        if (reference.Width == header.Width && reference.Height == header.Height)
        {
            left += across >> 4;
            top += down >> 4;
            Move(
                reference,
                plane,
                planeWidth,
                planeHeight,
                left,
                top,
                width,
                height,
                kernels.Slice((across & 15) * Taps, Taps),
                kernels.Slice((down & 15) * Taps, Taps),
                (across & 15) != 0,
                (down & 15) != 0,
                to,
                stride,
                isSecond,
                most
            );
            return;
        }

        // How far a vector may lead beyond the picture is counted from the whole block.
        int blockWidth = 4 * part.Width,
            blockHeight = 4 * part.Height,
            units = Math.Max(1 << Vp9Sizes.Widths[block.Size] >> 1, 1),
            unitsDown = Math.Max(1 << Vp9Sizes.Heights[block.Size] >> 1, 1);
        across = Math.Clamp(
            across,
            -(column * 64) * (2 >> acrossShift) - (4 + blockWidth << 4),
            (header.Columns - units - column) * 64 * (2 >> acrossShift) + (4 + blockWidth << 4) - 16
        );
        down = Math.Clamp(
            down,
            -(row * 64) * (2 >> downShift) - (4 + blockHeight << 4),
            (header.Rows - unitsDown - row) * 64 * (2 >> downShift) + (4 + blockHeight << 4) - 16
        );
        int scaleAcross = (reference.Width << 14) / header.Width,
            scaleDown = (reference.Height << 14) / header.Height;
        across = Scale(across, scaleAcross) + (Scale(column * 8 + x << 4, scaleAcross) & 15);
        down = Scale(down, scaleDown) + (Scale(row * 8 + y << 4, scaleDown) & 15);
        left = Scale(left, scaleAcross) + (across >> 4);
        top = Scale(top, scaleDown) + (down >> 4);
        Resize(
            reference,
            plane,
            planeWidth,
            planeHeight,
            left,
            top,
            width,
            height,
            kernels,
            across & 15,
            down & 15,
            Scale(16, scaleAcross),
            Scale(16, scaleDown),
            to,
            stride,
            isSecond,
            most
        );

        static int Scale(int value, int scale) => (int)((long)value * scale >> 14);
    }

    private void Move(
        Vp9Reference reference,
        int plane,
        int planeWidth,
        int planeHeight,
        int left,
        int top,
        int width,
        int height,
        ReadOnlySpan<short> across,
        ReadOnlySpan<short> down,
        bool isAcross,
        bool isDown,
        Span<ushort> to,
        int stride,
        bool isSecond,
        int most
    )
    {
        ushort[] from = reference.Picture.Planes[plane];
        int fromStride = reference.Picture.Sizes[plane].Width,
            at = top * fromStride + left;
        if (left < 3 || top < 3 || left + width + 4 > planeWidth || top + height + 4 > planeHeight)
        {
            Fetch(from, fromStride, planeWidth, planeHeight, left - 3, top - 3, width + 7, height + 7);
            (from, fromStride, at) = (_fetched, Stride, 3 * Stride + 3);
        }

        if (isAcross && isDown)
        {
            Filter(from, at - 3 * fromStride, fromStride, 1, _between, 0, Stride, width, height + 7, across, false, most);
            Filter(_between, 3 * Stride, Stride, Stride, to, 0, stride, width, height, down, isSecond, most);
        }
        else if (isAcross || isDown)
        {
            Filter(
                from,
                at,
                fromStride,
                isAcross ? 1 : fromStride,
                to,
                0,
                stride,
                width,
                height,
                isAcross ? across : down,
                isSecond,
                most
            );
        }
        else
        {
            Copy(from.AsSpan(at), fromStride, to, stride, width, height, isSecond);
        }
    }

    private void Resize(
        Vp9Reference reference,
        int plane,
        int planeWidth,
        int planeHeight,
        int left,
        int top,
        int width,
        int height,
        ReadOnlySpan<short> kernels,
        int firstAcross,
        int firstDown,
        int stepAcross,
        int stepDown,
        Span<ushort> to,
        int stride,
        bool isSecond,
        int most
    )
    {
        int rows = ((height - 1) * stepDown + firstDown >> 4) + Taps,
            columns = ((width - 1) * stepAcross + firstAcross >> 4) + Taps;
        Fetch(
            reference.Picture.Planes[plane],
            reference.Picture.Sizes[plane].Width,
            planeWidth,
            planeHeight,
            left - 3,
            top - 3,
            columns,
            rows
        );
        for (int row = 0; row < rows; row++)
        {
            ReadOnlySpan<ushort> from = _fetched.AsSpan(row * Stride, columns);
            Span<ushort> line = _between.AsSpan(row * Stride, width);
            for (int i = 0, at = firstAcross; i < width; i++, at += stepAcross)
            {
                ReadOnlySpan<short> kernel = kernels.Slice((at & 15) * Taps, Taps);
                ReadOnlySpan<ushort> own = from.Slice(at >> 4, Taps);
                int sum = 64;
                for (int k = 0; k < Taps; k++)
                    sum += own[k] * kernel[k];
                line[i] = (ushort)Math.Clamp(sum >> 7, 0, most);
            }
        }

        for (int row = 0, at = firstDown; row < height; row++, at += stepDown)
        {
            ReadOnlySpan<short> kernel = kernels.Slice((at & 15) * Taps, Taps);
            ReadOnlySpan<ushort> from = _between.AsSpan((at >> 4) * Stride, Taps * Stride);
            Span<ushort> line = to.Slice(row * stride, width);
            for (int i = 0; i < width; i++)
            {
                int sum = 64;
                for (int k = 0; k < Taps; k++)
                    sum += from[k * Stride + i] * kernel[k];
                int sample = Math.Clamp(sum >> 7, 0, most);
                line[i] = (ushort)(isSecond ? line[i] + sample + 1 >> 1 : sample);
            }
        }
    }

    // Copies samples, and beyond the picture those at its edges.
    private void Fetch(ushort[] from, int stride, int planeWidth, int planeHeight, int left, int top, int width, int height)
    {
        int before = Math.Clamp(-left, 0, width),
            within = Math.Clamp(planeWidth - left, 0, width) - before;
        for (int row = 0; row < height; row++)
        {
            int own = Math.Clamp(top + row, 0, planeHeight - 1) * stride;
            Span<ushort> line = _fetched.AsSpan(row * Stride, width);
            if (within <= 0)
            {
                line.Fill(from[own + (left < 0 ? 0 : planeWidth - 1)]);
                continue;
            }

            line[..before].Fill(from[own]);
            from.AsSpan(own + left + before, within).CopyTo(line[before..]);
            line[(before + within)..].Fill(from[own + planeWidth - 1]);
        }
    }

    internal static void Copy(
        ReadOnlySpan<ushort> from,
        int fromStride,
        Span<ushort> to,
        int stride,
        int width,
        int height,
        bool isSecond
    )
    {
        for (int row = 0; row < height; row++)
        {
            ReadOnlySpan<ushort> line = from.Slice(row * fromStride, width);
            Span<ushort> own = to.Slice(row * stride, width);
            if (!isSecond)
            {
                line.CopyTo(own);
                continue;
            }

            int i = 0;
            for (; i <= width - 8; i += 8)
                Mean(Vector128.Create(own[i..]), Vector128.Create(line[i..])).CopyTo(own[i..]);
            for (; i < width; i++)
                own[i] = (ushort)(own[i] + line[i] + 1 >> 1);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Mean(Vector128<ushort> a, Vector128<ushort> b) => a + b + Vector128<ushort>.One >>> 1;

    /// <summary>Mixes each sample with the three before it and the four behind it, across or down.</summary>
    /// <param name="from">What is read; behind what is needed there are 64 samples more.</param>
    /// <param name="at">Where the first sample is.</param>
    /// <param name="fromStride">How far the next row is.</param>
    /// <param name="step">How far the next of the samples is that are mixed.</param>
    /// <param name="to">Where the results go.</param>
    /// <param name="first">Where the first one goes.</param>
    /// <param name="stride">How far the next row is there.</param>
    /// <param name="width">4, or a multiple of 8.</param>
    /// <param name="height">How many rows there are.</param>
    /// <param name="kernel">How much each counts, of 128.</param>
    /// <param name="isSecond">Whether the result is mixed with what is there.</param>
    /// <param name="most">The largest sample.</param>
    /// <param name="vectors">The widest vectors to use; the results are the same.</param>
    internal static void Filter(
        ReadOnlySpan<ushort> from,
        int at,
        int fromStride,
        int step,
        Span<ushort> to,
        int first,
        int stride,
        int width,
        int height,
        ReadOnlySpan<short> kernel,
        bool isSecond,
        int most,
        SimdWidth vectors = SimdWidth.V256
    )
    {
        // Everything below reads and writes only what these check.
        _ = from[at - 3 * step];
        _ = from[at + (height - 1) * fromStride + 4 * step + width - 1 + 15];
        _ = to[first + (height - 1) * stride + width - 1];
        kernel = kernel[..Taps];
        ref ushort source = ref Unsafe.Add(ref MemoryMarshal.GetReference(from), at - 3 * step);
        ref ushort target = ref Unsafe.Add(ref MemoryMarshal.GetReference(to), first);
        Vector128<short> a = Pair(kernel, 0),
            b = Pair(kernel, 2),
            c = Pair(kernel, 4),
            d = Pair(kernel, 6);
        if (width >= 16 && vectors == SimdWidth.V256 && Avx2.IsSupported)
        {
            FilterWide(ref source, fromStride, step, ref target, stride, width, height, a, b, c, d, isSecond, most);
            return;
        }

        for (int row = 0; row < height; row++)
        {
            for (int i = 0; i < width; i += 8)
            {
                ref ushort own = ref Unsafe.Add(ref source, row * fromStride + i);
                Vector128<int> lower = Vector128.Create(64),
                    upper = lower;
                Add(ref own, step, a, ref lower, ref upper);
                Add(ref Unsafe.Add(ref own, 2 * step), step, b, ref lower, ref upper);
                Add(ref Unsafe.Add(ref own, 4 * step), step, c, ref lower, ref upper);
                Add(ref Unsafe.Add(ref own, 6 * step), step, d, ref lower, ref upper);
                Vector128<ushort> sample = Vector128.Narrow(Limit(lower >> 7, most), Limit(upper >> 7, most));
                ref ushort result = ref Unsafe.Add(ref target, row * stride + i);
                if (width == 4)
                {
                    ref byte four = ref Unsafe.As<ushort, byte>(ref result);
                    if (isSecond)
                        sample = Mean(sample, Vector128.CreateScalar(Unsafe.ReadUnaligned<ulong>(ref four)).AsUInt16());
                    Unsafe.WriteUnaligned(ref four, sample.AsUInt64().ToScalar());
                    continue;
                }

                if (isSecond)
                    sample = Mean(sample, Vector128.LoadUnsafe(ref result));
                sample.StoreUnsafe(ref result);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Pair(ReadOnlySpan<short> kernel, int at) =>
        Vector128.Create((ushort)kernel[at] | (uint)(ushort)kernel[at + 1] << 16).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> Limit(Vector128<int> value, int most) =>
        Vector128.Min(Vector128.Max(value, Vector128<int>.Zero), Vector128.Create(most)).AsUInt32();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Add(ref ushort from, int step, Vector128<short> pair, ref Vector128<int> lower, ref Vector128<int> upper)
    {
        Vector128<ushort> a = Vector128.LoadUnsafe(ref from),
            b = Vector128.LoadUnsafe(ref Unsafe.Add(ref from, step));
        lower += SimdOps.MultiplyAddAdjacent(SampleVectors.ZipLower(a, b).AsInt16(), pair);
        upper += SimdOps.MultiplyAddAdjacent(SampleVectors.ZipUpper(a, b).AsInt16(), pair);
    }

    private static void FilterWide(
        ref ushort source,
        int fromStride,
        int step,
        ref ushort target,
        int stride,
        int width,
        int height,
        Vector128<short> first,
        Vector128<short> second,
        Vector128<short> third,
        Vector128<short> fourth,
        bool isSecond,
        int most
    )
    {
        Vector256<short> a = Vector256.Create(first, first),
            b = Vector256.Create(second, second),
            c = Vector256.Create(third, third),
            d = Vector256.Create(fourth, fourth);
        Vector256<ushort> limit = Vector256.Create((ushort)most);
        for (int row = 0; row < height; row++)
        {
            for (int i = 0; i < width; i += 16)
            {
                ref ushort own = ref Unsafe.Add(ref source, row * fromStride + i);
                Vector256<int> lower = Vector256.Create(64),
                    upper = lower;
                AddWide(ref own, step, a, ref lower, ref upper);
                AddWide(ref Unsafe.Add(ref own, 2 * step), step, b, ref lower, ref upper);
                AddWide(ref Unsafe.Add(ref own, 4 * step), step, c, ref lower, ref upper);
                AddWide(ref Unsafe.Add(ref own, 6 * step), step, d, ref lower, ref upper);
                Vector256<ushort> sample = Vector256.Min(Avx2.PackUnsignedSaturate(lower >> 7, upper >> 7), limit);
                ref ushort result = ref Unsafe.Add(ref target, row * stride + i);
                if (isSecond)
                    sample = Avx2.Average(sample, Vector256.LoadUnsafe(ref result));
                sample.StoreUnsafe(ref result);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AddWide(
        ref ushort from,
        int step,
        Vector256<short> pair,
        ref Vector256<int> lower,
        ref Vector256<int> upper
    )
    {
        Vector256<ushort> a = Vector256.LoadUnsafe(ref from),
            b = Vector256.LoadUnsafe(ref Unsafe.Add(ref from, step));
        lower += Avx2.MultiplyAddAdjacent(Avx2.UnpackLow(a, b).AsInt16(), pair);
        upper += Avx2.MultiplyAddAdjacent(Avx2.UnpackHigh(a, b).AsInt16(), pair);
    }
}
