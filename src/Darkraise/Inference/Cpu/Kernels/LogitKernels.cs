using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>What a search does with the scores of a vocabulary. <see cref="CpuKernels"/> describes the parameters.</summary>
internal static unsafe class LogitKernels
{
    private const MethodImplOptions Hot = MethodImplOptions.AggressiveOptimization;

    // Sums of F32 are moved to F64 after so many numbers, so that a large vocabulary loses nothing.
    private const int Block = 1024;

    [MethodImpl(Hot)]
    internal static float LogSumV128(float* x, int count)
    {
        int i = 0,
            whole = count & -4;
        Vector128<float> mosts = Vector128.Create(float.NegativeInfinity);
        for (; i < whole; i += 4)
            mosts = Vector128.MaxNative(mosts, Vector128.Load(x + i));
        float most = LargestOfRest(
            MathF.Max(MathF.Max(mosts.GetElement(0), mosts.GetElement(1)), MathF.Max(mosts.GetElement(2), mosts.GetElement(3))),
            x + whole,
            count - whole
        );
        if (float.IsNegativeInfinity(most))
            return most;

        mosts = Vector128.Create(most);
        double total = 0;
        for (i = 0; i < whole; )
        {
            Vector128<float> sum = Vector128<float>.Zero;
            for (int end = Math.Min(i + Block, whole); i < end; i += 4)
                sum += KernelMath.ExpV128(Vector128.Load(x + i) - mosts);
            total += KernelMath.SumV128(sum);
        }

        return LogOfSum(total, most, x + whole, count - whole);
    }

    [MethodImpl(Hot)]
    internal static float LogSumV256(float* x, int count)
    {
        int i = 0,
            whole = count & -8;
        Vector256<float> mosts = Vector256.Create(float.NegativeInfinity);
        for (; i < whole; i += 8)
            mosts = Avx.Max(mosts, Avx.LoadVector256(x + i));
        mosts = Avx.Max(mosts, Avx.Permute2x128(mosts, mosts, 1));
        mosts = Avx.Max(mosts, Avx.Permute(mosts, 0b01_00_11_10));
        mosts = Avx.Max(mosts, Avx.Permute(mosts, 0b10_11_00_01));
        float most = LargestOfRest(mosts.ToScalar(), x + whole, count - whole);
        if (float.IsNegativeInfinity(most))
            return most;

        mosts = Vector256.Create(most);
        double total = 0;
        for (i = 0; i < whole; )
        {
            Vector256<float> sum = Vector256<float>.Zero;
            for (int end = Math.Min(i + Block, whole); i < end; i += 8)
                sum = Avx.Add(sum, KernelMath.ExpV256(Avx.Subtract(Avx.LoadVector256(x + i), mosts)));
            total += KernelMath.SumV256(sum);
        }

        return LogOfSum(total, most, x + whole, count - whole);
    }

    [MethodImpl(Hot)]
    internal static float LogSumV512(float* x, int count)
    {
        int i = 0,
            whole = count & -16;
        Vector512<float> mosts = Vector512.Create(float.NegativeInfinity);
        for (; i < whole; i += 16)
            mosts = Avx512F.Max(mosts, Avx512F.LoadVector512(x + i));
        mosts = Avx512F.Max(mosts, Avx512F.Shuffle4x128(mosts, mosts, 0b01_00_11_10));
        mosts = Avx512F.Max(mosts, Avx512F.Shuffle4x128(mosts, mosts, 0b10_11_00_01));
        mosts = Avx512F.Max(mosts, Avx512F.Permute4x32(mosts, 0b01_00_11_10));
        mosts = Avx512F.Max(mosts, Avx512F.Permute4x32(mosts, 0b10_11_00_01));
        float most = LargestOfRest(mosts.ToScalar(), x + whole, count - whole);
        if (float.IsNegativeInfinity(most))
            return most;

        mosts = Vector512.Create(most);
        double total = 0;
        for (i = 0; i < whole; )
        {
            Vector512<float> sum = Vector512<float>.Zero;
            for (int end = Math.Min(i + Block, whole); i < end; i += 16)
                sum = Avx512F.Add(sum, KernelMath.ExpV512(Avx512F.Subtract(Avx512F.LoadVector512(x + i), mosts)));
            total += KernelMath.SumV512(sum);
        }

        return LogOfSum(total, most, x + whole, count - whole);
    }

    [MethodImpl(Hot)]
    internal static int FindAboveV128(float* x, int start, int count, float bound)
    {
        Vector128<float> bounds = Vector128.Create(bound);
        int i = start;
        for (; i <= count - 4; i += 4)
        {
            uint above = Vector128.GreaterThan(Vector128.Load(x + i), bounds).ExtractMostSignificantBits();
            if (above != 0)
                return i + BitOperations.TrailingZeroCount(above);
        }

        return ScalarKernels.FindAbove(x, i, count, bound);
    }

    [MethodImpl(Hot)]
    internal static int FindAboveV256(float* x, int start, int count, float bound)
    {
        Vector256<float> bounds = Vector256.Create(bound);
        int i = start;
        for (; i <= count - 8; i += 8)
        {
            int above = Avx.MoveMask(Avx.CompareGreaterThan(Avx.LoadVector256(x + i), bounds));
            if (above != 0)
                return i + BitOperations.TrailingZeroCount(above);
        }

        return ScalarKernels.FindAbove(x, i, count, bound);
    }

    [MethodImpl(Hot)]
    internal static int FindAboveV512(float* x, int start, int count, float bound)
    {
        Vector512<float> bounds = Vector512.Create(bound);
        int i = start;
        for (; i <= count - 16; i += 16)
        {
            ulong above = Avx512F.CompareGreaterThan(Avx512F.LoadVector512(x + i), bounds).ExtractMostSignificantBits();
            if (above != 0)
                return i + BitOperations.TrailingZeroCount(above);
        }

        return ScalarKernels.FindAbove(x, i, count, bound);
    }

    private static float LargestOfRest(float most, float* rest, int count)
    {
        for (int i = 0; i < count; i++)
            most = MathF.Max(most, rest[i]);
        return most;
    }

    private static float LogOfSum(double total, float most, float* rest, int count)
    {
        for (int i = 0; i < count; i++)
            total += MathF.Exp(rest[i] - most);
        return (float)(most + Math.Log(total));
    }
}
