// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dct-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The encoder's scaled DCT and IDCT (ComputeScaledDCT, ComputeScaledIDCT). The decoder's JxlDct computes the same
// transforms with a fused MulAdd; this one rounds twice (JxlFloat8), so its values are the reference build's. The 1-D
// stages run eight columns at a time, and fewer where the block has only 1, 2 or 4.
internal static class JxlForwardDct
{
    private const int Lanes = 8;

    // The block itself, then three columns of eight lanes for the recursion.
    public static int ScratchSize(int rows, int cols) => (rows * cols) + (3 * Lanes * Math.Max(rows, cols));

    // rows x cols samples, fromStride apart, to their coefficients scaled by 1 / (rows cols): rows x cols of them when
    // rows < cols, else cols x rows. Both sides are 4 to 256 and powers of two.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Forward(int rows, int cols, ReadOnlySpan<float> from, int fromStride, Span<float> to, Span<float> scratch)
    {
        Debug.Assert(rows is >= 4 and <= 256 && cols is >= 4 and <= 256, "The forward transform starts at four points.");
        ref float source = ref Checked(from, rows, cols, fromStride);
        ref float target = ref Checked(to, rows, cols, cols);
        ref float block = ref MemoryMarshal.GetReference(scratch[..ScratchSize(rows, cols)]);
        ref float work = ref Unsafe.Add(ref block, rows * cols);
        if (rows < cols)
        {
            ForwardColumns(rows, cols, ref source, (nuint)fromStride, ref block, ref work);
            Transpose(rows, cols, ref block, ref target);
            ForwardColumns(cols, rows, ref target, (nuint)rows, ref block, ref work);
            Transpose(cols, rows, ref block, ref target);
        }
        else
        {
            ForwardColumns(rows, cols, ref source, (nuint)fromStride, ref target, ref work);
            Transpose(rows, cols, ref target, ref block);
            ForwardColumns(cols, rows, ref block, (nuint)rows, ref target, ref work);
        }
    }

    // Coefficients as Forward leaves them, overwritten, to rows x cols samples toStride apart. Both sides are 1 to 32.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Inverse(int rows, int cols, Span<float> from, Span<float> to, int toStride, Span<float> scratch)
    {
        ref float source = ref Checked(from, rows, cols, cols);
        ref float target = ref Checked(to, rows, cols, toStride);
        ref float block = ref MemoryMarshal.GetReference(scratch[..ScratchSize(rows, cols)]);
        ref float work = ref Unsafe.Add(ref block, rows * cols);
        if (rows < cols)
        {
            Transpose(rows, cols, ref source, ref block);
            InverseColumns(cols, rows, ref block, ref source, (nuint)rows, ref work);
            Transpose(cols, rows, ref source, ref block);
            InverseColumns(rows, cols, ref block, ref target, (nuint)toStride, ref work);
        }
        else
        {
            InverseColumns(cols, rows, ref source, ref block, (nuint)rows, ref work);
            Transpose(cols, rows, ref block, ref source);
            InverseColumns(rows, cols, ref source, ref target, (nuint)toStride, ref work);
        }
    }

    // The code below reads and writes through references: every access lies in a block checked here.
    private static ref float Checked(ReadOnlySpan<float> block, int rows, int cols, int stride) =>
        ref MemoryMarshal.GetReference(block[..(((rows - 1) * stride) + cols)]);

    // For a block that is written; the read-only form would hide the write from CA1517.
    private static ref float Checked(Span<float> block, int rows, int cols, int stride) =>
        ref MemoryMarshal.GetReference(block[..(((rows - 1) * stride) + cols)]);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ForwardColumns(int n, int columns, ref float from, nuint fromStride, ref float to, ref float work)
    {
        if (columns == 4)
        {
            ForwardColumns<FourColumns>(n, ref from, fromStride, ref to, 4, ref work);
            return;
        }

        for (int x = 0; x < columns; x += Lanes)
        {
            ForwardColumns<EightColumns>(
                n,
                ref Unsafe.Add(ref from, x),
                fromStride,
                ref Unsafe.Add(ref to, x),
                (nuint)columns,
                ref work
            );
        }
    }

