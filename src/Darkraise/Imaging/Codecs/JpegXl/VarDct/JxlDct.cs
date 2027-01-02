// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dct-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// The scaled DCT and IDCT of any power-of-two size up to 256 (dct-inl.h, with transpose-inl.h's plain transpose):
// libjxl's vector lanes are independent columns, so the 1-D stages run 8, 4 or 1 columns at a time (JxlSimd.Width) with
// the operations and their order per sample libjxl's. Highway's MulAdd and NegMulAdd are fused here, as on the x86 and
// Arm targets libjxl's SIMD builds run.
internal static class JxlDct
{
    // Scratch a ComputeScaledIDCT or ComputeScaledDCT of rows x cols needs: the block, then the recursion's temporary,
    // three columns of the widest lane.
    public static int ScratchSize(int rows, int cols) => (rows * cols) + (3 * JxlSimd.MaxLanes * Math.Max(rows, cols));

    // ComputeScaledIDCT<rows, cols>: coefficients in from (a rows x cols block stored as min x max, overwritten) to
    // rows x cols pixels at to[toOffset], toStride apart.
    public static void ScaledIdct(
        int rows,
        int cols,
        float[] from,
        int fromOffset,
        float[] to,
        int toOffset,
        int toStride,
        float[] scratch
    )
    {
        int block = 0;
        int tmp = rows * cols;
        if (rows < cols)
        {
            Transpose(rows, cols, from, fromOffset, cols, scratch, block, rows);
            Idct1D(cols, rows, scratch, block, rows, from, fromOffset, rows, scratch, tmp);
            Transpose(cols, rows, from, fromOffset, rows, scratch, block, cols);
            Idct1D(rows, cols, scratch, block, cols, to, toOffset, toStride, scratch, tmp);
        }
        else
        {
            Idct1D(cols, rows, from, fromOffset, rows, scratch, block, rows, scratch, tmp);
            Transpose(cols, rows, scratch, block, rows, from, fromOffset, cols);
            Idct1D(rows, cols, from, fromOffset, cols, to, toOffset, toStride, scratch, tmp);
        }
    }

    // ComputeScaledDCT<rows, cols>: rows x cols samples at from[fromOffset], fromStride apart, to their coefficients in
    // to (rows x cols when rows < cols, else cols x rows), scaled by 1 / (rows cols).
    public static void ScaledDct(
        int rows,
        int cols,
        float[] from,
        int fromOffset,
        int fromStride,
        float[] to,
        int toOffset,
        float[] scratch,
        int scratchOffset
    )
    {
        int block = scratchOffset;
        int tmp = scratchOffset + (rows * cols);
        if (rows < cols)
        {
            Dct1D(rows, cols, from, fromOffset, fromStride, scratch, block, cols, scratch, tmp);
            Transpose(rows, cols, scratch, block, cols, to, toOffset, rows);
            Dct1D(cols, rows, to, toOffset, rows, scratch, block, rows, scratch, tmp);
            Transpose(cols, rows, scratch, block, rows, to, toOffset, cols);
        }
        else
        {
            Dct1D(rows, cols, from, fromOffset, fromStride, to, toOffset, cols, scratch, tmp);
            Transpose(rows, cols, to, toOffset, cols, scratch, block, rows);
            Dct1D(cols, rows, scratch, block, rows, to, toOffset, rows, scratch, tmp);
        }
    }

    // Transpose<rows, cols>: a rows x cols block to a cols x rows one.
    private static void Transpose(
        int rows,
        int cols,
        float[] from,
        int fromOffset,
        int fromStride,
        float[] to,
        int toOffset,
        int toStride
    )
    {
        SimdWidth width = JxlSimd.Width;
        int step =
            width == SimdWidth.V256 && ((rows | cols) & 7) == 0 ? 8
            : width != SimdWidth.Scalar && ((rows | cols) & 3) == 0 ? 4
            : 1;
        for (int n = 0; n < rows; n += step)
        {
            for (int m = 0; m < cols; m += step)
            {
                int source = fromOffset + (n * fromStride) + m;
                int target = toOffset + (m * toStride) + n;
                if (step == 8)
                    Transpose8x8(from, source, fromStride, to, target, toStride);
                else if (step == 4)
                    Transpose4x4(from, source, fromStride, to, target, toStride);
                else
                    to[target] = from[source];
            }
        }
    }

