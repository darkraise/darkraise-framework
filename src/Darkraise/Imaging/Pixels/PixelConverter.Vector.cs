using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Pixels;

// Vector paths for three kinds of pair; every other pair takes the scalar path from all three entry points.
// - Shuffle: 8-bit gray or RGB(A) to 8-bit RGB(A), straight or no alpha. A 128-bit lane holds four pixels of up to
//   four channels, so one byte shuffle reorders, replicates gray or drops alpha, and an OR fills a missing alpha. Each
//   lane stores 16 bytes from its first pixel; bytes past its four pixels are rewritten by the next lane or the tail.
// - Widen and Narrow: one layout at 8 and 16 bits. Widening is v * 257; narrowing is SampleDepth's
//   (v * 255 + 32767) / 65535 as (t + (t >> 16) + 1) >> 16, which equals it for every 16-bit v.
public static partial class PixelConverter
{
    private enum VectorKind
    {
        Scalar,
        Shuffle,
        Widen,
        Narrow,
    }

    internal static void ConvertRowsV128(
        PixelFormat from,
        ReadOnlySpan<byte> source,
        int sourceStride,
        PixelFormat to,
        Span<byte> destination,
        int destinationStride,
        int width,
        int rows
    )
    {
        if (!Check(from, source, sourceStride, to, destination, destinationStride, width, rows))
        {
            return;
        }

        int sourceRow = from.MinStride(0, width);
        int destinationRow = to.MinStride(0, width);
        switch (KindOf(from, to))
        {
            case VectorKind.Shuffle:
                (Vector128<byte> indices, Vector128<byte> alpha) = ShufflePattern(from, to);
                for (int y = 0; y < rows; y++)
                {
                    Shuffle128(
                        source.Slice(y * sourceStride, sourceRow),
                        from.ChannelCount,
                        destination.Slice(y * destinationStride, destinationRow),
                        to.ChannelCount,
                        indices,
                        alpha
                    );
                }

                break;
            case VectorKind.Widen:
                for (int y = 0; y < rows; y++)
                {
                    Widen128(source.Slice(y * sourceStride, sourceRow), destination.Slice(y * destinationStride, destinationRow));
                }

                break;
            case VectorKind.Narrow:
                for (int y = 0; y < rows; y++)
                {
                    Narrow128(
                        source.Slice(y * sourceStride, sourceRow),
                        destination.Slice(y * destinationStride, destinationRow)
                    );
                }

                break;
            default:
                ConvertScalar(from, source, sourceStride, to, destination, destinationStride, width, rows);
                break;
        }
    }

    internal static void ConvertRowsV256(
        PixelFormat from,
        ReadOnlySpan<byte> source,
        int sourceStride,
        PixelFormat to,
        Span<byte> destination,
        int destinationStride,
        int width,
        int rows
    )
    {
        if (!Check(from, source, sourceStride, to, destination, destinationStride, width, rows))
        {
            return;
        }

        int sourceRow = from.MinStride(0, width);
        int destinationRow = to.MinStride(0, width);
        switch (KindOf(from, to))
        {
            case VectorKind.Shuffle:
                (Vector128<byte> indices, Vector128<byte> alpha) = ShufflePattern(from, to);
                Vector256<byte> indices256 = Vector256.Create(indices, indices);
                Vector256<byte> alpha256 = Vector256.Create(alpha, alpha);
                for (int y = 0; y < rows; y++)
                {
                    Shuffle256(
                        source.Slice(y * sourceStride, sourceRow),
                        from.ChannelCount,
                        destination.Slice(y * destinationStride, destinationRow),
                        to.ChannelCount,
                        indices256,
                        alpha256
                    );
                }

                break;
            case VectorKind.Widen:
                for (int y = 0; y < rows; y++)
                {
                    Widen256(source.Slice(y * sourceStride, sourceRow), destination.Slice(y * destinationStride, destinationRow));
                }

                break;
            case VectorKind.Narrow:
                for (int y = 0; y < rows; y++)
                {
                    Narrow256(
                        source.Slice(y * sourceStride, sourceRow),
                        destination.Slice(y * destinationStride, destinationRow)
                    );
                }

                break;
            default:
                ConvertScalar(from, source, sourceStride, to, destination, destinationStride, width, rows);
                break;
        }
    }