    // DCT1DWrapper over one vector of columns.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void ForwardColumns<T>(int n, ref float from, nuint fromStride, ref float to, nuint toStride, ref float work)
        where T : struct, IColumns
    {
        if (n == 4)
        {
            FourPoints<T>(ref from, fromStride, ref to, toStride);
            return;
        }

        if (n == 8)
        {
            EightPoints<T>(ref from, fromStride, ref to, toStride);
            return;
        }

        JxlFloat8 scale = JxlFloat8.Splat(1.0f / n);
        for (nuint k = 0; k < (nuint)n; k++)
        {
            JxlFloat8.Store(T.Load(ref from, k * fromStride), ref work, k * Lanes);
        }

        Forward(n, ref work, ref Unsafe.Add(ref work, n * Lanes));
        for (nuint k = 0; k < (nuint)n; k++)
        {
            T.Store(scale * JxlFloat8.Load(ref work, k * Lanes), ref to, k * toStride);
        }
    }

    // The two shortest wrappers, in registers. They are methods of their own because the compiler stops inlining the
    // halves of a vector in larger ones.
    private static void FourPoints<T>(ref float from, nuint fromStride, ref float to, nuint toStride)
        where T : struct, IColumns
    {
        JxlFloat8 scale = JxlFloat8.Splat(1.0f / 4);
        JxlFloat8 a = T.Load(ref from, 0);
        JxlFloat8 b = T.Load(ref from, fromStride);
        JxlFloat8 c = T.Load(ref from, 2 * fromStride);
        JxlFloat8 d = T.Load(ref from, 3 * fromStride);
        Forward4(ref a, ref b, ref c, ref d);
        T.Store(scale * a, ref to, 0);
        T.Store(scale * b, ref to, toStride);
        T.Store(scale * c, ref to, 2 * toStride);
        T.Store(scale * d, ref to, 3 * toStride);
    }

    private static void EightPoints<T>(ref float from, nuint fromStride, ref float to, nuint toStride)
        where T : struct, IColumns
    {
        JxlFloat8 scale = JxlFloat8.Splat(1.0f / 8);
        JxlFloat8 a = T.Load(ref from, 0);
        JxlFloat8 b = T.Load(ref from, fromStride);
        JxlFloat8 c = T.Load(ref from, 2 * fromStride);
        JxlFloat8 d = T.Load(ref from, 3 * fromStride);
        JxlFloat8 e = T.Load(ref from, 4 * fromStride);
        JxlFloat8 f = T.Load(ref from, 5 * fromStride);
        JxlFloat8 g = T.Load(ref from, 6 * fromStride);
        JxlFloat8 h = T.Load(ref from, 7 * fromStride);
        Forward8(ref a, ref b, ref c, ref d, ref e, ref f, ref g, ref h);
        T.Store(scale * a, ref to, 0);
        T.Store(scale * b, ref to, toStride);
        T.Store(scale * c, ref to, 2 * toStride);
        T.Store(scale * d, ref to, 3 * toStride);
        T.Store(scale * e, ref to, 4 * toStride);
        T.Store(scale * f, ref to, 5 * toStride);
        T.Store(scale * g, ref to, 6 * toStride);
        T.Store(scale * h, ref to, 7 * toStride);
    }

