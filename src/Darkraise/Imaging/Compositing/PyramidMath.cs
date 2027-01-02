using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Compositing;

public static class PyramidMath
{
    // Box-average a 256² source tile into the 128² quadrant (qx,qy) of a 256² destination. Colour is
    // straight alpha, so each pixel's colour counts by its alpha; where the four alphas are equal, that is
    // the plain average, which every fast path below computes. A transparent box keeps the colour of its pixels.
    // Deterministic — integer results are bit-identical across runs (doc 01 §Determinism), and the
    // wide 8-bit BGRA path below computes the same integer expression as the scalar loops here.
    public static void Downsample2x2(ReadOnlySpan<byte> src, Span<byte> dst, int qx, int qy, TileFormat format) =>
        Downsample2x2(src, dst, qx, qy, format, SimdSupport.Detected);

    internal static void Downsample2x2(ReadOnlySpan<byte> src, Span<byte> dst, int qx, int qy, TileFormat format, SimdWidth width)
    {
        const int S = TileFormat.TileSize; // 256
        bool wide = format.Depth == PixelDepth.Unorm16;
        if (format.Channels == TileChannels.Alpha)
        {
            if (wide)
                AverageCoverage(MemoryMarshal.Cast<byte, ushort>(src), MemoryMarshal.Cast<byte, ushort>(dst), qx, qy);
            else
                AverageCoverage(src, dst, qx, qy);
        }
        else if (wide)
        {
            var s16 = MemoryMarshal.Cast<byte, ushort>(src);
            var d16 = MemoryMarshal.Cast<byte, ushort>(dst);
            for (int dy = 0; dy < S / 2; dy++)
                AverageWideColor(s16, d16, qx, qy, dy);
        }
        else if (width == SimdWidth.V256)
            Downsample8Bgra(src, dst, qx, qy);
        else if (width == SimdWidth.V128)
            Downsample8Bgra128(src, dst, qx, qy);
        else
            for (int dy = 0; dy < S / 2; dy++)
                AverageColor(src, dst, qx, qy, dy, 0, S / 2);
    }

    private static void AverageCoverage<T>(ReadOnlySpan<T> src, Span<T> dst, int qx, int qy)
        where T : unmanaged, IBinaryInteger<T>
    {
        const int S = TileFormat.TileSize;
        for (int dy = 0; dy < S / 2; dy++)
        for (int dx = 0; dx < S / 2; dx++)
        {
            int so = (2 * dy * S) + (2 * dx);
            int sum =
                int.CreateTruncating(src[so])
                + int.CreateTruncating(src[so + 1])
                + int.CreateTruncating(src[so + S])
                + int.CreateTruncating(src[so + S + 1]);
            dst[(((qy * (S / 2)) + dy) * S) + (qx * (S / 2)) + dx] = T.CreateTruncating((sum + 2) / 4);
        }
    }

    // One row of 16-bit pixels, each as one number: where the four alphas are equal, two channels are summed at a
    // time in the halves of one.
    private static void AverageWideColor(ReadOnlySpan<ushort> src, Span<ushort> dst, int qx, int qy, int dy)
    {
        const int S = TileFormat.TileSize;
        const ulong Halves = 0x0000_FFFF_0000_FFFF,
            Rounding = 0x0000_0002_0000_0002;
        var pixels = MemoryMarshal.Cast<ushort, ulong>(src);
        var top = pixels.Slice(2 * dy * S, S);
        var bottom = pixels.Slice(((2 * dy) + 1) * S, S);
        var row = MemoryMarshal.Cast<ushort, ulong>(dst).Slice((((qy * (S / 2)) + dy) * S) + (qx * (S / 2)), S / 2);
        for (int dx = 0; dx < row.Length; dx++)
        {
            ulong a = top[2 * dx],
                b = top[(2 * dx) + 1],
                c = bottom[2 * dx],
                d = bottom[(2 * dx) + 1];
            if (((a ^ b) | (a ^ c) | (a ^ d)) >> 48 != 0)
            {
                AverageColor(src, dst, qx, qy, dy, dx, dx + 1);
                continue;
            }
            ulong even = (a & Halves) + (b & Halves) + (c & Halves) + (d & Halves) + Rounding,
                odd = ((a >> 16) & Halves) + ((b >> 16) & Halves) + ((c >> 16) & Halves) + ((d >> 16) & Halves) + Rounding;
            row[dx] = ((even >> 2) & Halves) | (((odd >> 2) & Halves) << 16);
        }
    }