    private static void Transpose8x8(float[] from, int f, int fromStride, float[] to, int t, int toStride)
    {
        Unsafe.SkipInit(out LaneBlock256 block);
        for (int i = 0; i < 8; i++)
            block[i] = Vector256.Create(from.AsSpan(f + (i * fromStride), 8)).AsInt32();
        LaneBlocks.Transpose(ref block);
        for (int i = 0; i < 8; i++)
            block[i].AsSingle().CopyTo(to, t + (i * toStride));
    }

    private static void Transpose4x4(float[] from, int f, int fromStride, float[] to, int t, int toStride)
    {
        (Vector128<int> r0, Vector128<int> r1, Vector128<int> r2, Vector128<int> r3) = LaneBlocks.Turn(
            Vector128.Create(from.AsSpan(f, 4)).AsInt32(),
            Vector128.Create(from.AsSpan(f + fromStride, 4)).AsInt32(),
            Vector128.Create(from.AsSpan(f + (2 * fromStride), 4)).AsInt32(),
            Vector128.Create(from.AsSpan(f + (3 * fromStride), 4)).AsInt32()
        );
        r0.AsSingle().CopyTo(to, t);
        r1.AsSingle().CopyTo(to, t + toStride);
        r2.AsSingle().CopyTo(to, t + (2 * toStride));
        r3.AsSingle().CopyTo(to, t + (3 * toStride));
    }