    // DCT1DImpl<n>, n at least 8, in place; work holds 2n vectors.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Forward(int n, ref float values, ref float work)
    {
        if (n == 8)
        {
            JxlFloat8 a = JxlFloat8.Load(ref values, 0);
            JxlFloat8 b = JxlFloat8.Load(ref values, Lanes);
            JxlFloat8 c = JxlFloat8.Load(ref values, 2 * Lanes);
            JxlFloat8 d = JxlFloat8.Load(ref values, 3 * Lanes);
            JxlFloat8 e = JxlFloat8.Load(ref values, 4 * Lanes);
            JxlFloat8 f = JxlFloat8.Load(ref values, 5 * Lanes);
            JxlFloat8 g = JxlFloat8.Load(ref values, 6 * Lanes);
            JxlFloat8 h = JxlFloat8.Load(ref values, 7 * Lanes);
            Forward8(ref a, ref b, ref c, ref d, ref e, ref f, ref g, ref h);
            JxlFloat8.Store(a, ref values, 0);
            JxlFloat8.Store(b, ref values, Lanes);
            JxlFloat8.Store(c, ref values, 2 * Lanes);
            JxlFloat8.Store(d, ref values, 3 * Lanes);
            JxlFloat8.Store(e, ref values, 4 * Lanes);
            JxlFloat8.Store(f, ref values, 5 * Lanes);
            JxlFloat8.Store(g, ref values, 6 * Lanes);
            JxlFloat8.Store(h, ref values, 7 * Lanes);
            return;
        }

        int half = n / 2;
        ref float even = ref work;
        ref float odd = ref Unsafe.Add(ref work, half * Lanes);
        ref float rest = ref Unsafe.Add(ref work, n * Lanes);
        ref float multipliers = ref MemoryMarshal.GetArrayDataReference(JxlDctScales.Wc(n));
        for (int i = 0; i < half; i++)
        {
            JxlFloat8 first = JxlFloat8.Load(ref values, (nuint)(i * Lanes));
            JxlFloat8 last = JxlFloat8.Load(ref values, (nuint)((n - 1 - i) * Lanes));
            JxlFloat8.Store(first + last, ref even, (nuint)(i * Lanes));
            JxlFloat8 scaled = (first - last) * JxlFloat8.Splat(Unsafe.Add(ref multipliers, i));
            JxlFloat8.Store(scaled, ref odd, (nuint)(i * Lanes));
        }

        Forward(half, ref even, ref rest);
        Forward(half, ref odd, ref rest);

        JxlFloat8 current = JxlFloat8.Load(ref odd, 0);
        JxlFloat8 next = JxlFloat8.Load(ref odd, Lanes);
        JxlFloat8.Store(JxlFloat8.Load(ref even, 0), ref values, 0);
        JxlFloat8.Store(JxlFloat8.MulAdd(current, JxlFloat8.Splat(JxlDctScales.Sqrt2), next), ref values, Lanes);
        for (int i = 1; i < half; i++)
        {
            current = next;
            JxlFloat8.Store(JxlFloat8.Load(ref even, (nuint)(i * Lanes)), ref values, (nuint)(2 * i * Lanes));
            if (i + 1 < half)
            {
                next = JxlFloat8.Load(ref odd, (nuint)((i + 1) * Lanes));
                current += next;
            }

            JxlFloat8.Store(current, ref values, (nuint)(((2 * i) + 1) * Lanes));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Forward8(
        ref JxlFloat8 a,
        ref JxlFloat8 b,
        ref JxlFloat8 c,
        ref JxlFloat8 d,
        ref JxlFloat8 e,
        ref JxlFloat8 f,
        ref JxlFloat8 g,
        ref JxlFloat8 h
    )
    {
        ref float multipliers = ref MemoryMarshal.GetArrayDataReference(JxlDctScales.Wc(8));
        JxlFloat8 even0 = a + h;
        JxlFloat8 even1 = b + g;
        JxlFloat8 even2 = c + f;
        JxlFloat8 even3 = d + e;
        JxlFloat8 odd0 = (a - h) * JxlFloat8.Splat(multipliers);
        JxlFloat8 odd1 = (b - g) * JxlFloat8.Splat(Unsafe.Add(ref multipliers, 1));
        JxlFloat8 odd2 = (c - f) * JxlFloat8.Splat(Unsafe.Add(ref multipliers, 2));
        JxlFloat8 odd3 = (d - e) * JxlFloat8.Splat(Unsafe.Add(ref multipliers, 3));
        Forward4(ref even0, ref even1, ref even2, ref even3);
        Forward4(ref odd0, ref odd1, ref odd2, ref odd3);
        a = even0;
        b = JxlFloat8.MulAdd(odd0, JxlFloat8.Splat(JxlDctScales.Sqrt2), odd1);
        c = even1;
        d = odd1 + odd2;
        e = even2;
        f = odd2 + odd3;
        g = even3;
        h = odd3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Forward4(ref JxlFloat8 a, ref JxlFloat8 b, ref JxlFloat8 c, ref JxlFloat8 d)
    {
        ref float multipliers = ref MemoryMarshal.GetArrayDataReference(JxlDctScales.Wc(4));
        JxlFloat8 even0 = a + d;
        JxlFloat8 even1 = b + c;
        JxlFloat8 odd0 = (a - d) * JxlFloat8.Splat(multipliers);
        JxlFloat8 odd1 = (b - c) * JxlFloat8.Splat(Unsafe.Add(ref multipliers, 1));
        a = even0 + even1;
        c = even0 - even1;
        d = odd0 - odd1;
        b = JxlFloat8.MulAdd(odd0 + odd1, JxlFloat8.Splat(JxlDctScales.Sqrt2), d);
    }

    private static void InverseColumns(int n, int columns, ref float from, ref float to, nuint toStride, ref float work)
    {
        switch (columns)
        {
            case 1:
                InverseColumns<OneColumn>(n, ref from, 1, ref to, toStride, ref work);
                return;
            case 2:
                InverseColumns<TwoColumns>(n, ref from, 2, ref to, toStride, ref work);
                return;
            case 4:
                InverseColumns<FourColumns>(n, ref from, 4, ref to, toStride, ref work);
                return;
            default:
                for (int x = 0; x < columns; x += Lanes)
                {
                    InverseColumns<EightColumns>(
                        n,
                        ref Unsafe.Add(ref from, x),
                        (nuint)columns,
                        ref Unsafe.Add(ref to, x),
                        toStride,
                        ref work
                    );
                }

                return;
        }
    }

    // IDCT1DWrapper over one vector of columns.
    private static void InverseColumns<T>(int n, ref float from, nuint fromStride, ref float to, nuint toStride, ref float work)
        where T : struct, IColumns
    {
        for (nuint k = 0; k < (nuint)n; k++)
        {
            JxlFloat8.Store(T.Load(ref from, k * fromStride), ref work, k * Lanes);
        }

        Inverse(n, ref work, ref Unsafe.Add(ref work, n * Lanes));
        for (nuint k = 0; k < (nuint)n; k++)
        {
            T.Store(JxlFloat8.Load(ref work, k * Lanes), ref to, k * toStride);
        }
    }

    // IDCT1DImpl<n> in place; work holds 2n vectors.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Inverse(int n, ref float values, ref float work)
    {
        if (n == 1)
        {
            return;
        }

        if (n == 2)
        {
            JxlFloat8 first = JxlFloat8.Load(ref values, 0);
            JxlFloat8 second = JxlFloat8.Load(ref values, Lanes);
            JxlFloat8.Store(first + second, ref values, 0);
            JxlFloat8.Store(first - second, ref values, Lanes);
            return;
        }

        int half = n / 2;
        ref float even = ref work;
        ref float odd = ref Unsafe.Add(ref work, half * Lanes);
        ref float rest = ref Unsafe.Add(ref work, n * Lanes);
        for (int i = 0; i < half; i++)
        {
            JxlFloat8.Store(JxlFloat8.Load(ref values, (nuint)(2 * i * Lanes)), ref even, (nuint)(i * Lanes));
            JxlFloat8.Store(JxlFloat8.Load(ref values, (nuint)(((2 * i) + 1) * Lanes)), ref odd, (nuint)(i * Lanes));
        }

        Inverse(half, ref even, ref rest);
        for (int i = half - 1; i > 0; i--)
        {
            JxlFloat8 sum = JxlFloat8.Load(ref odd, (nuint)(i * Lanes)) + JxlFloat8.Load(ref odd, (nuint)((i - 1) * Lanes));
            JxlFloat8.Store(sum, ref odd, (nuint)(i * Lanes));
        }

        JxlFloat8.Store(JxlFloat8.Load(ref odd, 0) * JxlFloat8.Splat(JxlDctScales.Sqrt2), ref odd, 0);
        Inverse(half, ref odd, ref rest);
        ref float multipliers = ref MemoryMarshal.GetArrayDataReference(JxlDctScales.Wc(n));
        for (int i = 0; i < half; i++)
        {
            JxlFloat8 sum = JxlFloat8.Load(ref even, (nuint)(i * Lanes));
            JxlFloat8 scaled = JxlFloat8.Splat(Unsafe.Add(ref multipliers, i)) * JxlFloat8.Load(ref odd, (nuint)(i * Lanes));
            JxlFloat8.Store(scaled + sum, ref values, (nuint)(i * Lanes));
            JxlFloat8.Store(sum - scaled, ref values, (nuint)((n - 1 - i) * Lanes));
        }
    }

    // A dense rows x cols block to a dense cols x rows one.
    private static void Transpose(int rows, int cols, ref float from, ref float to)
    {
        if (rows < 4 || cols < 4)
        {
            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < cols; x++)
                {
                    Unsafe.Add(ref to, (x * rows) + y) = Unsafe.Add(ref from, (y * cols) + x);
                }
            }

            return;
        }

        for (int y = 0; y < rows; y += 4)
        {
            for (int x = 0; x < cols; x += 4)
            {
                Transpose4X4(
                    ref Unsafe.Add(ref from, (y * cols) + x),
                    (nuint)cols,
                    ref Unsafe.Add(ref to, (x * rows) + y),
                    (nuint)rows
                );
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Transpose4X4(ref float from, nuint fromStride, ref float to, nuint toStride)
    {
        Vector128<float> a = Vector128.LoadUnsafe(ref from);
        Vector128<float> b = Vector128.LoadUnsafe(ref from, fromStride);
        Vector128<float> c = Vector128.LoadUnsafe(ref from, 2 * fromStride);
        Vector128<float> d = Vector128.LoadUnsafe(ref from, 3 * fromStride);
        Vector128<float> acLow = ZipLow(a, c);
        Vector128<float> acHigh = ZipHigh(a, c);
        Vector128<float> bdLow = ZipLow(b, d);
        Vector128<float> bdHigh = ZipHigh(b, d);
        ZipLow(acLow, bdLow).StoreUnsafe(ref to);
        ZipHigh(acLow, bdLow).StoreUnsafe(ref to, toStride);
        ZipLow(acHigh, bdHigh).StoreUnsafe(ref to, 2 * toStride);
        ZipHigh(acHigh, bdHigh).StoreUnsafe(ref to, 3 * toStride);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> ZipLow(Vector128<float> a, Vector128<float> b)
    {
        if (Sse.IsSupported)
        {
            return Sse.UnpackLow(a, b);
        }

        return AdvSimd.Arm64.IsSupported
            ? AdvSimd.Arm64.ZipLow(a, b)
            : Vector128.Create(a.GetElement(0), b.GetElement(0), a.GetElement(1), b.GetElement(1));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<float> ZipHigh(Vector128<float> a, Vector128<float> b)
    {
        if (Sse.IsSupported)
        {
            return Sse.UnpackHigh(a, b);
        }

        return AdvSimd.Arm64.IsSupported
            ? AdvSimd.Arm64.ZipHigh(a, b)
            : Vector128.Create(a.GetElement(2), b.GetElement(2), a.GetElement(3), b.GetElement(3));
    }

    // How many columns of the block a vector holds; the lanes past them are 0 and never stored.
    private interface IColumns
    {
        static abstract JxlFloat8 Load(ref float first, nuint offset);

        static abstract void Store(JxlFloat8 value, ref float first, nuint offset);
    }

    private readonly struct EightColumns : IColumns
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static JxlFloat8 Load(ref float first, nuint offset) => JxlFloat8.Load(ref first, offset);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Store(JxlFloat8 value, ref float first, nuint offset) => JxlFloat8.Store(value, ref first, offset);
    }

    private readonly struct FourColumns : IColumns
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static JxlFloat8 Load(ref float first, nuint offset) => new(Vector128.LoadUnsafe(ref first, offset).ToVector256());

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Store(JxlFloat8 value, ref float first, nuint offset) =>
            value.Value.GetLower().StoreUnsafe(ref first, offset);
    }

    private readonly struct TwoColumns : IColumns
    {
        public static JxlFloat8 Load(ref float first, nuint offset) =>
            new(Vector64.LoadUnsafe(ref first, offset).ToVector128().ToVector256());

        public static void Store(JxlFloat8 value, ref float first, nuint offset) =>
            value.Value.GetLower().GetLower().StoreUnsafe(ref first, offset);
    }

    private readonly struct OneColumn : IColumns
    {
        public static JxlFloat8 Load(ref float first, nuint offset) => new(Vector256.CreateScalar(Unsafe.Add(ref first, offset)));

        public static void Store(JxlFloat8 value, ref float first, nuint offset) =>
            Unsafe.Add(ref first, offset) = value.Value.ToScalar();
    }
}
