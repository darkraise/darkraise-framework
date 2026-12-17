// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dct-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// The scaled DCT and IDCT of any power-of-two size up to 256 (dct-inl.h, with transpose-inl.h's plain transpose),
// one column at a time: libjxl's vector lanes are independent columns, so the operations and their order per sample
// are libjxl's. Highway's MulAdd and NegMulAdd are fused here, as on the x86 and Arm targets libjxl's SIMD builds run.
internal static class JxlDct
{
    // Scratch a ComputeScaledIDCT or ComputeScaledDCT of rows x cols needs: the block, then the recursion's temporary.
    public static int ScratchSize(int rows, int cols) => (rows * cols) + (4 * Math.Max(rows, cols));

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
        for (int n = 0; n < rows; n++)
        {
            for (int m = 0; m < cols; m++)
            {
                to[toOffset + (m * toStride) + n] = from[fromOffset + (n * fromStride) + m];
            }
        }
    }

    // IDCT1DWrapper<n, columns>: an n-point IDCT down each of the columns.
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
        for (int i = 0; i < columns; i++)
        {
            Idct(n, from, fromOffset + i, fromStride, to, toOffset + i, toStride, tmp, tmpOffset);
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
        float mul = 1.0f / n;
        int column = tmpOffset;
        int work = tmpOffset + n;
        for (int i = 0; i < columns; i++)
        {
            for (int k = 0; k < n; k++)
            {
                tmp[column + k] = from[fromOffset + (k * fromStride) + i];
            }

            Dct(n, tmp, column, tmp, work);
            for (int k = 0; k < n; k++)
            {
                to[toOffset + (k * toStride) + i] = mul * tmp[column + k];
            }
        }
    }

    // IDCT1DImpl<n>: one column, from and to with their strides; tmp holds at least 2n.
    private static void Idct(int n, float[] from, int f, int fromStride, float[] to, int t, int toStride, float[] tmp, int w)
    {
        if (n == 1)
        {
            to[t] = from[f];
            return;
        }

        if (n == 2)
        {
            float in1 = from[f];
            float in2 = from[f + fromStride];
            to[t] = in1 + in2;
            to[t + toStride] = in1 - in2;
            return;
        }

        int half = n / 2;
        for (int i = 0; i < half; i++)
        {
            tmp[w + i] = from[f + (2 * i * fromStride)];
        }

        for (int i = half; i < n; i++)
        {
            tmp[w + i] = from[f + (((2 * (i - half)) + 1) * fromStride)];
        }

        Idct(half, tmp, w, 1, tmp, w, 1, tmp, w + n);
        int odd = w + half;
        for (int i = half - 1; i > 0; i--)
        {
            tmp[odd + i] += tmp[odd + i - 1];
        }

        tmp[odd] *= JxlDctScales.Sqrt2;
        Idct(half, tmp, odd, 1, tmp, odd, 1, tmp, w + n);
        float[] multipliers = JxlDctScales.Wc(n);
        for (int i = 0; i < half; i++)
        {
            float mul = multipliers[i];
            float in1 = tmp[w + i];
            float in2 = tmp[odd + i];
            to[t + (i * toStride)] = MathF.FusedMultiplyAdd(mul, in2, in1);
            to[t + ((n - i - 1) * toStride)] = MathF.FusedMultiplyAdd(-mul, in2, in1);
        }
    }

    // DCT1DImpl<n>: one column in place at mem[m]; tmp holds at least 2n.
    private static void Dct(int n, float[] mem, int m, float[] tmp, int w)
    {
        if (n == 1)
        {
            return;
        }

        if (n == 2)
        {
            float in1 = mem[m];
            float in2 = mem[m + 1];
            mem[m] = in1 + in2;
            mem[m + 1] = in1 - in2;
            return;
        }

        int half = n / 2;
        for (int i = 0; i < half; i++)
        {
            tmp[w + i] = mem[m + i] + mem[m + n - 1 - i];
        }

        Dct(half, tmp, w, tmp, w + n);
        int odd = w + half;
        for (int i = 0; i < half; i++)
        {
            tmp[odd + i] = mem[m + i] - mem[m + n - 1 - i];
        }

        float[] multipliers = JxlDctScales.Wc(n);
        for (int i = 0; i < half; i++)
        {
            tmp[odd + i] *= multipliers[i];
        }

        Dct(half, tmp, odd, tmp, w + n);
        tmp[odd] = MathF.FusedMultiplyAdd(tmp[odd], JxlDctScales.Sqrt2, tmp[odd + 1]);
        for (int i = 1; i + 1 < half; i++)
        {
            tmp[odd + i] += tmp[odd + i + 1];
        }

        for (int i = 0; i < half; i++)
        {
            mem[m + (2 * i)] = tmp[w + i];
        }

        for (int i = half; i < n; i++)
        {
            mem[m + (2 * (i - half)) + 1] = tmp[w + i];
        }
    }
}