    // IDCT1DWrapper<n, columns>: an n-point IDCT down each of the columns.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Idct1D(
        int n,
        int columns,
        float[] from,
        int fromOffset,
        int fromStride,
        float[] to,
        int toOffset,
        int toStride,
        float[] tmp,
        int tmpOffset
    )
    {
        SimdWidth width = JxlSimd.Width;
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i + 8 <= columns; i += 8)
            {
                Idct<JxlLane256>(n, from, fromOffset + i, fromStride, to, toOffset + i, toStride, tmp, tmpOffset);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i + 4 <= columns; i += 4)
            {
                Idct<JxlLane128>(n, from, fromOffset + i, fromStride, to, toOffset + i, toStride, tmp, tmpOffset);
            }
        }

        for (; i < columns; i++)
        {
            Idct<JxlScalarLane>(n, from, fromOffset + i, fromStride, to, toOffset + i, toStride, tmp, tmpOffset);
        }
    }

    // DCT1DWrapper<n, columns>: an n-point DCT down each of the columns, scaled by 1 / n.
    private static void Dct1D(
        int n,
        int columns,
        float[] from,
        int fromOffset,
        int fromStride,
        float[] to,
        int toOffset,
        int toStride,
        float[] tmp,
        int tmpOffset
    )
    {
        SimdWidth width = JxlSimd.Width;
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i + 8 <= columns; i += 8)
            {
                DctColumns<JxlLane256>(n, from, fromOffset + i, fromStride, to, toOffset + i, toStride, tmp, tmpOffset);
            }
        }

        if (width != SimdWidth.Scalar)
        {
            for (; i + 4 <= columns; i += 4)
            {
                DctColumns<JxlLane128>(n, from, fromOffset + i, fromStride, to, toOffset + i, toStride, tmp, tmpOffset);
            }
        }

        for (; i < columns; i++)
        {
            DctColumns<JxlScalarLane>(n, from, fromOffset + i, fromStride, to, toOffset + i, toStride, tmp, tmpOffset);
        }
    }

    // One lane of columns of DCT1DWrapper: copied into tmp, transformed in place and scaled out.
    private static void DctColumns<T>(
        int n,
        float[] from,
        int fromOffset,
        int fromStride,
        float[] to,
        int toOffset,
        int toStride,
        float[] tmp,
        int tmpOffset
    )
        where T : unmanaged, IJxlLane<T>
    {
        int lanes = T.Count;
        T mul = T.Splat(1.0f / n);
        int column = tmpOffset;
        int work = tmpOffset + (n * lanes);
        for (int k = 0; k < n; k++)
        {
            Put(Get<T>(from, fromOffset + (k * fromStride)), tmp, column + (k * lanes));
        }

        Dct<T>(n, tmp, column, tmp, work);
        for (int k = 0; k < n; k++)
        {
            Put(mul * Get<T>(tmp, column + (k * lanes)), to, toOffset + (k * toStride));
        }
    }

    // IDCT1DImpl<n>: one lane of columns, from and to with their strides; tmp holds at least 2n lanes.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Idct<T>(int n, float[] from, int f, int fromStride, float[] to, int t, int toStride, float[] tmp, int w)
        where T : unmanaged, IJxlLane<T>
    {
        if (n == 1)
        {
            Put(Get<T>(from, f), to, t);
            return;
        }

        if (n == 2)
        {
            T in1 = Get<T>(from, f);
            T in2 = Get<T>(from, f + fromStride);
            Put(in1 + in2, to, t);
            Put(in1 - in2, to, t + toStride);
            return;
        }

        if (n == 4)
        {
            (T a, T b, T c, T d) = Idct4(
                Get<T>(from, f),
                Get<T>(from, f + fromStride),
                Get<T>(from, f + (2 * fromStride)),
                Get<T>(from, f + (3 * fromStride))
            );
            Put(a, to, t);
            Put(b, to, t + toStride);
            Put(c, to, t + (2 * toStride));
            Put(d, to, t + (3 * toStride));
            return;
        }

        if (n == 8)
        {
            Idct8<T>(from, f, fromStride, to, t, toStride);
            return;
        }

        int lanes = T.Count;
        int half = n / 2;
        for (int i = 0; i < half; i++)
        {
            Put(Get<T>(from, f + (2 * i * fromStride)), tmp, w + (i * lanes));
        }

        for (int i = half; i < n; i++)
        {
            Put(Get<T>(from, f + (((2 * (i - half)) + 1) * fromStride)), tmp, w + (i * lanes));
        }

        Idct<T>(half, tmp, w, lanes, tmp, w, lanes, tmp, w + (n * lanes));
        int odd = w + (half * lanes);
        for (int i = half - 1; i > 0; i--)
        {
            Put(Get<T>(tmp, odd + (i * lanes)) + Get<T>(tmp, odd + ((i - 1) * lanes)), tmp, odd + (i * lanes));
        }

        Put(Get<T>(tmp, odd) * T.Splat(JxlDctScales.Sqrt2), tmp, odd);
        Idct<T>(half, tmp, odd, lanes, tmp, odd, lanes, tmp, w + (n * lanes));
        float[] multipliers = JxlDctScales.Wc(n);
        for (int i = 0; i < half; i++)
        {
            float mul = multipliers[i];
            T in1 = Get<T>(tmp, w + (i * lanes));
            T in2 = Get<T>(tmp, odd + (i * lanes));
            Put(T.MulAdd(T.Splat(mul), in2, in1), to, t + (i * toStride));
            Put(T.MulAdd(T.Splat(-mul), in2, in1), to, t + ((n - i - 1) * toStride));
        }
    }

    // The steps of Idct for four and eight points, held in locals.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (T, T, T, T) Idct4<T>(T in0, T in1, T in2, T in3)
        where T : unmanaged, IJxlLane<T>
    {
        ReadOnlySpan<float> multipliers = JxlDctScales.Wc(4).AsSpan(0, 2);
        T even0 = in0 + in2,
            even1 = in0 - in2,
            sum = in3 + in1,
            first = in1 * T.Splat(JxlDctScales.Sqrt2);
        T odd0 = first + sum,
            odd1 = first - sum;
        return (
            T.MulAdd(T.Splat(multipliers[0]), odd0, even0),
            T.MulAdd(T.Splat(multipliers[1]), odd1, even1),
            T.MulAdd(T.Splat(-multipliers[1]), odd1, even1),
            T.MulAdd(T.Splat(-multipliers[0]), odd0, even0)
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Idct8<T>(float[] from, int f, int fromStride, float[] to, int t, int toStride)
        where T : unmanaged, IJxlLane<T>
    {
        ReadOnlySpan<float> multipliers = JxlDctScales.Wc(8).AsSpan(0, 4);
        (T e0, T e1, T e2, T e3) = Idct4(
            Get<T>(from, f),
            Get<T>(from, f + (2 * fromStride)),
            Get<T>(from, f + (4 * fromStride)),
            Get<T>(from, f + (6 * fromStride))
        );
        T in1 = Get<T>(from, f + fromStride),
            in3 = Get<T>(from, f + (3 * fromStride)),
            in5 = Get<T>(from, f + (5 * fromStride)),
            in7 = Get<T>(from, f + (7 * fromStride));
        (T o0, T o1, T o2, T o3) = Idct4(in1 * T.Splat(JxlDctScales.Sqrt2), in3 + in1, in5 + in3, in7 + in5);
        Put(T.MulAdd(T.Splat(multipliers[0]), o0, e0), to, t);
        Put(T.MulAdd(T.Splat(multipliers[1]), o1, e1), to, t + toStride);
        Put(T.MulAdd(T.Splat(multipliers[2]), o2, e2), to, t + (2 * toStride));
        Put(T.MulAdd(T.Splat(multipliers[3]), o3, e3), to, t + (3 * toStride));
        Put(T.MulAdd(T.Splat(-multipliers[3]), o3, e3), to, t + (4 * toStride));
        Put(T.MulAdd(T.Splat(-multipliers[2]), o2, e2), to, t + (5 * toStride));
        Put(T.MulAdd(T.Splat(-multipliers[1]), o1, e1), to, t + (6 * toStride));
        Put(T.MulAdd(T.Splat(-multipliers[0]), o0, e0), to, t + (7 * toStride));
    }

    // DCT1DImpl<n>: one lane of columns in place at mem[m], lanes apart; tmp holds at least 2n lanes.
    private static void Dct<T>(int n, float[] mem, int m, float[] tmp, int w)
        where T : unmanaged, IJxlLane<T>
    {
        if (n == 1)
        {
            return;
        }

        int lanes = T.Count;
        if (n == 2)
        {
            T in1 = Get<T>(mem, m);
            T in2 = Get<T>(mem, m + lanes);
            Put(in1 + in2, mem, m);
            Put(in1 - in2, mem, m + lanes);
            return;
        }

        int half = n / 2;
        for (int i = 0; i < half; i++)
        {
            Put(Get<T>(mem, m + (i * lanes)) + Get<T>(mem, m + ((n - 1 - i) * lanes)), tmp, w + (i * lanes));
        }

        Dct<T>(half, tmp, w, tmp, w + (n * lanes));
        int odd = w + (half * lanes);
        for (int i = 0; i < half; i++)
        {
            Put(Get<T>(mem, m + (i * lanes)) - Get<T>(mem, m + ((n - 1 - i) * lanes)), tmp, odd + (i * lanes));
        }

        float[] multipliers = JxlDctScales.Wc(n);
        for (int i = 0; i < half; i++)
        {
            Put(Get<T>(tmp, odd + (i * lanes)) * T.Splat(multipliers[i]), tmp, odd + (i * lanes));
        }

        Dct<T>(half, tmp, odd, tmp, w + (n * lanes));
        Put(T.MulAdd(Get<T>(tmp, odd), T.Splat(JxlDctScales.Sqrt2), Get<T>(tmp, odd + lanes)), tmp, odd);
        for (int i = 1; i + 1 < half; i++)
        {
            Put(Get<T>(tmp, odd + (i * lanes)) + Get<T>(tmp, odd + ((i + 1) * lanes)), tmp, odd + (i * lanes));
        }

        for (int i = 0; i < half; i++)
        {
            Put(Get<T>(tmp, w + (i * lanes)), mem, m + (2 * i * lanes));
        }

        for (int i = half; i < n; i++)
        {
            Put(Get<T>(tmp, w + (i * lanes)), mem, m + (((2 * (i - half)) + 1) * lanes));
        }
    }

    private static T Get<T>(float[] array, int offset)
        where T : unmanaged, IJxlLane<T> => T.Load(array.AsSpan(offset));

    private static void Put<T>(T value, float[] array, int offset)
        where T : unmanaged, IJxlLane<T> => T.Store(value, array.AsSpan(offset));
}
