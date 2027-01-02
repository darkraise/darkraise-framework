using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>What is done with the numbers of a row one by one. <see cref="CpuKernels"/> describes the parameters.</summary>
internal static unsafe class RowKernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;
    private const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;

    private const int SizeBits = 0x7FFFFFFF;
    private const int InfinityBits = 0x7F800000;

    // Numbers of this size and above have no place in F16; what rounds up to it from below becomes infinite by itself.
    private const int HalfLimitBits = 127 + 16 << 23;
    private const int LeastNormalHalfBits = 127 - 14 << 23;

    // One half, whose last bit is worth as much as that of the smallest numbers of F16.
    private const int SmallHalvesBits = 126 << 23;

    // Brings an exponent from F32 to F16 and rounds up everything above one half of the last bit.
    private const int HalfBias = 0xFFF - (127 - 15 << 23);

    [MethodImpl(Hot)]
    internal static bool AreFiniteV128(float* x, int count)
    {
        Vector128<int> size = Vector128.Create(SizeBits),
            most = Vector128<int>.Zero;
        int i = 0;
        for (; i <= count - 4; i += 4)
            most = Vector128.Max(most, Vector128.Load((int*)(x + i)) & size);
        return !Vector128.GreaterThanAny(most, Vector128.Create(InfinityBits - 1)) && ScalarKernels.AreFinite(x + i, count - i);
    }

    [MethodImpl(Hot)]
    internal static bool AreFiniteV256(float* x, int count)
    {
        Vector256<int> size = Vector256.Create(SizeBits),
            most = Vector256<int>.Zero;
        int i = 0;
        for (; i <= count - 8; i += 8)
            most = Avx2.Max(most, Avx2.And(size, Avx.LoadVector256((int*)(x + i))));
        Vector256<int> wrong = Avx2.CompareGreaterThan(most, Vector256.Create(InfinityBits - 1));
        return Avx2.MoveMask(wrong.AsByte()) == 0 && ScalarKernels.AreFinite(x + i, count - i);
    }

    [MethodImpl(Hot)]
    internal static bool AreFiniteV512(float* x, int count)
    {
        Vector512<int> size = Vector512.Create(SizeBits),
            most = Vector512<int>.Zero;
        int i = 0;
        for (; i <= count - 16; i += 16)
            most = Avx512F.Max(most, Avx512F.And(size, Avx512F.LoadVector512((int*)(x + i))));
        Vector512<int> wrong = Avx512F.CompareGreaterThan(most, Vector512.Create(InfinityBits - 1));
        return wrong.ExtractMostSignificantBits() == 0 && ScalarKernels.AreFinite(x + i, count - i);
    }

    [MethodImpl(Hot)]
    internal static void AddNormalizeV128(
        float* x,
        float* y,
        float* gamma,
        float* beta,
        float epsilon,
        float* result,
        int columns
    )
    {
        Vector128<float> sums = Vector128<float>.Zero;
        int i = 0,
            whole = columns & -4;
        for (; i < whole; i += 4)
        {
            Vector128<float> v = Vector128.Load(x + i) + Vector128.Load(y + i);
            v.Store(result + i);
            sums += v;
        }

        Vector128<float> mean = Vector128.Create(MeanOfSum(KernelMath.SumV128(sums), x, y, result, whole, columns)),
            offs = Vector128<float>.Zero,
            squares = offs;
        for (i = 0; i < whole; i += 4)
        {
            Vector128<float> off = Vector128.Load(result + i) - mean;
            offs += off;
            squares = Vector128.MultiplyAddEstimate(off, off, squares);
        }

        Moments moments = new(
            result,
            whole,
            columns,
            mean.ToScalar(),
            KernelMath.SumV128(offs),
            KernelMath.SumV128(squares),
            epsilon
        );
        if (moments.IsTooLarge)
        {
            ScalarKernels.AddNormalize(x, y, gamma, beta, epsilon, result, columns);
            return;
        }

        Vector128<float> rest = Vector128.Create(moments.Rest),
            factor = Vector128.Create(moments.Factor);
        for (i = 0; i < whole; i += 4)
        {
            Vector128<float> off = (Vector128.Load(result + i) - mean - rest) * factor;
            Vector128.MultiplyAddEstimate(off, Vector128.Load(gamma + i), Vector128.Load(beta + i)).Store(result + i);
        }

        moments.Finish(gamma, beta, result, whole, columns);
    }

    [MethodImpl(Hot)]
    internal static void AddNormalizeV256(
        float* x,
        float* y,
        float* gamma,
        float* beta,
        float epsilon,
        float* result,
        int columns
    )
    {
        Vector256<float> sums = Vector256<float>.Zero;
        int i = 0,
            whole = columns & -8;
        for (; i < whole; i += 8)
        {
            Vector256<float> v = Avx.Add(Avx.LoadVector256(x + i), Avx.LoadVector256(y + i));
            Avx.Store(result + i, v);
            sums = Avx.Add(sums, v);
        }

        Vector256<float> mean = Vector256.Create(MeanOfSum(KernelMath.SumV256(sums), x, y, result, whole, columns)),
            offs = Vector256<float>.Zero,
            squares = offs;
        for (i = 0; i < whole; i += 8)
        {
            Vector256<float> off = Avx.Subtract(Avx.LoadVector256(result + i), mean);
            offs = Avx.Add(offs, off);
            squares = Fma.MultiplyAdd(off, off, squares);
        }

        Moments moments = new(
            result,
            whole,
            columns,
            mean.ToScalar(),
            KernelMath.SumV256(offs),
            KernelMath.SumV256(squares),
            epsilon
        );
        if (moments.IsTooLarge)
        {
            ScalarKernels.AddNormalize(x, y, gamma, beta, epsilon, result, columns);
            return;
        }

        Vector256<float> rest = Vector256.Create(moments.Rest),
            factor = Vector256.Create(moments.Factor);
        for (i = 0; i < whole; i += 8)
        {
            Vector256<float> off = Avx.Subtract(Avx.Subtract(Avx.LoadVector256(result + i), mean), rest);
            off = Avx.Multiply(off, factor);
            Avx.Store(result + i, Fma.MultiplyAdd(off, Avx.LoadVector256(gamma + i), Avx.LoadVector256(beta + i)));
        }

        moments.Finish(gamma, beta, result, whole, columns);
    }

    [MethodImpl(Hot)]
    internal static void AddNormalizeV512(
        float* x,
        float* y,
        float* gamma,
        float* beta,
        float epsilon,
        float* result,
        int columns
    )
    {
        Vector512<float> sums = Vector512<float>.Zero;
        int i = 0,
            whole = columns & -16;
        for (; i < whole; i += 16)
        {
            Vector512<float> v = Avx512F.Add(Avx512F.LoadVector512(x + i), Avx512F.LoadVector512(y + i));
            Avx512F.Store(result + i, v);
            sums = Avx512F.Add(sums, v);
        }

        Vector512<float> mean = Vector512.Create(MeanOfSum(KernelMath.SumV512(sums), x, y, result, whole, columns)),
            offs = Vector512<float>.Zero,
            squares = offs;
        for (i = 0; i < whole; i += 16)
        {
            Vector512<float> off = Avx512F.Subtract(Avx512F.LoadVector512(result + i), mean);
            offs = Avx512F.Add(offs, off);
            squares = Avx512F.FusedMultiplyAdd(off, off, squares);
        }

        Moments moments = new(
            result,
            whole,
            columns,
            mean.ToScalar(),
            KernelMath.SumV512(offs),
            KernelMath.SumV512(squares),
            epsilon
        );
        if (moments.IsTooLarge)
        {
            ScalarKernels.AddNormalize(x, y, gamma, beta, epsilon, result, columns);
            return;
        }

        Vector512<float> rest = Vector512.Create(moments.Rest),
            factor = Vector512.Create(moments.Factor);
        for (i = 0; i < whole; i += 16)
        {
            Vector512<float> off = Avx512F.Subtract(Avx512F.Subtract(Avx512F.LoadVector512(result + i), mean), rest);
            off = Avx512F.Multiply(off, factor);
            Avx512F.Store(
                result + i,
                Avx512F.FusedMultiplyAdd(off, Avx512F.LoadVector512(gamma + i), Avx512F.LoadVector512(beta + i))
            );
        }

        moments.Finish(gamma, beta, result, whole, columns);
    }

    [MethodImpl(Hot)]
    internal static void AddV128(float* a, float* b, float* result, int columns)
    {
        int i = 0;
        for (; i <= columns - 4; i += 4)
            (Vector128.Load(a + i) + Vector128.Load(b + i)).Store(result + i);
        ScalarKernels.Add(a + i, b + i, result + i, columns - i);
    }

    [MethodImpl(Hot)]
    internal static void AddV256(float* a, float* b, float* result, int columns)
    {
        int i = 0;
        for (; i <= columns - 8; i += 8)
            Avx.Store(result + i, Avx.Add(Avx.LoadVector256(a + i), Avx.LoadVector256(b + i)));
        ScalarKernels.Add(a + i, b + i, result + i, columns - i);
    }

    [MethodImpl(Hot)]
    internal static void AddV512(float* a, float* b, float* result, int columns)
    {
        int i = 0;
        for (; i <= columns - 16; i += 16)
            Avx512F.Store(result + i, Avx512F.Add(Avx512F.LoadVector512(a + i), Avx512F.LoadVector512(b + i)));
        ScalarKernels.Add(a + i, b + i, result + i, columns - i);
    }

    [MethodImpl(Hot)]
    internal static void NormalizeV128(float* x, float* weight, float epsilon, float* result, int columns)
    {
        Vector128<float> squares = Vector128<float>.Zero;
        int i = 0;
        for (; i <= columns - 4; i += 4)
        {
            Vector128<float> v = Vector128.Load(x + i);
            squares = Vector128.MultiplyAddEstimate(v, v, squares);
        }

        float factor = RootFactor(KernelMath.SumV128(squares), x, i, columns, epsilon);
        if (factor == 0)
        {
            ScalarKernels.Normalize(x, weight, epsilon, result, columns);
            return;
        }

        Vector128<float> factors = Vector128.Create(factor);
        for (i = 0; i <= columns - 4; i += 4)
            (Vector128.Load(x + i) * factors * Vector128.Load(weight + i)).Store(result + i);
        for (; i < columns; i++)
            result[i] = x[i] * factor * weight[i];
    }

    [MethodImpl(Hot)]
    internal static void NormalizeV256(float* x, float* weight, float epsilon, float* result, int columns)
    {
        Vector256<float> squares = Vector256<float>.Zero;
        int i = 0;
        for (; i <= columns - 8; i += 8)
        {
            Vector256<float> v = Avx.LoadVector256(x + i);
            squares = Fma.MultiplyAdd(v, v, squares);
        }

        float factor = RootFactor(KernelMath.SumV256(squares), x, i, columns, epsilon);
        if (factor == 0)
        {
            ScalarKernels.Normalize(x, weight, epsilon, result, columns);
            return;
        }

        Vector256<float> factors = Vector256.Create(factor);
        for (i = 0; i <= columns - 8; i += 8)
            Avx.Store(result + i, Avx.Multiply(Avx.Multiply(Avx.LoadVector256(x + i), factors), Avx.LoadVector256(weight + i)));
        for (; i < columns; i++)
            result[i] = x[i] * factor * weight[i];
    }

    [MethodImpl(Hot)]
    internal static void NormalizeV512(float* x, float* weight, float epsilon, float* result, int columns)
    {
        Vector512<float> squares = Vector512<float>.Zero;
        int i = 0;
        for (; i <= columns - 16; i += 16)
        {
            Vector512<float> v = Avx512F.LoadVector512(x + i);
            squares = Avx512F.FusedMultiplyAdd(v, v, squares);
        }

        float factor = RootFactor(KernelMath.SumV512(squares), x, i, columns, epsilon);
        if (factor == 0)
        {
            ScalarKernels.Normalize(x, weight, epsilon, result, columns);
            return;
        }

        Vector512<float> factors = Vector512.Create(factor);
        for (i = 0; i <= columns - 16; i += 16)
            Avx512F.Store(
                result + i,
                Avx512F.Multiply(Avx512F.Multiply(Avx512F.LoadVector512(x + i), factors), Avx512F.LoadVector512(weight + i))
            );
        for (; i < columns; i++)
            result[i] = x[i] * factor * weight[i];
    }

    [MethodImpl(Hot)]
    internal static void MultiplyV128(float* a, float* b, float* result, int columns)
    {
        int i = 0;
        for (; i <= columns - 4; i += 4)
            (Vector128.Load(a + i) * Vector128.Load(b + i)).Store(result + i);
        ScalarKernels.Multiply(a + i, b + i, result + i, columns - i);
    }

    [MethodImpl(Hot)]
    internal static void MultiplyV256(float* a, float* b, float* result, int columns)
    {
        int i = 0;
        for (; i <= columns - 8; i += 8)
            Avx.Store(result + i, Avx.Multiply(Avx.LoadVector256(a + i), Avx.LoadVector256(b + i)));
        ScalarKernels.Multiply(a + i, b + i, result + i, columns - i);
    }

    [MethodImpl(Hot)]
    internal static void MultiplyV512(float* a, float* b, float* result, int columns)
    {
        int i = 0;
        for (; i <= columns - 16; i += 16)
            Avx512F.Store(result + i, Avx512F.Multiply(Avx512F.LoadVector512(a + i), Avx512F.LoadVector512(b + i)));
        ScalarKernels.Multiply(a + i, b + i, result + i, columns - i);
    }

    [MethodImpl(Hot)]
    internal static void ApplyV128(float* x, UnaryKind kind, float* result, int columns)
    {
        int i = 0;
        for (; i <= columns - 4; i += 4)
            (ApplyV128(Vector128.Load(x + i), kind)).Store(result + i);
        if (i == columns)
            return;

        float* last = stackalloc float[4];
        new Span<float>(last, 4).Clear();
        new ReadOnlySpan<float>(x + i, columns - i).CopyTo(new Span<float>(last, 4));
        (ApplyV128(Vector128.Load(last), kind)).Store(last);
        new ReadOnlySpan<float>(last, columns - i).CopyTo(new Span<float>(result + i, columns - i));
    }

    [MethodImpl(Hot)]
    internal static void ApplyV256(float* x, UnaryKind kind, float* result, int columns)
    {
        int i = 0;
        for (; i <= columns - 8; i += 8)
            Avx.Store(result + i, ApplyV256(Avx.LoadVector256(x + i), kind));
        if (i == columns)
            return;

        float* last = stackalloc float[8];
        new Span<float>(last, 8).Clear();
        new ReadOnlySpan<float>(x + i, columns - i).CopyTo(new Span<float>(last, 8));
        Avx.Store(last, ApplyV256(Avx.LoadVector256(last), kind));
        new ReadOnlySpan<float>(last, columns - i).CopyTo(new Span<float>(result + i, columns - i));
    }

    [MethodImpl(Hot)]
    internal static void ApplyV512(float* x, UnaryKind kind, float* result, int columns)
    {
        int i = 0;
        for (; i <= columns - 16; i += 16)
            Avx512F.Store(result + i, ApplyV512(Avx512F.LoadVector512(x + i), kind));
        if (i == columns)
            return;

        float* last = stackalloc float[16];
        new Span<float>(last, 16).Clear();
        new ReadOnlySpan<float>(x + i, columns - i).CopyTo(new Span<float>(last, 16));
        Avx512F.Store(last, ApplyV512(Avx512F.LoadVector512(last), kind));
        new ReadOnlySpan<float>(last, columns - i).CopyTo(new Span<float>(result + i, columns - i));
    }

    [MethodImpl(Hot)]
    internal static void RotateV128(float* x, float* cosines, float* sines, float* result, int pairs)
    {
        int i = 0;
        for (; i <= pairs - 4; i += 4)
        {
            Vector128<float> a = Vector128.Load(x + i),
                b = Vector128.Load(x + pairs + i),
                cosine = Vector128.Load(cosines + i),
                sine = Vector128.Load(sines + i);
            (a * cosine - b * sine).Store(result + i);
            (b * cosine + a * sine).Store(result + pairs + i);
        }

        for (; i < pairs; i++)
        {
            float a = x[i],
                b = x[pairs + i];
            result[i] = a * cosines[i] - b * sines[i];
            result[pairs + i] = b * cosines[i] + a * sines[i];
        }
    }

    [MethodImpl(Hot)]
    internal static void RotateV256(float* x, float* cosines, float* sines, float* result, int pairs)
    {
        int i = 0;
        for (; i <= pairs - 8; i += 8)
        {
            Vector256<float> a = Avx.LoadVector256(x + i),
                b = Avx.LoadVector256(x + pairs + i),
                cosine = Avx.LoadVector256(cosines + i),
                sine = Avx.LoadVector256(sines + i);
            Avx.Store(result + i, Fma.MultiplySubtract(a, cosine, Avx.Multiply(b, sine)));
            Avx.Store(result + pairs + i, Fma.MultiplyAdd(b, cosine, Avx.Multiply(a, sine)));
        }

        for (; i < pairs; i++)
        {
            float a = x[i],
                b = x[pairs + i];
            result[i] = a * cosines[i] - b * sines[i];
            result[pairs + i] = b * cosines[i] + a * sines[i];
        }
    }

    [MethodImpl(Hot)]
    internal static void RotateV512(float* x, float* cosines, float* sines, float* result, int pairs)
    {
        int i = 0;
        for (; i <= pairs - 16; i += 16)
        {
            Vector512<float> a = Avx512F.LoadVector512(x + i),
                b = Avx512F.LoadVector512(x + pairs + i),
                cosine = Avx512F.LoadVector512(cosines + i),
                sine = Avx512F.LoadVector512(sines + i);
            Avx512F.Store(result + i, Avx512F.FusedMultiplySubtract(a, cosine, Avx512F.Multiply(b, sine)));
            Avx512F.Store(result + pairs + i, Avx512F.FusedMultiplyAdd(b, cosine, Avx512F.Multiply(a, sine)));
        }

        for (; i < pairs; i++)
        {
            float a = x[i],
                b = x[pairs + i];
            result[i] = a * cosines[i] - b * sines[i];
            result[pairs + i] = b * cosines[i] + a * sines[i];
        }
    }

    /// <summary>There is no wider form: four bytes of a row lie together, and the next ones a cache line further.</summary>
    [MethodImpl(Hot)]
    internal static void ReadByteRowV128(sbyte* first, int columns, float scale, float factor, float* result)
    {
        Vector128<float> scales = Vector128.Create(scale),
            factors = Vector128.Create(factor);
        int i = 0;
        for (; i <= columns - BytePanels.LineColumns; i += BytePanels.LineColumns, first += BytePanels.LineBytes)
        {
            Vector128<short> shorts = Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(int*)first).AsSByte());
            (Vector128.ConvertToSingle(Vector128.WidenLower(shorts)) / scales * factors).Store(result + i);
        }

        ScalarKernels.ReadByteRow(first, columns - i, scale, factor, result + i);
    }

    [MethodImpl(Hot)]
    internal static void ToHalvesV128(float* x, Half* result, int count)
    {
        int i = 0;
        for (; i <= count - 8; i += 8)
        {
            Vector128<int> lower = HalfBitsV128(Vector128.Load((int*)(x + i))),
                upper = HalfBitsV128(Vector128.Load((int*)(x + i + 4)));
            Vector128.Narrow(lower.AsUInt32(), upper.AsUInt32()).Store((ushort*)(result + i));
        }

        ScalarKernels.ToHalves(x + i, result + i, count - i);
    }

    [MethodImpl(Hot)]
    internal static void ToHalvesV256(float* x, Half* result, int count)
    {
        int i = 0;
        for (; i <= count - 8; i += 8)
        {
            Vector256<int> bits = HalfBitsV256(Avx.LoadVector256((int*)(x + i)));
            // Packing works within halves; the third quarter goes to the second place.
            Vector256<long> packed = Avx2.PackUnsignedSaturate(bits, bits).AsInt64();
            KernelMath.StoreQuarterV256(Avx2.Permute4x64(packed, 0b10_00_10_00).AsSingle(), result + i);
        }

        ScalarKernels.ToHalves(x + i, result + i, count - i);
    }

    [MethodImpl(Hot)]
    internal static void ToHalvesV512(float* x, Half* result, int count)
    {
        int i = 0;
        for (; i <= count - 16; i += 16)
        {
            Vector512<int> bits = HalfBitsV512(Avx512F.LoadVector512((int*)(x + i)));
            Avx.Store((ushort*)(result + i), Avx512F.ConvertToVector256UInt16(bits.AsUInt32()));
        }

        ScalarKernels.ToHalves(x + i, result + i, count - i);
    }

    // The bits of F16 for those of F32, rounded half to even, each in the lower half of its place.
    [MethodImpl(Inline)]
    private static Vector128<int> HalfBitsV128(Vector128<int> bits)
    {
        Vector128<int> size = bits & Vector128.Create(SizeBits),
            sign = Vector128.ShiftRightLogical(bits ^ size, 16);
        Vector128<int> odd = (size << 31 - 13) >> 31;
        Vector128<int> normal = (size + Vector128.Create(HalfBias) - odd) >> 13;
        Vector128<int> small = Vector128.Create(SmallHalvesBits);
        Vector128<int> tiny = (size.AsSingle() + small.AsSingle()).AsInt32() - small;
        Vector128<int> special =
            Vector128.Create(0x7C00) | (Vector128.GreaterThan(size, Vector128.Create(InfinityBits)) & Vector128.Create(0x200));
        Vector128<int> half = Vector128.ConditionalSelect(
            Vector128.GreaterThan(Vector128.Create(LeastNormalHalfBits), size),
            tiny,
            normal
        );
        return Vector128.ConditionalSelect(Vector128.GreaterThan(Vector128.Create(HalfLimitBits), size), half, special) | sign;
    }

    [MethodImpl(Inline)]
    private static Vector256<int> HalfBitsV256(Vector256<int> bits)
    {
        Vector256<int> size = Avx2.And(bits, Vector256.Create(SizeBits)),
            sign = Avx2.ShiftRightLogical(Avx2.Xor(bits, size), 16);
        Vector256<int> odd = Avx2.ShiftRightArithmetic(Avx2.ShiftLeftLogical(size, 31 - 13), 31);
        Vector256<int> normal = Avx2.ShiftRightArithmetic(Avx2.Subtract(Avx2.Add(size, Vector256.Create(HalfBias)), odd), 13);
        Vector256<int> small = Vector256.Create(SmallHalvesBits);
        Vector256<int> tiny = Avx2.Subtract(Avx.Add(size.AsSingle(), small.AsSingle()).AsInt32(), small);
        Vector256<int> special = Avx2.Or(
            Vector256.Create(0x7C00),
            Avx2.And(Avx2.CompareGreaterThan(size, Vector256.Create(InfinityBits)), Vector256.Create(0x200))
        );
        Vector256<int> isTiny = Avx2.CompareGreaterThan(Vector256.Create(LeastNormalHalfBits), size),
            isNumber = Avx2.CompareGreaterThan(Vector256.Create(HalfLimitBits), size);
        return Avx2.Or(Avx2.BlendVariable(special, Avx2.BlendVariable(normal, tiny, isTiny), isNumber), sign);
    }

    [MethodImpl(Inline)]
    private static Vector512<int> HalfBitsV512(Vector512<int> bits)
    {
        Vector512<int> size = Avx512F.And(bits, Vector512.Create(SizeBits)),
            sign = Avx512F.ShiftRightLogical(Avx512F.Xor(bits, size), 16);
        Vector512<int> odd = Avx512F.ShiftRightArithmetic(Avx512F.ShiftLeftLogical(size, 31 - 13), 31);
        Vector512<int> normal = Avx512F.ShiftRightArithmetic(
            Avx512F.Subtract(Avx512F.Add(size, Vector512.Create(HalfBias)), odd),
            13
        );
        Vector512<int> small = Vector512.Create(SmallHalvesBits);
        Vector512<int> tiny = Avx512F.Subtract(Avx512F.Add(size.AsSingle(), small.AsSingle()).AsInt32(), small);
        Vector512<int> special = Avx512F.Or(
            Vector512.Create(0x7C00),
            Avx512F.And(Avx512F.CompareGreaterThan(size, Vector512.Create(InfinityBits)), Vector512.Create(0x200))
        );
        Vector512<int> isTiny = Avx512F.CompareGreaterThan(Vector512.Create(LeastNormalHalfBits), size),
            isNumber = Avx512F.CompareGreaterThan(Vector512.Create(HalfLimitBits), size);
        return Avx512F.Or(Avx512F.BlendVariable(special, Avx512F.BlendVariable(normal, tiny, isTiny), isNumber), sign);
    }

    [MethodImpl(Inline)]
    private static Vector128<float> ApplyV128(Vector128<float> x, UnaryKind kind) =>
        kind switch
        {
            UnaryKind.Swish => KernelMath.ActivateV128(x, Activation.Swish),
            UnaryKind.Gelu => KernelMath.ActivateV128(x, Activation.Gelu),
            UnaryKind.GeluTanh => KernelMath.ActivateV128(x, Activation.GeluTanh),
            UnaryKind.Sigmoid => KernelMath.ActivateV128(x, Activation.Sigmoid),
            _ => KernelMath.TanhV128(x),
        };

    [MethodImpl(Inline)]
    private static Vector256<float> ApplyV256(Vector256<float> x, UnaryKind kind) =>
        kind switch
        {
            UnaryKind.Swish => KernelMath.ActivateV256(x, Activation.Swish),
            UnaryKind.Gelu => KernelMath.ActivateV256(x, Activation.Gelu),
            UnaryKind.GeluTanh => KernelMath.ActivateV256(x, Activation.GeluTanh),
            UnaryKind.Sigmoid => KernelMath.ActivateV256(x, Activation.Sigmoid),
            _ => KernelMath.TanhV256(x),
        };

    [MethodImpl(Inline)]
    private static Vector512<float> ApplyV512(Vector512<float> x, UnaryKind kind) =>
        kind switch
        {
            UnaryKind.Swish => KernelMath.ActivateV512(x, Activation.Swish),
            UnaryKind.Gelu => KernelMath.ActivateV512(x, Activation.Gelu),
            UnaryKind.GeluTanh => KernelMath.ActivateV512(x, Activation.GeluTanh),
            UnaryKind.Sigmoid => KernelMath.ActivateV512(x, Activation.Sigmoid),
            _ => KernelMath.TanhV512(x),
        };

    // One by the root of the mean of the squares, of which those behind the whole vectors are still to be added. It is zero
    // when F32 is too small for their sum.
    private static float RootFactor(float squares, float* x, int whole, int columns, float epsilon)
    {
        for (int i = whole; i < columns; i++)
            squares += x[i] * x[i];
        return 1 / MathF.Sqrt(squares / columns + epsilon);
    }

    // Adds what is behind the whole vectors, there and to their sum.
    private static float MeanOfSum(float sum, float* x, float* y, float* result, int whole, int columns)
    {
        for (int i = whole; i < columns; i++)
        {
            result[i] = x[i] + y[i];
            sum += result[i];
        }

        return sum / columns;
    }

    /// <summary>
    /// The mean and the spread of a row. The mean of F32 sums is a little off, and the sum of the distances from it says by how
    /// much, which matters where it is large beside the spread.
    /// </summary>
    private readonly struct Moments
    {
        private readonly float _mean;

        internal Moments(float* row, int whole, int columns, float mean, float offs, float squares, float epsilon)
        {
            for (int i = whole; i < columns; i++)
            {
                float off = row[i] - mean;
                offs += off;
                squares += off * off;
            }

            _mean = mean;
            Rest = offs / columns;
            Factor = 1 / MathF.Sqrt(MathF.Max(squares / columns - Rest * Rest, 0) + epsilon);
        }

        /// <summary>What the mean lacks.</summary>
        internal float Rest { get; }

        internal float Factor { get; }

        /// <summary>Whether F32 is too small for the sums, or a number is none.</summary>
        internal bool IsTooLarge => !(Factor > 0);

        internal void Finish(float* gamma, float* beta, float* row, int whole, int columns)
        {
            for (int i = whole; i < columns; i++)
                row[i] = (row[i] - _mean - Rest) * Factor * gamma[i] + beta[i];
        }
    }
}