    private static VectorKind KindOf(PixelFormat from, PixelFormat to)
    {
        if (
            from.SampleType == SampleType.UInt8
            && to.SampleType == SampleType.UInt8
            && to.ColorModel == ColorModel.Rgb
            && from.ColorModel is ColorModel.Gray or ColorModel.Rgb
            && from.AlphaMode != AlphaMode.Premultiplied
            && to.AlphaMode != AlphaMode.Premultiplied
        )
        {
            return VectorKind.Shuffle;
        }

        bool sameLayout =
            from.ColorModel == to.ColorModel
            && from.AlphaMode == to.AlphaMode
            && from.ChannelOrder == to.ChannelOrder
            && from.AlphaFirst == to.AlphaFirst
            && from.Inverted == to.Inverted;
        return (sameLayout, from.SampleType, to.SampleType) switch
        {
            (true, SampleType.UInt8, SampleType.UInt16) => VectorKind.Widen,
            (true, SampleType.UInt16, SampleType.UInt8) => VectorKind.Narrow,
            _ => VectorKind.Scalar,
        };
    }

    // Byte indices and the alpha fill for one 128-bit lane of four pixels; 0x80 selects zero.
    private static (Vector128<byte> Indices, Vector128<byte> Alpha) ShufflePattern(PixelFormat from, PixelFormat to)
    {
        Channels s = Channels.Of(from);
        Channels t = Channels.Of(to);
        Span<byte> indices = stackalloc byte[16];
        Span<byte> alpha = stackalloc byte[16];
        indices.Fill(0x80);
        alpha.Clear();
        for (int i = 0; i < 4; i++)
        {
            int p = i * s.Count;
            int q = i * t.Count;
            indices[q + t.Red] = (byte)(p + s.Red);
            indices[q + t.Green] = (byte)(p + s.Green);
            indices[q + t.Blue] = (byte)(p + s.Blue);
            if (t.Alpha >= 0)
            {
                if (s.Alpha >= 0)
                {
                    indices[q + t.Alpha] = (byte)(p + s.Alpha);
                }
                else
                {
                    alpha[q + t.Alpha] = byte.MaxValue;
                }
            }
        }

        return (Vector128.Create<byte>(indices), Vector128.Create<byte>(alpha));
    }

    private static void Shuffle128(
        ReadOnlySpan<byte> line,
        int sourcePixel,
        Span<byte> output,
        int targetPixel,
        Vector128<byte> indices,
        Vector128<byte> alpha
    )
    {
        int x = 0;
        for (; (x * sourcePixel) + 16 <= line.Length && (x * targetPixel) + 16 <= output.Length; x += 4)
        {
            Vector128<byte> pixels = Vector128.Create(line.Slice(x * sourcePixel, 16));
            (SimdOps.Shuffle(pixels, indices) | alpha).CopyTo(output.Slice(x * targetPixel, 16));
        }

        ShuffleTail(line[(x * sourcePixel)..], sourcePixel, output[(x * targetPixel)..], targetPixel, indices, alpha);
    }

    private static void Shuffle256(
        ReadOnlySpan<byte> line,
        int sourcePixel,
        Span<byte> output,
        int targetPixel,
        Vector256<byte> indices,
        Vector256<byte> alpha
    )
    {
        int x = 0;
        if (sourcePixel <= 2 && targetPixel == 4)
        {
            // Eight pixels lie in the 16 bytes that both lanes take; the upper one starts at the fifth.
            Vector256<byte> second = Vector256.Create(Vector128<byte>.Zero, Vector128.Create((byte)(4 * sourcePixel)));
            for (; (x * sourcePixel) + 16 <= line.Length && (x * 4) + 32 <= output.Length; x += 8)
            {
                Vector256<byte> pixels = Vector256.Create(Vector128.Create(line.Slice(x * sourcePixel, 16)));
                (SimdOps.Shuffle(pixels, indices + second) | alpha).CopyTo(output.Slice(x * 4, 32));
            }
        }
        for (; ((x + 4) * sourcePixel) + 16 <= line.Length && ((x + 4) * targetPixel) + 16 <= output.Length; x += 8)
        {
            Vector256<byte> pixels = Vector256.Create(
                Vector128.Create(line.Slice(x * sourcePixel, 16)),
                Vector128.Create(line.Slice((x + 4) * sourcePixel, 16))
            );
            Vector256<byte> shuffled = SimdOps.Shuffle(pixels, indices) | alpha;
            shuffled.GetLower().CopyTo(output.Slice(x * targetPixel, 16));
            shuffled.GetUpper().CopyTo(output.Slice((x + 4) * targetPixel, 16));
        }

        ShuffleTail(
            line[(x * sourcePixel)..],
            sourcePixel,
            output[(x * targetPixel)..],
            targetPixel,
            indices.GetLower(),
            alpha.GetLower()
        );
    }

