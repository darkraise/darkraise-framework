using System.Runtime.Intrinsics;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Develop;

internal static class PixelPack
{
    /// <summary>
    /// Writes <paramref name="count"/> BGRA8 pixels: each colour channel as <see cref="Depth8.FromUnit"/>
    /// gives it, and the alpha byte of the matching <paramref name="source"/> pixel unchanged. The lane form
    /// repeats the scalar conversion's operations, saturating and NaN handling included.
    /// </summary>
    internal static void Bgra8(
        ReadOnlySpan<float> r,
        ReadOnlySpan<float> g,
        ReadOnlySpan<float> b,
        ReadOnlySpan<byte> source,
        Span<byte> destination,
        int count,
        SimdWidth width
    )
    {
        int k = 0;
        if (width == SimdWidth.V256)
        {
            var scale = Vector256.Create(255f);
            var half = Vector256.Create(0.5f);
            var zero = Vector256<int>.Zero;
            var top = Vector256.Create(255);
            var alphaMask = Vector256.Create(unchecked((int)0xFF000000));
            for (; k + ColorRows.Lanes <= count; k += ColorRows.Lanes)
            {
                var bi = Channel(ColorRows.Load(b, k), scale, half, zero, top);
                var gi = Channel(ColorRows.Load(g, k), scale, half, zero, top);
                var ri = Channel(ColorRows.Load(r, k), scale, half, zero, top);
                var alpha = Vector256.Create(source.Slice(k * 4, 32)).AsInt32() & alphaMask;
                var packed = bi | Vector256.ShiftLeft(gi, 8) | Vector256.ShiftLeft(ri, 16) | alpha;
                packed.AsByte().CopyTo(destination.Slice(k * 4, 32));
            }
        }
        else if (width == SimdWidth.V128)
        {
            var scale = Vector128.Create(255f);
            var half = Vector128.Create(0.5f);
            var zero = Vector128<int>.Zero;
            var top = Vector128.Create(255);
            var alphaMask = Vector128.Create(unchecked((int)0xFF000000));
            for (; k + ColorRows.Lanes128 <= count; k += ColorRows.Lanes128)
            {
                var bi = Channel(ColorRows.Load128(b, k), scale, half, zero, top);
                var gi = Channel(ColorRows.Load128(g, k), scale, half, zero, top);
                var ri = Channel(ColorRows.Load128(r, k), scale, half, zero, top);
                var alpha = Vector128.Create(source.Slice(k * 4, 16)).AsInt32() & alphaMask;
                var packed = bi | Vector128.ShiftLeft(gi, 8) | Vector128.ShiftLeft(ri, 16) | alpha;
                packed.AsByte().CopyTo(destination.Slice(k * 4, 16));
            }
        }
        for (; k < count; k++)
        {
            int at = k * 4;
            destination[at] = Depth8.FromUnit(b[k]);
            destination[at + 1] = Depth8.FromUnit(g[k]);
            destination[at + 2] = Depth8.FromUnit(r[k]);
            destination[at + 3] = source[at + 3];
        }
    }

    private static Vector256<int> Channel(
        Vector256<float> v,
        Vector256<float> scale,
        Vector256<float> half,
        Vector256<int> zero,
        Vector256<int> top
    ) => Vector256.Min(Vector256.Max(Vector256.ConvertToInt32(v * scale + half), zero), top);

    private static Vector128<int> Channel(
        Vector128<float> v,
        Vector128<float> scale,
        Vector128<float> half,
        Vector128<int> zero,
        Vector128<int> top
    ) => Vector128.Min(Vector128.Max(Vector128.ConvertToInt32(v * scale + half), zero), top);
}