    // Destination pixels [from, to) of one row, each from its 2x2 box of straight-alpha pixels.
    private static void AverageColor<T>(ReadOnlySpan<T> src, Span<T> dst, int qx, int qy, int dy, int from, int to)
        where T : unmanaged, IBinaryInteger<T>
    {
        const int S = TileFormat.TileSize;
        for (int dx = from; dx < to; dx++)
        {
            var a = src.Slice(((2 * dy * S) + (2 * dx)) * 4, 8);
            var b = src.Slice((((2 * dy) + 1) * S + (2 * dx)) * 4, 8);
            var d = dst.Slice(((((qy * (S / 2)) + dy) * S) + (qx * (S / 2)) + dx) * 4, 4);
            ulong a0 = ulong.CreateTruncating(a[3]),
                a1 = ulong.CreateTruncating(a[7]),
                a2 = ulong.CreateTruncating(b[3]),
                a3 = ulong.CreateTruncating(b[7]);
            if (a0 == a1 && a0 == a2 && a0 == a3)
            {
                for (int c = 0; c < 3; c++)
                {
                    uint plain =
                        uint.CreateTruncating(a[c])
                        + uint.CreateTruncating(a[c + 4])
                        + uint.CreateTruncating(b[c])
                        + uint.CreateTruncating(b[c + 4]);
                    d[c] = T.CreateTruncating((plain + 2) / 4);
                }
                d[3] = a[3];
                continue;
            }
            ulong weight = a0 + a1 + a2 + a3;
            for (int c = 0; c < 3; c++)
            {
                ulong sum =
                    (ulong.CreateTruncating(a[c]) * a0)
                    + (ulong.CreateTruncating(a[c + 4]) * a1)
                    + (ulong.CreateTruncating(b[c]) * a2)
                    + (ulong.CreateTruncating(b[c + 4]) * a3);
                d[c] = T.CreateTruncating((sum + (weight / 2)) / weight);
            }
            d[3] = T.CreateTruncating((weight + 2) / 4);
        }
    }

    // Eight destination pixels per iteration. Each 32-byte load is eight source BGRA pixels; widening
    // to 16 bits lets the four samples of a box sum without overflow (max 1022), and treating a widened
    // pixel as one 64-bit element makes the horizontal pairing a lane permute rather than a per-channel
    // gather. Same integer expression as the scalar loop where the run's pixels are all opaque or all
    // transparent, and any other run goes to that loop, so the two agree byte for byte.
    private static void Downsample8Bgra(ReadOnlySpan<byte> src, Span<byte> dst, int qx, int qy)
    {
        const int S = TileFormat.TileSize;
        var pair = Vector256.Create(0UL, 2UL, 1UL, 3UL);
        var two = Vector256.Create((ushort)2);
        var alpha = Vector256.Create(0xFF000000u).AsByte();
        ref readonly byte s0 = ref MemoryMarshal.GetReference(src);
        ref byte d0 = ref MemoryMarshal.GetReference(dst);
        for (int dy = 0; dy < S / 2; dy++)
        {
            int rowA = 2 * dy * S * 4;
            int rowB = rowA + (S * 4);
            int outRow = ((((qy * (S / 2)) + dy) * S) + (qx * (S / 2))) * 4;
            for (int dx = 0; dx < S / 2; dx += 8)
            {
                int at = dx * 8;
                var top = Vector256.LoadUnsafe(in s0, (nuint)(rowA + at));
                var topNext = Vector256.LoadUnsafe(in s0, (nuint)(rowA + at + 32));
                var bottom = Vector256.LoadUnsafe(in s0, (nuint)(rowB + at));
                var bottomNext = Vector256.LoadUnsafe(in s0, (nuint)(rowB + at + 32));
                if (
                    (top & topNext & bottom & bottomNext & alpha) != alpha
                    && ((top | topNext | bottom | bottomNext) & alpha) != Vector256<byte>.Zero
                )
                {
                    AverageColor(src, dst, qx, qy, dy, dx, dx + 8);
                    continue;
                }
                var lo = Box(top, bottom, pair, two);
                var hi = Box(topNext, bottomNext, pair, two);
                Vector256.Narrow(lo, hi).StoreUnsafe(ref d0, (nuint)(outRow + (dx * 4)));
            }
        }
    }

