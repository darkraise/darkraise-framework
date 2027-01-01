using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>What the products with blocks have in common, and how a row is made ready for them.</summary>
/// <remarks>
/// None of them may use a fused multiplication, which would round otherwise than the scalar form. See <see cref="KernelMath"/>
/// about the classes that the wide forms call.
/// </remarks>
internal static unsafe class BlockMath
{
    private const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;
    private const int Columns = QuantizedBlock.Columns;

    [SkipLocalsInit]
    internal static bool QuantizeV128(float* x, QuantizedBlock* block)
    {
        byte* magnitudes = stackalloc byte[Columns];
        sbyte* signs = stackalloc sbyte[Columns];
        block->Inverse = ByteKernels.QuantizeV128(x, Columns, magnitudes, signs);
        SumNumbersV128(magnitudes, signs, block);
        return !float.IsNaN(block->Inverse);
    }

    [SkipLocalsInit]
    internal static bool QuantizeV256(float* x, QuantizedBlock* block)
    {
        byte* magnitudes = stackalloc byte[Columns];
        sbyte* signs = stackalloc sbyte[Columns];
        block->Inverse = ByteKernels.QuantizeV256(x, Columns, magnitudes, signs);
        SumNumbersV128(magnitudes, signs, block);
        return !float.IsNaN(block->Inverse);
    }

    [SkipLocalsInit]
    internal static bool QuantizeV512(float* x, QuantizedBlock* block)
    {
        byte* magnitudes = stackalloc byte[Columns];
        sbyte* signs = stackalloc sbyte[Columns];
        block->Inverse = ByteKernels.QuantizeV512(x, Columns, magnitudes, signs);
        SumNumbersV128(magnitudes, signs, block);
        return !float.IsNaN(block->Inverse);
    }

    /// <summary>
    /// Products of bytes, two neighbours added. The first ones are from 0 to 127 and the second ones so small that no sum passes
    /// 16 bits.
    /// </summary>
    [MethodImpl(Inline)]
    internal static Vector128<short> MultiplyBytesV128(Vector128<byte> a, Vector128<sbyte> b)
    {
        if (!AdvSimd.Arm64.IsSupported)
            return Ssse3.MultiplyAddAdjacent(a, b);
        return AdvSimd.Arm64.AddPairwise(
            AdvSimd.MultiplyWideningLower(a.AsSByte().GetLower(), b.GetLower()),
            AdvSimd.MultiplyWideningUpper(a.AsSByte(), b)
        );
    }

    /// <summary>Products of 16-bit numbers, two neighbours added.</summary>
    [MethodImpl(Inline)]
    internal static Vector128<int> MultiplyShortsV128(Vector128<short> a, Vector128<short> b)
    {
        if (!AdvSimd.Arm64.IsSupported)
            return Sse2.MultiplyAddAdjacent(a, b);
        return AdvSimd.Arm64.AddPairwise(
            AdvSimd.MultiplyWideningLower(a.GetLower(), b.GetLower()),
            AdvSimd.MultiplyWideningUpper(a, b)
        );
    }

    /// <summary>Four bytes of one table, each beside that of another, as 16-bit numbers.</summary>
    [MethodImpl(Inline)]
    internal static Vector128<short> PairV128(byte* first, byte* second)
    {
        Vector128<uint> a = Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(uint*)first).AsByte())),
            b = Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(uint*)second).AsByte()));
        return (a | b << 16).AsInt16();
    }

    /// <summary>As <see cref="PairV128(byte*, byte*)"/>, for bytes with a sign.</summary>
    [MethodImpl(Inline)]
    internal static Vector128<short> PairV128(sbyte* first, sbyte* second)
    {
        Vector128<int> a = Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(int*)first).AsSByte())),
            b = Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(int*)second).AsSByte()));
        return (a & Vector128.Create(0xFFFF) | b << 16).AsInt16();
    }

    /// <summary>Eight bytes of one table, each beside that of another, as 16-bit numbers.</summary>
    [MethodImpl(Inline)]
    internal static Vector256<short> PairV256(byte* first, byte* second)
    {
        Vector256<int> a = Avx2.ConvertToVector256Int32(first),
            b = Avx2.ConvertToVector256Int32(second);
        return Avx2.Or(a, Avx2.ShiftLeftLogical(b, 16)).AsInt16();
    }

    /// <summary>As <see cref="PairV256(byte*, byte*)"/>, for bytes with a sign.</summary>
    [MethodImpl(Inline)]
    internal static Vector256<short> PairV256(sbyte* first, sbyte* second)
    {
        Vector256<int> a = Avx2.ConvertToVector256Int32(first),
            b = Avx2.ConvertToVector256Int32(second);
        return Avx2.Blend(a.AsInt16(), Avx2.ShiftLeftLogical(b, 16).AsInt16(), 0b10101010);
    }

    /// <summary>Sixteen bytes of one table, each beside that of another, as 16-bit numbers.</summary>
    [MethodImpl(Inline)]
    internal static Vector512<short> PairV512(byte* first, byte* second)
    {
        Vector512<int> a = Avx512F.ConvertToVector512Int32(Avx2.ConvertToVector256Int16(first)),
            b = Avx512F.ConvertToVector512Int32(Avx2.ConvertToVector256Int16(second));
        return Avx512F.Or(a, Avx512F.ShiftLeftLogical(b, 16)).AsInt16();
    }

    /// <summary>As <see cref="PairV512(byte*, byte*)"/>, for bytes with a sign.</summary>
    [MethodImpl(Inline)]
    internal static Vector512<short> PairV512(sbyte* first, sbyte* second)
    {
        Vector512<int> a = Avx512F.ConvertToVector512Int32(Avx2.ConvertToVector256Int16(first)),
            b = Avx512F.ConvertToVector512Int32(Avx2.ConvertToVector256Int16(second));
        return Avx512F.Or(Avx512F.And(a, Vector512.Create(0xFFFF)), Avx512F.ShiftLeftLogical(b, 16)).AsInt16();
    }

    // Puts sizes and signs together again and adds them up. There is no wider form: it is done once for a row of the left side,
    // and a product then reads the row many times.
    private static void SumNumbersV128(byte* magnitudes, sbyte* signs, QuantizedBlock* block)
    {
        for (int i = 0; i < Columns; i += 32)
        {
            short sum = 0,
                negatives = 0;
            for (int half = 0; half < 2; half++)
            {
                int place = i + half * 16;
                Vector128<sbyte> sign = Vector128.Load(signs + place),
                    size = Vector128.Load(magnitudes + place).AsSByte();
                Vector128<sbyte> q = (size ^ sign) - sign;
                q.Store(block->Numbers + place);
                (Vector128<short> lower, Vector128<short> upper) = Vector128.Widen(q);
                short part = Vector128.Sum(lower + upper);
                block->HalfSums[place / 16] = part;
                sum += part;
                (lower, upper) = Vector128.Widen(size & sign);
                negatives += Vector128.Sum(lower + upper);
            }

            block->Sums[i / 32] = sum;
            block->Negatives[i / 32] = negatives;
        }
    }
}
