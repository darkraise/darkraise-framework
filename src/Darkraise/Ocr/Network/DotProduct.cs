using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Ocr.Network;

/// <summary>The products that take nearly all the time of a network.</summary>
internal static class DotProduct
{
    internal static int Of(ReadOnlySpan<sbyte> a, ReadOnlySpan<sbyte> b) => Of(a, b, SimdSupport.Detected);

    internal static int Of(ReadOnlySpan<sbyte> a, ReadOnlySpan<sbyte> b, SimdWidth width)
    {
        b = b[..a.Length];
        int i = 0,
            total = 0;
        if (width != SimdWidth.Scalar)
        {
            ReadOnlySpan<Vector128<sbyte>> aBlocks = MemoryMarshal.Cast<sbyte, Vector128<sbyte>>(a),
                bBlocks = MemoryMarshal.Cast<sbyte, Vector128<sbyte>>(b);
            if (width == SimdWidth.V256)
            {
                Vector256<int> sum = Vector256<int>.Zero;
                for (; i < aBlocks.Length; i++)
                    sum += SimdOps.MultiplyAddAdjacent(
                        Vector256.WidenLower(aBlocks[i].ToVector256Unsafe()),
                        Vector256.WidenLower(bBlocks[i].ToVector256Unsafe())
                    );
                total = Vector256.Sum(sum);
            }
            else
            {
                Vector128<int> sum = Vector128<int>.Zero;
                for (; i < aBlocks.Length; i++)
                {
                    (Vector128<short> aLow, Vector128<short> aHigh) = Vector128.Widen(aBlocks[i]);
                    (Vector128<short> bLow, Vector128<short> bHigh) = Vector128.Widen(bBlocks[i]);
                    sum += SimdOps.MultiplyAddAdjacent(aLow, bLow) + SimdOps.MultiplyAddAdjacent(aHigh, bHigh);
                }

                total = Vector128.Sum(sum);
            }

            i *= Vector128<sbyte>.Count;
        }

        for (; i < a.Length; i++)
            total += a[i] * b[i];
        return total;
    }

    internal static float Of(ReadOnlySpan<float> a, ReadOnlySpan<float> b) => Of(a, b, SimdSupport.Detected);

    /// <summary>Always adds in the same order, so that a line has the same text on every machine.</summary>
    internal static float Of(ReadOnlySpan<float> a, ReadOnlySpan<float> b, SimdWidth width)
    {
        const int Lanes = 8;
        b = b[..a.Length];
        int whole = a.Length - a.Length % Lanes,
            i = 0;
        Span<float> sums = stackalloc float[Lanes];
        sums.Clear();
        if (width == SimdWidth.V256)
        {
            Vector256<float> sum = Vector256<float>.Zero;
            for (; i < whole; i += Lanes)
                sum += Vector256.Create(a[i..]) * Vector256.Create(b[i..]);
            sum.CopyTo(sums);
        }
        else if (width == SimdWidth.V128)
        {
            Vector128<float> low = Vector128<float>.Zero,
                high = Vector128<float>.Zero;
            for (; i < whole; i += Lanes)
            {
                low += Vector128.Create(a[i..]) * Vector128.Create(b[i..]);
                high += Vector128.Create(a[(i + 4)..]) * Vector128.Create(b[(i + 4)..]);
            }

            low.CopyTo(sums);
            high.CopyTo(sums[4..]);
        }

        for (; i < whole; i++)
            sums[i % Lanes] += a[i] * b[i];
        float total = 0;
        foreach (float sum in sums)
            total += sum;
        for (; i < a.Length; i++)
            total += a[i] * b[i];
        return total;
    }
}
