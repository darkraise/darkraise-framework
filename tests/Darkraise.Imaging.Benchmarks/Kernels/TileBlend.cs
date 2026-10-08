using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Benchmarks.Kernels;

public static class TileBlend
{
    public static void Normal(ReadOnlySpan<byte> src, ReadOnlySpan<byte> dst, Span<byte> destination, byte opacity)
    {
        if (Vector256.IsHardwareAccelerated && src.Length >= Vector256<byte>.Count)
            NormalVector(src, dst, destination, opacity);
        else
            NormalScalar(src, dst, destination, opacity);
    }

    // round(x / 255) for x in [0, 65535], using only + and >>8 — identical in scalar and vector.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Div255(int x)
    {
        x += 128;
        return (x + (x >> 8)) >> 8;
    }

    public static void NormalScalar(ReadOnlySpan<byte> src, ReadOnlySpan<byte> dst, Span<byte> destination, byte opacity)
    {
        int op = opacity,
            inv = 255 - opacity;
        for (int i = 0; i < src.Length; i++)
            destination[i] = (byte)Div255(src[i] * op + dst[i] * inv);
    }

    public static void NormalVector(ReadOnlySpan<byte> src, ReadOnlySpan<byte> dst, Span<byte> destination, byte opacity)
    {
        var op = Vector256.Create((ushort)opacity);
        var inv = Vector256.Create((ushort)(255 - opacity));
        var c128 = Vector256.Create((ushort)128);
        int i = 0,
            step = Vector256<byte>.Count;
        for (; i <= src.Length - step; i += step)
        {
            var vs = Vector256.Create(src.Slice(i, step));
            var vd = Vector256.Create(dst.Slice(i, step));
            var (sLo, sHi) = Vector256.Widen(vs);
            var (dLo, dHi) = Vector256.Widen(vd);
            var rLo = Round(sLo * op + dLo * inv, c128);
            var rHi = Round(sHi * op + dHi * inv, c128);
            Vector256.Narrow(rLo, rHi).CopyTo(destination.Slice(i, step));
        }
        if (i < src.Length)
            NormalScalar(src[i..], dst[i..], destination[i..], opacity);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ushort> Round(Vector256<ushort> x, Vector256<ushort> c128)
    {
        var t = x + c128;
        return Vector256.ShiftRightLogical(t + Vector256.ShiftRightLogical(t, 8), 8);
    }
}