    // The last pixels of a row, four at a time through a block that holds a whole vector.
    private static void ShuffleTail(
        ReadOnlySpan<byte> line,
        int sourcePixel,
        Span<byte> output,
        int targetPixel,
        Vector128<byte> indices,
        Vector128<byte> alpha
    )
    {
        Span<byte> block = stackalloc byte[16];
        while (line.Length > 0)
        {
            int count = Math.Min(4, line.Length / sourcePixel);
            line[..(count * sourcePixel)].CopyTo(block);
            (SimdOps.Shuffle(Vector128.Create<byte>(block), indices) | alpha).CopyTo(block);
            block[..(count * targetPixel)].CopyTo(output);
            line = line[(count * sourcePixel)..];
            output = output[(count * targetPixel)..];
        }
    }

    private static void Widen128(ReadOnlySpan<byte> line, Span<byte> output)
    {
        int i = 0;
        for (; i + 16 <= line.Length; i += 16)
        {
            (Vector128<ushort> low, Vector128<ushort> high) = Vector128.Widen(Vector128.Create(line.Slice(i, 16)));
            (low * (ushort)257).AsByte().CopyTo(output.Slice(i * 2, 16));
            (high * (ushort)257).AsByte().CopyTo(output.Slice((i * 2) + 16, 16));
        }

        WidenTail(line, output, i);
    }

    private static void Widen256(ReadOnlySpan<byte> line, Span<byte> output)
    {
        int i = 0;
        for (; i + 32 <= line.Length; i += 32)
        {
            (Vector256<ushort> low, Vector256<ushort> high) = Vector256.Widen(Vector256.Create(line.Slice(i, 32)));
            (low * (ushort)257).AsByte().CopyTo(output.Slice(i * 2, 32));
            (high * (ushort)257).AsByte().CopyTo(output.Slice((i * 2) + 32, 32));
        }

        WidenTail(line, output, i);
    }

    private static void WidenTail(ReadOnlySpan<byte> line, Span<byte> output, int i)
    {
        for (; i < line.Length; i++)
        {
            ushort wide = SampleDepth.Expand8To16(line[i]);
            MemoryMarshal.Write(output.Slice(i * 2, 2), in wide);
        }
    }

    private static void Narrow128(ReadOnlySpan<byte> line, Span<byte> output)
    {
        int i = 0;
        for (; (i + 16) * 2 <= line.Length; i += 16)
        {
            Vector128<ushort> first = Vector128.Create(line.Slice(i * 2, 16)).AsUInt16();
            Vector128<ushort> second = Vector128.Create(line.Slice((i * 2) + 16, 16)).AsUInt16();
            Vector128.Narrow(Reduce(first), Reduce(second)).CopyTo(output.Slice(i, 16));
        }

        NarrowTail(line, output, i);
    }

    private static void Narrow256(ReadOnlySpan<byte> line, Span<byte> output)
    {
        int i = 0;
        for (; (i + 32) * 2 <= line.Length; i += 32)
        {
            Vector256<ushort> first = Vector256.Create(line.Slice(i * 2, 32)).AsUInt16();
            Vector256<ushort> second = Vector256.Create(line.Slice((i * 2) + 32, 32)).AsUInt16();
            Vector256.Narrow(Reduce(first), Reduce(second)).CopyTo(output.Slice(i, 32));
        }

        NarrowTail(line, output, i);
    }

    private static void NarrowTail(ReadOnlySpan<byte> line, Span<byte> output, int i)
    {
        for (; i < output.Length; i++)
        {
            output[i] = SampleDepth.Reduce16To8(MemoryMarshal.Read<ushort>(line.Slice(i * 2, 2)));
        }
    }

    private static Vector128<ushort> Reduce(Vector128<ushort> samples)
    {
        (Vector128<uint> low, Vector128<uint> high) = Vector128.Widen(samples);
        return Vector128.Narrow(Reduce(low), Reduce(high));
    }

    private static Vector256<ushort> Reduce(Vector256<ushort> samples)
    {
        (Vector256<uint> low, Vector256<uint> high) = Vector256.Widen(samples);
        return Vector256.Narrow(Reduce(low), Reduce(high));
    }

    private static Vector128<uint> Reduce(Vector128<uint> v)
    {
        Vector128<uint> t = (v * 255u) + Vector128.Create(32767u);
        return (t + (t >> 16) + Vector128<uint>.One) >> 16;
    }

    private static Vector256<uint> Reduce(Vector256<uint> v)
    {
        Vector256<uint> t = (v * 255u) + Vector256.Create(32767u);
        return (t + (t >> 16) + Vector256<uint>.One) >> 16;
    }
}
