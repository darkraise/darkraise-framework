using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Compositing;

public static class PyramidMath
{
    // Box-average a 256² source tile into the 128² quadrant (qx,qy) of a 256² destination.
    // Deterministic — integer results are bit-identical across runs (doc 01 §Determinism), and the
    // wide 8-bit BGRA path below computes the same integer expression as the scalar loops here.
    public static void Downsample2x2(
        ReadOnlySpan<byte> src,
        Span<byte> dst,
        int qx,
        int qy,
        TileFormat format
    )
    {
        const int S = TileFormat.TileSize; // 256
        int channels = format.Channels == TileChannels.Alpha ? 1 : 4;
        if (channels == 4 && format.Depth != PixelDepth.Unorm16 && Vector256.IsHardwareAccelerated)
        {
            Downsample8Bgra(src, dst, qx, qy);
            return;
        }
        if (format.Depth == PixelDepth.Unorm16)
        {
            var s16 = MemoryMarshal.Cast<byte, ushort>(src);
            var d16 = MemoryMarshal.Cast<byte, ushort>(dst);
            for (int dy = 0; dy < S / 2; dy++)
            for (int dx = 0; dx < S / 2; dx++)
            {
                int so = ((2 * dy) * S + 2 * dx) * channels;
                int doff = ((qy * (S / 2) + dy) * S + (qx * (S / 2) + dx)) * channels;
                for (int c = 0; c < channels; c++)
                    d16[doff + c] = (ushort)(
                        (
                            s16[so + c]
                            + s16[so + channels + c]
                            + s16[so + S * channels + c]
                            + s16[so + (S + 1) * channels + c]
                            + 2
                        ) / 4
                    );
            }
        }
        else
        {
            for (int dy = 0; dy < S / 2; dy++)
            for (int dx = 0; dx < S / 2; dx++)
            {
                int so = ((2 * dy) * S + 2 * dx) * channels;
                int doff = ((qy * (S / 2) + dy) * S + (qx * (S / 2) + dx)) * channels;
                for (int c = 0; c < channels; c++)
                    dst[doff + c] = (byte)(
                        (
                            src[so + c]
                            + src[so + channels + c]
                            + src[so + S * channels + c]
                            + src[so + (S + 1) * channels + c]
                            + 2
                        ) / 4
                    );
            }
        }
    }

    // Eight destination pixels per iteration. Each 32-byte load is eight source BGRA pixels; widening
    // to 16 bits lets the four samples of a box sum without overflow (max 1022), and treating a widened
    // pixel as one 64-bit element makes the horizontal pairing a lane permute rather than a per-channel
    // gather. Same integer expression as the scalar loop, so the two agree byte for byte.
    private static void Downsample8Bgra(ReadOnlySpan<byte> src, Span<byte> dst, int qx, int qy)
    {
        const int S = TileFormat.TileSize;
        var pair = Vector256.Create(0UL, 2UL, 1UL, 3UL);
        var two = Vector256.Create((ushort)2);
        ref readonly byte s0 = ref MemoryMarshal.GetReference(src);
        ref byte d0 = ref MemoryMarshal.GetReference(dst);
        for (int dy = 0; dy < S / 2; dy++)
        {
            int rowA = 2 * dy * S * 4;
            int rowB = rowA + (S * 4);
            int outRow = ((((qy * (S / 2)) + dy) * S) + (qx * (S / 2))) * 4;
            for (int dx = 0; dx < S / 2; dx += 8)
            {
                var lo = Box(in s0, rowA + (dx * 8), rowB + (dx * 8), pair, two);
                var hi = Box(in s0, rowA + (dx * 8) + 32, rowB + (dx * 8) + 32, pair, two);
                Vector256.Narrow(lo, hi).StoreUnsafe(ref d0, (nuint)(outRow + (dx * 4)));
            }
        }
    }

    // One 2x2 box average over four destination pixels: vertical sum, then horizontal pairing by
    // splitting the widened pixels into even and odd 64-bit lanes.
    private static Vector256<ushort> Box(
        ref readonly byte src,
        int offsetA,
        int offsetB,
        Vector256<ulong> pair,
        Vector256<ushort> two
    )
    {
        var (a0, a1) = Vector256.Widen(Vector256.LoadUnsafe(in src, (nuint)offsetA));
        var (b0, b1) = Vector256.Widen(Vector256.LoadUnsafe(in src, (nuint)offsetB));
        var left = Vector256.Shuffle((a0 + b0).AsUInt64(), pair);
        var right = Vector256.Shuffle((a1 + b1).AsUInt64(), pair);
        var evens = Vector256.Create(left.GetLower(), right.GetLower()).AsUInt16();
        var odds = Vector256.Create(left.GetUpper(), right.GetUpper()).AsUInt16();
        return Vector256.ShiftRightLogical(evens + odds + two, 2);
    }
}