    // One 2x2 box average over four destination pixels: vertical sum, then horizontal pairing by
    // splitting the widened pixels into even and odd 64-bit lanes.
    private static Vector256<ushort> Box(Vector256<byte> a, Vector256<byte> b, Vector256<ulong> pair, Vector256<ushort> two)
    {
        var (a0, a1) = Vector256.Widen(a);
        var (b0, b1) = Vector256.Widen(b);
        var left = Vector256.Shuffle((a0 + b0).AsUInt64(), pair);
        var right = Vector256.Shuffle((a1 + b1).AsUInt64(), pair);
        var evens = Vector256.Create(left.GetLower(), right.GetLower()).AsUInt16();
        var odds = Vector256.Create(left.GetUpper(), right.GetUpper()).AsUInt16();
        return Vector256.ShiftRightLogical(evens + odds + two, 2);
    }

    // Four destination pixels per iteration from two 16-byte loads per source row.
    private static void Downsample8Bgra128(ReadOnlySpan<byte> src, Span<byte> dst, int qx, int qy)
    {
        const int S = TileFormat.TileSize;
        var two = Vector128.Create((ushort)2);
        var alpha = Vector128.Create(0xFF000000u).AsByte();
        ref readonly byte s0 = ref MemoryMarshal.GetReference(src);
        ref byte d0 = ref MemoryMarshal.GetReference(dst);
        for (int dy = 0; dy < S / 2; dy++)
        {
            int rowA = 2 * dy * S * 4;
            int rowB = rowA + (S * 4);
            int outRow = ((((qy * (S / 2)) + dy) * S) + (qx * (S / 2))) * 4;
            for (int dx = 0; dx < S / 2; dx += 4)
            {
                int at = dx * 8;
                var top = Vector128.LoadUnsafe(in s0, (nuint)(rowA + at));
                var topNext = Vector128.LoadUnsafe(in s0, (nuint)(rowA + at + 16));
                var bottom = Vector128.LoadUnsafe(in s0, (nuint)(rowB + at));
                var bottomNext = Vector128.LoadUnsafe(in s0, (nuint)(rowB + at + 16));
                if (
                    (top & topNext & bottom & bottomNext & alpha) != alpha
                    && ((top | topNext | bottom | bottomNext) & alpha) != Vector128<byte>.Zero
                )
                {
                    AverageColor(src, dst, qx, qy, dy, dx, dx + 4);
                    continue;
                }
                var lo = Box(top, bottom, two);
                var hi = Box(topNext, bottomNext, two);
                Vector128.Narrow(lo, hi).StoreUnsafe(ref d0, (nuint)(outRow + (dx * 4)));
            }
        }
    }

    // Two destination pixels: each widened half holds two source pixels, so the horizontal pairing
    // is a split into the lower and upper 64 bits.
    private static Vector128<ushort> Box(Vector128<byte> a, Vector128<byte> b, Vector128<ushort> two)
    {
        var (a0, a1) = Vector128.Widen(a);
        var (b0, b1) = Vector128.Widen(b);
        var left = a0 + b0;
        var right = a1 + b1;
        var evens = Vector128.Create(left.GetLower(), right.GetLower());
        var odds = Vector128.Create(left.GetUpper(), right.GetUpper());
        return Vector128.ShiftRightLogical(evens + odds + two, 2);
    }
}
