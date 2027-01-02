using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>
/// Products with 8-bit rows. An x86 instruction multiplies bytes without a sign by bytes with one and adds two neighbours in 16
/// bits, so the magnitudes of the row are multiplied by the weights with the row's signs. Two products of 127 by 127 fit.
/// <see cref="CpuKernels"/> describes the parameters.
/// </summary>
/// <remarks>
/// The signs are a mask with all bits of a negative value's byte set. An exclusive or with it makes -w - 1 out of a weight w, so
/// a sum lacks the size of every negative value once, which is the same for all weights and added in advance. The instruction
/// that turns signs around exactly needs the units of the multiplications and costs a third of the speed.
/// </remarks>
internal static unsafe class ByteKernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;
    private const int PanelRows = CpuWeight.PanelRows;
    private const int LineBytes = BytePanels.LineBytes;
    private const int LineColumns = BytePanels.LineColumns;

    // The columns that are quantized at once.
    private const int Block = 64;

    // Takes the 128 off again that a number got before it was rounded.
    private const int Offset = KernelMath.RoundingBits + 128;
    private const int SizeBits = 0x7FFFFFFF;

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static float QuantizeV128(float* x, int columns, byte* magnitudes, sbyte* signs)
    {
        // The bits of sizes have the order of the sizes, with everything that is not finite above them.
        Vector128<int> size = Vector128.Create(SizeBits),
            most = Vector128<int>.Zero;
        int i = 0,
            whole = columns & -4;
        for (; i < whole; i += 4)
            most = Vector128.Max(most, Vector128.Load((int*)(x + i)) & size);
        int largest = Math.Max(
            Math.Max(most.GetElement(0), most.GetElement(1)),
            Math.Max(most.GetElement(2), most.GetElement(3))
        );
        if (!TryScale(x + i, columns - i, largest, out float scale))
            return float.NaN;

        Vector128<float> factor = Vector128.Create(scale),
            shift = Vector128.Create(128f),
            rounding = Vector128.Create(KernelMath.Rounding);
        Vector128<int> offset = Vector128.Create(Offset);
        float* rest = stackalloc float[Block];
        for (i = 0; i < columns; i += Block)
        {
            float* source = columns - i >= Block ? x + i : FillUp(x + i, columns - i, rest);
            for (int b = 0; b < Block; b += 16)
            {
                Vector128<int> q0 = (Vector128.Load(source + b) * factor + shift + rounding).AsInt32() - offset;
                Vector128<int> q1 = (Vector128.Load(source + b + 4) * factor + shift + rounding).AsInt32() - offset;
                Vector128<int> q2 = (Vector128.Load(source + b + 8) * factor + shift + rounding).AsInt32() - offset;
                Vector128<int> q3 = (Vector128.Load(source + b + 12) * factor + shift + rounding).AsInt32() - offset;
                Vector128<sbyte> q = Vector128.NarrowWithSaturation(
                    Vector128.NarrowWithSaturation(q0, q1),
                    Vector128.NarrowWithSaturation(q2, q3)
                );
                Vector128.Abs(q).AsByte().Store(magnitudes + i + b);
                Vector128.LessThan(q, Vector128<sbyte>.Zero).Store(signs + i + b);
            }
        }

        return 1 / scale;
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static float QuantizeV256(float* x, int columns, byte* magnitudes, sbyte* signs)
    {
        Vector256<int> size = Vector256.Create(SizeBits),
            most = Vector256<int>.Zero;
        int i = 0,
            whole = columns & -8;
        for (; i < whole; i += 8)
            most = Avx2.Max(most, Avx2.And(size, Avx.LoadVector256((int*)(x + i))));
        most = Avx2.Max(most, Avx2.Permute2x128(most, most, 1));
        most = Avx2.Max(most, Avx2.Shuffle(most, 0b01_00_11_10));
        most = Avx2.Max(most, Avx2.Shuffle(most, 0b10_11_00_01));
        if (!TryScale(x + i, columns - i, most.ToScalar(), out float scale))
            return float.NaN;

        Vector256<float> factor = Vector256.Create(scale),
            shift = Vector256.Create(128f),
            rounding = Vector256.Create(KernelMath.Rounding);
        Vector256<int> offset = Vector256.Create(Offset),
            order = Vector256.Create(0, 4, 1, 5, 2, 6, 3, 7);
        float* rest = stackalloc float[Block];
        for (i = 0; i < columns; i += Block)
        {
            float* source = columns - i >= Block ? x + i : FillUp(x + i, columns - i, rest);
            for (int b = 0; b < Block; b += 32)
            {
                Vector256<float> y0 = Avx.Add(Avx.Multiply(factor, Avx.LoadVector256(source + b)), shift);
                Vector256<float> y1 = Avx.Add(Avx.Multiply(factor, Avx.LoadVector256(source + b + 8)), shift);
                Vector256<float> y2 = Avx.Add(Avx.Multiply(factor, Avx.LoadVector256(source + b + 16)), shift);
                Vector256<float> y3 = Avx.Add(Avx.Multiply(factor, Avx.LoadVector256(source + b + 24)), shift);
                Vector256<sbyte> q = Avx2.PackSignedSaturate(
                    Avx2.PackSignedSaturate(
                        Avx2.Subtract(Avx.Add(y0, rounding).AsInt32(), offset),
                        Avx2.Subtract(Avx.Add(y1, rounding).AsInt32(), offset)
                    ),
                    Avx2.PackSignedSaturate(
                        Avx2.Subtract(Avx.Add(y2, rounding).AsInt32(), offset),
                        Avx2.Subtract(Avx.Add(y3, rounding).AsInt32(), offset)
                    )
                );
                // Packing works within halves, so the groups of four come out of order.
                q = Avx2.PermuteVar8x32(q.AsInt32(), order).AsSByte();
                Avx.Store(magnitudes + i + b, Avx2.Abs(q));
                Avx.Store(signs + i + b, Avx2.CompareGreaterThan(Vector256<sbyte>.Zero, q));
            }
        }

        return 1 / scale;
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static float QuantizeV512(float* x, int columns, byte* magnitudes, sbyte* signs)
    {
        Vector512<int> size = Vector512.Create(SizeBits),
            most = Vector512<int>.Zero;
        int i = 0,
            whole = columns & -16;
        for (; i < whole; i += 16)
            most = Avx512F.Max(most, Avx512F.And(size, Avx512F.LoadVector512((int*)(x + i))));
        most = Avx512F.Max(most, Avx512F.Shuffle4x128(most, most, 0b01_00_11_10));
        most = Avx512F.Max(most, Avx512F.Shuffle4x128(most, most, 0b10_11_00_01));
        most = Avx512F.Max(most, Avx512F.Shuffle(most, 0b01_00_11_10));
        most = Avx512F.Max(most, Avx512F.Shuffle(most, 0b10_11_00_01));
        if (!TryScale(x + i, columns - i, most.ToScalar(), out float scale))
            return float.NaN;

        Vector512<float> factor = Vector512.Create(scale),
            shift = Vector512.Create(128f),
            rounding = Vector512.Create(KernelMath.Rounding);
        Vector512<int> offset = Vector512.Create(Offset),
            order = Vector512.Create(0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15);
        float* rest = stackalloc float[Block];
        for (i = 0; i < columns; i += Block)
        {
            float* source = columns - i >= Block ? x + i : FillUp(x + i, columns - i, rest);
            Vector512<float> y0 = Avx512F.Add(Avx512F.Multiply(factor, Avx512F.LoadVector512(source)), shift);
            Vector512<float> y1 = Avx512F.Add(Avx512F.Multiply(factor, Avx512F.LoadVector512(source + 16)), shift);
            Vector512<float> y2 = Avx512F.Add(Avx512F.Multiply(factor, Avx512F.LoadVector512(source + 32)), shift);
            Vector512<float> y3 = Avx512F.Add(Avx512F.Multiply(factor, Avx512F.LoadVector512(source + 48)), shift);
            Vector512<sbyte> q = Avx512BW.PackSignedSaturate(
                Avx512BW.PackSignedSaturate(
                    Avx512F.Subtract(Avx512F.Add(y0, rounding).AsInt32(), offset),
                    Avx512F.Subtract(Avx512F.Add(y1, rounding).AsInt32(), offset)
                ),
                Avx512BW.PackSignedSaturate(
                    Avx512F.Subtract(Avx512F.Add(y2, rounding).AsInt32(), offset),
                    Avx512F.Subtract(Avx512F.Add(y3, rounding).AsInt32(), offset)
                )
            );
            q = Avx512F.PermuteVar16x32(q.AsInt32(), order).AsSByte();
            Avx512BW.Store(magnitudes + i, Avx512BW.Abs(q));
            Avx512BW.Store(signs + i, Avx512BW.CompareLessThan(q, Vector512<sbyte>.Zero));
        }

        return 1 / scale;
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static void MultiplyFourRowsV128(
        byte* magnitudes,
        sbyte* signs,
        int stride,
        sbyte* panels,
        int lines,
        int count,
        int* sums,
        int sumStride
    )
    {
        nint columns = (nint)lines * LineColumns;
        int* starts = stackalloc int[4];
        for (int row = 0; row < 4; row++)
            starts[row] = SumOfNegativesV128(magnitudes + (nint)row * stride, signs + (nint)row * stride, columns);
        // There are registers for one row at a time only. The panel stays in the cache.
        for (int panel = 0; panel < count; panel++, panels += (long)lines * LineBytes, sums += PanelRows)
        {
            for (int row = 0; row < 4; row++)
                MultiplyPanelV128(
                    magnitudes + (nint)row * stride,
                    signs + (nint)row * stride,
                    panels,
                    columns,
                    Vector128.Create(starts[row]),
                    sums + (nint)row * sumStride
                );
        }
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static void MultiplyFourRowsV256(
        byte* magnitudes,
        sbyte* signs,
        int stride,
        sbyte* panels,
        int lines,
        int count,
        int* sums,
        int sumStride
    )
    {
        int* negatives = stackalloc int[4];
        for (int row = 0; row < 4; row++)
            negatives[row] = SumOfNegativesV256(
                magnitudes + (nint)row * stride,
                signs + (nint)row * stride,
                (nint)lines * LineColumns
            );

        // What the loop needs is made after the calls, which leave no vector in its register.
        Vector256<short> ones = Vector256.Create((short)1);
        nint distance = sumStride,
            next = stride,
            third = 3 * next;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            // Both halves of the panel share what is read of a row. With these there are just enough registers.
            Vector256<int> sum00 = Vector256<int>.Zero,
                sum01 = sum00,
                sum10 = sum00,
                sum11 = sum00,
                sum20 = sum00,
                sum21 = sum00,
                sum30 = sum00,
                sum31 = sum00;
            // One moving address for each table leaves the registers that three more rows would take.
            byte* a = magnitudes;
            sbyte* q = signs;
            sbyte* end = panels + (long)lines * LineBytes;
            do
            {
                Vector256<sbyte> w0 = Avx.LoadVector256(panels),
                    w1 = Avx.LoadVector256(panels + 32);
                Vector256<byte> size;
                Vector256<sbyte> sign;
                Vector256<short> pairs;
                size = Avx2.BroadcastScalarToVector256((int*)a).AsByte();
                sign = Avx2.BroadcastScalarToVector256((int*)q).AsSByte();
                pairs = Avx2.MultiplyAddAdjacent(size, Avx2.Xor(w0, sign));
                sum00 = Avx2.Add(sum00, Avx2.MultiplyAddAdjacent(pairs, ones));
                pairs = Avx2.MultiplyAddAdjacent(size, Avx2.Xor(w1, sign));
                sum01 = Avx2.Add(sum01, Avx2.MultiplyAddAdjacent(pairs, ones));
                size = Avx2.BroadcastScalarToVector256((int*)(a + next)).AsByte();
                sign = Avx2.BroadcastScalarToVector256((int*)(q + next)).AsSByte();
                pairs = Avx2.MultiplyAddAdjacent(size, Avx2.Xor(w0, sign));
                sum10 = Avx2.Add(sum10, Avx2.MultiplyAddAdjacent(pairs, ones));
                pairs = Avx2.MultiplyAddAdjacent(size, Avx2.Xor(w1, sign));
                sum11 = Avx2.Add(sum11, Avx2.MultiplyAddAdjacent(pairs, ones));
                size = Avx2.BroadcastScalarToVector256((int*)(a + 2 * next)).AsByte();
                sign = Avx2.BroadcastScalarToVector256((int*)(q + 2 * next)).AsSByte();
                pairs = Avx2.MultiplyAddAdjacent(size, Avx2.Xor(w0, sign));
                sum20 = Avx2.Add(sum20, Avx2.MultiplyAddAdjacent(pairs, ones));
                pairs = Avx2.MultiplyAddAdjacent(size, Avx2.Xor(w1, sign));
                sum21 = Avx2.Add(sum21, Avx2.MultiplyAddAdjacent(pairs, ones));
                size = Avx2.BroadcastScalarToVector256((int*)(a + third)).AsByte();
                sign = Avx2.BroadcastScalarToVector256((int*)(q + third)).AsSByte();
                pairs = Avx2.MultiplyAddAdjacent(size, Avx2.Xor(w0, sign));
                sum30 = Avx2.Add(sum30, Avx2.MultiplyAddAdjacent(pairs, ones));
                pairs = Avx2.MultiplyAddAdjacent(size, Avx2.Xor(w1, sign));
                sum31 = Avx2.Add(sum31, Avx2.MultiplyAddAdjacent(pairs, ones));
                a += LineColumns;
                q += LineColumns;
                panels += LineBytes;
            } while (panels < end);

            Avx.Store(sums, Avx2.Add(sum00, Avx2.BroadcastScalarToVector256(negatives + 0)));
            Avx.Store(sums + 8, Avx2.Add(sum01, Avx2.BroadcastScalarToVector256(negatives + 0)));
            Avx.Store(sums + distance, Avx2.Add(sum10, Avx2.BroadcastScalarToVector256(negatives + 1)));
            Avx.Store(sums + distance + 8, Avx2.Add(sum11, Avx2.BroadcastScalarToVector256(negatives + 1)));
            Avx.Store(sums + 2 * distance, Avx2.Add(sum20, Avx2.BroadcastScalarToVector256(negatives + 2)));
            Avx.Store(sums + 2 * distance + 8, Avx2.Add(sum21, Avx2.BroadcastScalarToVector256(negatives + 2)));
            Avx.Store(sums + 3 * distance, Avx2.Add(sum30, Avx2.BroadcastScalarToVector256(negatives + 3)));
            Avx.Store(sums + 3 * distance + 8, Avx2.Add(sum31, Avx2.BroadcastScalarToVector256(negatives + 3)));
        }
    }

    [MethodImpl(Hot)]
    [SkipLocalsInit]
    internal static void MultiplyFourRowsV512(
        byte* magnitudes,
        sbyte* signs,
        int stride,
        sbyte* panels,
        int lines,
        int count,
        int* sums,
        int sumStride
    )
    {
        int* negatives = stackalloc int[4];
        for (int row = 0; row < 4; row++)
            negatives[row] = SumOfNegativesV512(
                magnitudes + (nint)row * stride,
                signs + (nint)row * stride,
                (nint)lines * LineColumns
            );

        // What the loop needs is made after the calls, which leave no vector in its register.
        Vector512<short> ones = Vector512.Create((short)1);
        nint distance = sumStride,
            next = stride,
            third = 3 * next;
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            Vector512<int> sum0 = Vector512<int>.Zero,
                sum1 = sum0,
                sum2 = sum0,
                sum3 = sum0;
            // One moving address for each table leaves the registers that three more rows would take.
            byte* a = magnitudes;
            sbyte* q = signs;
            sbyte* end = panels + (long)lines * LineBytes;
            do
            {
                Vector512<sbyte> weights = Avx512BW.LoadVector512(panels);
                Vector512<short> pairs0 = Avx512BW.MultiplyAddAdjacent(
                    Vector512.Create(*(int*)a).AsByte(),
                    Avx512F.Xor(weights, Vector512.Create(*(int*)q).AsSByte())
                );
                Vector512<short> pairs1 = Avx512BW.MultiplyAddAdjacent(
                    Vector512.Create(*(int*)(a + next)).AsByte(),
                    Avx512F.Xor(weights, Vector512.Create(*(int*)(q + next)).AsSByte())
                );
                Vector512<short> pairs2 = Avx512BW.MultiplyAddAdjacent(
                    Vector512.Create(*(int*)(a + 2 * next)).AsByte(),
                    Avx512F.Xor(weights, Vector512.Create(*(int*)(q + 2 * next)).AsSByte())
                );
                Vector512<short> pairs3 = Avx512BW.MultiplyAddAdjacent(
                    Vector512.Create(*(int*)(a + third)).AsByte(),
                    Avx512F.Xor(weights, Vector512.Create(*(int*)(q + third)).AsSByte())
                );
                sum0 = Avx512F.Add(sum0, Avx512BW.MultiplyAddAdjacent(pairs0, ones));
                sum1 = Avx512F.Add(sum1, Avx512BW.MultiplyAddAdjacent(pairs1, ones));
                sum2 = Avx512F.Add(sum2, Avx512BW.MultiplyAddAdjacent(pairs2, ones));
                sum3 = Avx512F.Add(sum3, Avx512BW.MultiplyAddAdjacent(pairs3, ones));
                a += LineColumns;
                q += LineColumns;
                panels += LineBytes;
            } while (panels < end);

            Avx512F.Store(sums, Avx512F.Add(sum0, Vector512.Create(negatives[0])));
            Avx512F.Store(sums + distance, Avx512F.Add(sum1, Vector512.Create(negatives[1])));
            Avx512F.Store(sums + 2 * distance, Avx512F.Add(sum2, Vector512.Create(negatives[2])));
            Avx512F.Store(sums + 3 * distance, Avx512F.Add(sum3, Vector512.Create(negatives[3])));
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRowV128(byte* magnitudes, sbyte* signs, sbyte* panels, int lines, int count, int* sums)
    {
        nint columns = (nint)lines * LineColumns;
        Vector128<int> start = Vector128.Create(SumOfNegativesV128(magnitudes, signs, columns));
        for (int panel = 0; panel < count; panel++, panels += (long)lines * LineBytes, sums += PanelRows)
            MultiplyPanelV128(magnitudes, signs, panels, columns, start, sums);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void MultiplyPanelV128(byte* magnitudes, sbyte* signs, sbyte* w, nint columns, Vector128<int> start, int* sums)
    {
        Vector128<int> sum0 = start,
            sum1 = start,
            sum2 = start,
            sum3 = start;
        if (AdvSimd.Arm64.IsSupported)
        {
            // Each sum is in two parts, which the end adds.
            Vector128<int> upper0 = Vector128<int>.Zero,
                upper1 = upper0,
                upper2 = upper0,
                upper3 = upper0;
            sum0 = sum1 = sum2 = sum3 = upper0;
            for (nint c = 0; c < columns; c += LineColumns, w += LineBytes)
            {
                Vector128<sbyte> a = Vector128.Create(*(int*)(magnitudes + c)).AsSByte(),
                    sign = Vector128.Create(*(int*)(signs + c)).AsSByte();
                Vector128<sbyte> w0 = Vector128.Load(w) ^ sign,
                    w1 = Vector128.Load(w + 16) ^ sign,
                    w2 = Vector128.Load(w + 32) ^ sign,
                    w3 = Vector128.Load(w + 48) ^ sign;
                sum0 = AdvSimd.AddPairwiseWideningAndAdd(sum0, AdvSimd.MultiplyWideningLower(a.GetLower(), w0.GetLower()));
                upper0 = AdvSimd.AddPairwiseWideningAndAdd(upper0, AdvSimd.MultiplyWideningUpper(a, w0));
                sum1 = AdvSimd.AddPairwiseWideningAndAdd(sum1, AdvSimd.MultiplyWideningLower(a.GetLower(), w1.GetLower()));
                upper1 = AdvSimd.AddPairwiseWideningAndAdd(upper1, AdvSimd.MultiplyWideningUpper(a, w1));
                sum2 = AdvSimd.AddPairwiseWideningAndAdd(sum2, AdvSimd.MultiplyWideningLower(a.GetLower(), w2.GetLower()));
                upper2 = AdvSimd.AddPairwiseWideningAndAdd(upper2, AdvSimd.MultiplyWideningUpper(a, w2));
                sum3 = AdvSimd.AddPairwiseWideningAndAdd(sum3, AdvSimd.MultiplyWideningLower(a.GetLower(), w3.GetLower()));
                upper3 = AdvSimd.AddPairwiseWideningAndAdd(upper3, AdvSimd.MultiplyWideningUpper(a, w3));
            }

            sum0 = AdvSimd.Arm64.AddPairwise(sum0, upper0) + start;
            sum1 = AdvSimd.Arm64.AddPairwise(sum1, upper1) + start;
            sum2 = AdvSimd.Arm64.AddPairwise(sum2, upper2) + start;
            sum3 = AdvSimd.Arm64.AddPairwise(sum3, upper3) + start;
        }
        else
        {
            Vector128<short> ones = Vector128.Create((short)1);
            for (nint c = 0; c < columns; c += LineColumns, w += LineBytes)
            {
                Vector128<byte> a = Vector128.Create(*(int*)(magnitudes + c)).AsByte();
                Vector128<sbyte> sign = Vector128.Create(*(int*)(signs + c)).AsSByte();
                Vector128<short> pairs0 = Ssse3.MultiplyAddAdjacent(a, Vector128.Load(w) ^ sign);
                Vector128<short> pairs1 = Ssse3.MultiplyAddAdjacent(a, Vector128.Load(w + 16) ^ sign);
                Vector128<short> pairs2 = Ssse3.MultiplyAddAdjacent(a, Vector128.Load(w + 32) ^ sign);
                Vector128<short> pairs3 = Ssse3.MultiplyAddAdjacent(a, Vector128.Load(w + 48) ^ sign);
                sum0 += Sse2.MultiplyAddAdjacent(pairs0, ones);
                sum1 += Sse2.MultiplyAddAdjacent(pairs1, ones);
                sum2 += Sse2.MultiplyAddAdjacent(pairs2, ones);
                sum3 += Sse2.MultiplyAddAdjacent(pairs3, ones);
            }
        }

        sum0.Store(sums);
        sum1.Store(sums + 4);
        sum2.Store(sums + 8);
        sum3.Store(sums + 12);
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRowV256(byte* magnitudes, sbyte* signs, sbyte* panels, int lines, int count, int* sums)
    {
        nint columns = (nint)lines * LineColumns;
        Vector256<short> ones = Vector256.Create((short)1);
        Vector256<int> start = Vector256.Create(SumOfNegativesV256(magnitudes, signs, columns));
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            Vector256<int> sum0 = start,
                sum1 = sum0;
            for (nint c = 0; c < columns; c += LineColumns, panels += LineBytes)
            {
                Vector256<byte> a = Avx2.BroadcastScalarToVector256((int*)(magnitudes + c)).AsByte();
                Vector256<sbyte> sign = Avx2.BroadcastScalarToVector256((int*)(signs + c)).AsSByte();
                Vector256<short> pairs0 = Avx2.MultiplyAddAdjacent(a, Avx2.Xor(Avx.LoadVector256(panels), sign));
                Vector256<short> pairs1 = Avx2.MultiplyAddAdjacent(a, Avx2.Xor(Avx.LoadVector256(panels + 32), sign));
                sum0 = Avx2.Add(sum0, Avx2.MultiplyAddAdjacent(pairs0, ones));
                sum1 = Avx2.Add(sum1, Avx2.MultiplyAddAdjacent(pairs1, ones));
            }

            Avx.Store(sums, sum0);
            Avx.Store(sums + 8, sum1);
        }
    }

    [MethodImpl(Hot)]
    internal static void MultiplyRowV512(byte* magnitudes, sbyte* signs, sbyte* panels, int lines, int count, int* sums)
    {
        nint columns = (nint)lines * LineColumns;
        Vector512<short> ones = Vector512.Create((short)1);
        Vector512<int> start = Vector512.Create(SumOfNegativesV512(magnitudes, signs, columns));
        for (int panel = 0; panel < count; panel++, sums += PanelRows)
        {
            Vector512<int> sum = start;
            for (nint c = 0; c < columns; c += LineColumns, panels += LineBytes)
            {
                Vector512<short> pairs = Avx512BW.MultiplyAddAdjacent(
                    Vector512.Create(*(int*)(magnitudes + c)).AsByte(),
                    Avx512F.Xor(Avx512BW.LoadVector512(panels), Vector512.Create(*(int*)(signs + c)).AsSByte())
                );
                sum = Avx512F.Add(sum, Avx512BW.MultiplyAddAdjacent(pairs, ones));
            }

            Avx512F.Store(sums, sum);
        }
    }

    [MethodImpl(Hot)]
    internal static void FinishSumsV128(
        int* sums,
        float inverse,
        float* scales,
        float* bias,
        Activation activation,
        float* result,
        int columns
    )
    {
        Vector128<float> factor = Vector128.Create(inverse);
        int whole = columns & -PanelRows;
        for (int i = 0; i < whole; i += 4)
        {
            Vector128<float> y = Vector128.ConvertToSingle(Vector128.Load(sums + i)) * factor / Vector128.Load(scales + i);
            if (bias is not null)
                y += Vector128.Load(bias + i);
            KernelMath.ActivateV128(y, activation).Store(result + i);
        }

        if (whole < columns)
            FinishRest(
                &FinishSumsV128,
                sums + whole,
                inverse,
                scales + whole,
                bias is null ? null : bias + whole,
                activation,
                result + whole,
                columns - whole
            );
    }

    [MethodImpl(Hot)]
    internal static void FinishSumsV256(
        int* sums,
        float inverse,
        float* scales,
        float* bias,
        Activation activation,
        float* result,
        int columns
    )
    {
        Vector256<float> factor = Vector256.Create(inverse);
        int whole = columns & -PanelRows;
        for (int i = 0; i < whole; i += 8)
        {
            Vector256<float> y = Avx.Divide(
                Avx.Multiply(Avx.ConvertToVector256Single(Avx.LoadVector256(sums + i)), factor),
                Avx.LoadVector256(scales + i)
            );
            if (bias is not null)
                y = Avx.Add(y, Avx.LoadVector256(bias + i));
            Avx.Store(result + i, KernelMath.ActivateV256(y, activation));
        }

        if (whole < columns)
            FinishRest(
                &FinishSumsV256,
                sums + whole,
                inverse,
                scales + whole,
                bias is null ? null : bias + whole,
                activation,
                result + whole,
                columns - whole
            );
    }

    [MethodImpl(Hot)]
    internal static void FinishSumsV512(
        int* sums,
        float inverse,
        float* scales,
        float* bias,
        Activation activation,
        float* result,
        int columns
    )
    {
        Vector512<float> factor = Vector512.Create(inverse);
        int whole = columns & -PanelRows;
        for (int i = 0; i < whole; i += 16)
        {
            Vector512<float> y = Avx512F.Divide(
                Avx512F.Multiply(Avx512F.ConvertToVector512Single(Avx512F.LoadVector512(sums + i)), factor),
                Avx512F.LoadVector512(scales + i)
            );
            if (bias is not null)
                y = Avx512F.Add(y, Avx512F.LoadVector512(bias + i));
            Avx512F.Store(result + i, KernelMath.ActivateV512(y, activation));
        }

        if (whole < columns)
            FinishRest(
                &FinishSumsV512,
                sums + whole,
                inverse,
                scales + whole,
                bias is null ? null : bias + whole,
                activation,
                result + whole,
                columns - whole
            );
    }

    // Finishes a last panel that is not full beside the result, because the bias and the result end with their columns.
    [SkipLocalsInit]
    private static void FinishRest(
        delegate* managed<int*, float, float*, float*, Activation, float*, int, void> finish,
        int* sums,
        float inverse,
        float* scales,
        float* bias,
        Activation activation,
        float* result,
        int columns
    )
    {
        float* room = stackalloc float[2 * PanelRows];
        float* wholeBias = room + PanelRows;
        if (bias is not null)
        {
            new Span<float>(wholeBias, PanelRows).Clear();
            new ReadOnlySpan<float>(bias, columns).CopyTo(new Span<float>(wholeBias, PanelRows));
        }

        finish(sums, inverse, scales, bias is null ? null : wholeBias, activation, room, PanelRows);
        new ReadOnlySpan<float>(room, columns).CopyTo(new Span<float>(result, columns));
    }

    [MethodImpl(Hot)]
    private static int SumOfNegativesV128(byte* magnitudes, sbyte* signs, nint columns)
    {
        Vector128<uint> sum = Vector128<uint>.Zero;
        for (nint c = 0; c < columns; c += Vector128<byte>.Count)
        {
            Vector128<byte> negative = Vector128.Load(magnitudes + c) & Vector128.Load(signs + c).AsByte();
            Vector128<ushort> pairs = Vector128.WidenLower(negative) + Vector128.WidenUpper(negative);
            sum += Vector128.WidenLower(pairs) + Vector128.WidenUpper(pairs);
        }

        return (int)Vector128.Sum(sum);
    }

    [MethodImpl(Hot)]
    private static int SumOfNegativesV256(byte* magnitudes, sbyte* signs, nint columns)
    {
        Vector256<ulong> sum = Vector256<ulong>.Zero;
        for (nint c = 0; c < columns; c += Vector256<byte>.Count)
        {
            Vector256<byte> negative = Avx2.And(Avx.LoadVector256(magnitudes + c), Avx.LoadVector256(signs + c).AsByte());
            sum = Avx2.Add(sum, Avx2.SumAbsoluteDifferences(negative, Vector256<byte>.Zero).AsUInt64());
        }

        sum = Avx2.Add(sum, Avx2.Permute2x128(sum, sum, 1));
        return (int)Avx2.Add(sum, Avx2.UnpackHigh(sum, sum)).ToScalar();
    }

    [MethodImpl(Hot)]
    private static int SumOfNegativesV512(byte* magnitudes, sbyte* signs, nint columns)
    {
        Vector512<ulong> sum = Vector512<ulong>.Zero;
        for (nint c = 0; c < columns; c += Vector512<byte>.Count)
        {
            Vector512<byte> negative = Avx512F.And(
                Avx512BW.LoadVector512(magnitudes + c),
                Avx512BW.LoadVector512(signs + c).AsByte()
            );
            sum = Avx512F.Add(sum, Avx512BW.SumAbsoluteDifferences(negative, Vector512<byte>.Zero).AsUInt64());
        }

        sum = Avx512F.Add(sum, Avx512F.Shuffle4x128(sum, sum, 0b01_00_11_10));
        sum = Avx512F.Add(sum, Avx512F.Shuffle4x128(sum, sum, 0b10_11_00_01));
        return (int)Avx512F.Add(sum, Avx512F.UnpackHigh(sum, sum)).ToScalar();
    }

    // The scale of a row, from the largest size among its whole vectors and from the numbers behind them.
    private static bool TryScale(float* rest, int count, int largest, out float scale)
    {
        for (int i = 0; i < count; i++)
            largest = Math.Max(largest, BitConverter.SingleToInt32Bits(rest[i]) & SizeBits);
        float size = BitConverter.Int32BitsToSingle(largest);
        scale = 127 / size;
        if (!float.IsFinite(scale))
            scale = 1;
        return float.IsFinite(size);
    }

    // Zeros are quantized to the zeros that the end of a row has to have.
    private static float* FillUp(float* rest, int count, float* room)
    {
        new Span<float>(room, Block).Clear();
        new ReadOnlySpan<float>(rest, count).CopyTo(new Span<float>(room, Block));
        return room;
    }
}
