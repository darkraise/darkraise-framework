using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu.Kernels;

/// <summary>What several kernels do with one vector.</summary>
/// <remarks>
/// The forms of 256 and 512 bits call the classes of the instructions and never the operators of <see cref="Vector256{T}"/>:
/// in a native program that asks for AVX2 only at run time each of those operators becomes two of 128 bits.
/// </remarks>
internal static unsafe class KernelMath
{
    private const MethodImplOptions Inline = MethodImplOptions.AggressiveInlining;

    // Between them 2^n is a normal number, and below them so are the powers times what they are multiplied with here. A
    // processor takes many times as long for a smaller one.
    private const float LowestExponent = -80;
    private const float HighestExponent = 88;

    // 1.5 * 2^23. A small number added to it is rounded to a whole one, half to even, which then stands in the lowest bits.
    internal const float Rounding = 12582912;
    internal const int RoundingBits = 0x4B400000;

    // ln 2 in two parts. The first has so few bits that its product with n is exact.
    private const float Log2 = 1.44269504f;
    private const float Ln2Upper = 0.693359375f;
    private const float Ln2Lower = -2.12194440e-4f;

    // e^r = 1 + r + r^2 * (C0 + C1 r + C2 r^2 + C3 r^3 + C4 r^4) with a relative error of 3.1e-9 for |r| <= ln 2 / 2.
    private const float C0 = 0.49999994f;
    private const float C1 = 0.1666652f;
    private const float C2 = 0.041668393f;
    private const float C3 = 0.008368781f;
    private const float C4 = 0.0013814467f;

    // The normal distribution, as in ScalarKernels.
    private const float RootHalf = 0.70710678f;
    private const float TailSlope = 0.3275911f;
    private const float Tail0 = 0.254829592f;
    private const float Tail1 = -0.284496736f;
    private const float Tail2 = 1.421413741f;
    private const float Tail3 = -1.453152027f;
    private const float Tail4 = 1.061405429f;

    // 2u = Steep0 x + Steep1 x^3 in the other form of Gelu, x / 2 * (1 + tanh u) = x / (1 + e^-2u).
    private const float Steep0 = 1.5957691f;
    private const float Steep1 = 0.07135482f;

    // tanh x = x + x^3 * (H0 + H1 x^2 + H2 x^4 + H3 x^6 + H4 x^8) below the limit, and 1 - 2 / (e^2x + 1) above it.
    private const float TanhLimit = 0.625f;
    private const float H0 = -3.33332819422e-1f;
    private const float H1 = 1.33314422036e-1f;
    private const float H2 = -5.37397155531e-2f;
    private const float H3 = 2.06390887954e-2f;
    private const float H4 = -5.70498872745e-3f;

    private const float HalfScale = 5.192296858534828e33f; // 2^112, the difference of the two biases

    // The bits of F16 where F32 has the lowest ones of its exponent: sign and size, the size, and the largest finite size.
    private const int HalfBits = unchecked((int)0x8FFFE000);
    private const int HalfSizeBits = 0x0FFFE000;
    private const int LargestHalf = 0x0F7FE000;

    /// <summary>
    /// e^x within 1e-7 of itself. Below -80 and above 88 it stays what it is there, so it is never zero or infinite. What is no
    /// number stays none.
    /// </summary>
    [MethodImpl(Inline)]
    internal static Vector128<float> ExpV128(Vector128<float> x)
    {
        x = Vector128.MinNative(Vector128.Create(HighestExponent), Vector128.MaxNative(Vector128.Create(LowestExponent), x));
        Vector128<float> shifted = Vector128.MultiplyAddEstimate(x, Vector128.Create(Log2), Vector128.Create(Rounding));
        Vector128<float> n = shifted - Vector128.Create(Rounding);
        Vector128<float> r = Vector128.MultiplyAddEstimate(n, Vector128.Create(-Ln2Upper), x);
        r = Vector128.MultiplyAddEstimate(n, Vector128.Create(-Ln2Lower), r);
        Vector128<float> p = Vector128.MultiplyAddEstimate(r, Vector128.Create(C4), Vector128.Create(C3));
        p = Vector128.MultiplyAddEstimate(p, r, Vector128.Create(C2));
        p = Vector128.MultiplyAddEstimate(p, r, Vector128.Create(C1));
        p = Vector128.MultiplyAddEstimate(p, r, Vector128.Create(C0));
        p = Vector128.MultiplyAddEstimate(p, r * r, r) + Vector128<float>.One;
        return p * ((shifted.AsInt32() + Vector128.Create(127)) << 23).AsSingle();
    }

    [MethodImpl(Inline)]
    internal static Vector256<float> ExpV256(Vector256<float> x)
    {
        // The second operand is what comes out when one is not a number.
        x = Avx.Min(Vector256.Create(HighestExponent), Avx.Max(Vector256.Create(LowestExponent), x));
        Vector256<float> shifted = Fma.MultiplyAdd(x, Vector256.Create(Log2), Vector256.Create(Rounding));
        Vector256<float> n = Avx.Subtract(shifted, Vector256.Create(Rounding));
        Vector256<float> r = Fma.MultiplyAdd(n, Vector256.Create(-Ln2Upper), x);
        r = Fma.MultiplyAdd(n, Vector256.Create(-Ln2Lower), r);
        Vector256<float> p = Fma.MultiplyAdd(r, Vector256.Create(C4), Vector256.Create(C3));
        p = Fma.MultiplyAdd(p, r, Vector256.Create(C2));
        p = Fma.MultiplyAdd(p, r, Vector256.Create(C1));
        p = Fma.MultiplyAdd(p, r, Vector256.Create(C0));
        p = Avx.Add(Fma.MultiplyAdd(p, Avx.Multiply(r, r), r), Vector256.Create(1f));
        Vector256<int> power = Avx2.ShiftLeftLogical(Avx2.Add(shifted.AsInt32(), Vector256.Create(127)), 23);
        return Avx.Multiply(p, power.AsSingle());
    }

    [MethodImpl(Inline)]
    internal static Vector512<float> ExpV512(Vector512<float> x)
    {
        x = Avx512F.Min(Vector512.Create(HighestExponent), Avx512F.Max(Vector512.Create(LowestExponent), x));
        Vector512<float> shifted = Avx512F.FusedMultiplyAdd(x, Vector512.Create(Log2), Vector512.Create(Rounding));
        Vector512<float> n = Avx512F.Subtract(shifted, Vector512.Create(Rounding));
        Vector512<float> r = Avx512F.FusedMultiplyAdd(n, Vector512.Create(-Ln2Upper), x);
        r = Avx512F.FusedMultiplyAdd(n, Vector512.Create(-Ln2Lower), r);
        Vector512<float> p = Avx512F.FusedMultiplyAdd(r, Vector512.Create(C4), Vector512.Create(C3));
        p = Avx512F.FusedMultiplyAdd(p, r, Vector512.Create(C2));
        p = Avx512F.FusedMultiplyAdd(p, r, Vector512.Create(C1));
        p = Avx512F.FusedMultiplyAdd(p, r, Vector512.Create(C0));
        p = Avx512F.Add(Avx512F.FusedMultiplyAdd(p, Avx512F.Multiply(r, r), r), Vector512.Create(1f));
        Vector512<int> power = Avx512F.ShiftLeftLogical(Avx512F.Add(shifted.AsInt32(), Vector512.Create(127)), 23);
        return Avx512F.Multiply(p, power.AsSingle());
    }

    [MethodImpl(Inline)]
    internal static Vector128<float> ActivateV128(Vector128<float> x, Activation activation) =>
        activation switch
        {
            Activation.Relu => Vector128.MaxNative(Vector128<float>.Zero, x),
            Activation.Swish => SwishV128(x),
            Activation.Gelu => GeluV128(x),
            Activation.GeluTanh => GeluTanhV128(x),
            Activation.Sigmoid => GateV128(Vector128<float>.One, x),
            _ => x,
        };

    [MethodImpl(Inline)]
    internal static Vector256<float> ActivateV256(Vector256<float> x, Activation activation) =>
        activation switch
        {
            Activation.Relu => Avx.Max(Vector256<float>.Zero, x),
            Activation.Swish => SwishV256(x),
            Activation.Gelu => GeluV256(x),
            Activation.GeluTanh => GeluTanhV256(x),
            Activation.Sigmoid => GateV256(Vector256.Create(1f), x),
            _ => x,
        };

    [MethodImpl(Inline)]
    internal static Vector512<float> ActivateV512(Vector512<float> x, Activation activation) =>
        activation switch
        {
            Activation.Relu => Avx512F.Max(Vector512<float>.Zero, x),
            Activation.Swish => SwishV512(x),
            Activation.Gelu => GeluV512(x),
            Activation.GeluTanh => GeluTanhV512(x),
            Activation.Sigmoid => GateV512(Vector512.Create(1f), x),
            _ => x,
        };

    [MethodImpl(Inline)]
    internal static Vector128<float> TanhV128(Vector128<float> x)
    {
        Vector128<float> squares = x * x;
        Vector128<float> p = Vector128.MultiplyAddEstimate(squares, Vector128.Create(H4), Vector128.Create(H3));
        p = Vector128.MultiplyAddEstimate(p, squares, Vector128.Create(H2));
        p = Vector128.MultiplyAddEstimate(p, squares, Vector128.Create(H1));
        p = Vector128.MultiplyAddEstimate(p, squares, Vector128.Create(H0));
        Vector128<float> small = Vector128.MultiplyAddEstimate(x * squares, p, x);
        Vector128<float> size = Vector128.Abs(x);
        Vector128<float> large = Vector128<float>.One - Vector128.Create(2f) / (ExpV128(size + size) + Vector128<float>.One);
        large |= x & Vector128.Create(-0f);
        return Vector128.ConditionalSelect(Vector128.LessThan(size, Vector128.Create(TanhLimit)), small, large);
    }

    [MethodImpl(Inline)]
    internal static Vector256<float> TanhV256(Vector256<float> x)
    {
        Vector256<float> squares = Avx.Multiply(x, x);
        Vector256<float> p = Fma.MultiplyAdd(squares, Vector256.Create(H4), Vector256.Create(H3));
        p = Fma.MultiplyAdd(p, squares, Vector256.Create(H2));
        p = Fma.MultiplyAdd(p, squares, Vector256.Create(H1));
        p = Fma.MultiplyAdd(p, squares, Vector256.Create(H0));
        Vector256<float> small = Fma.MultiplyAdd(Avx.Multiply(x, squares), p, x);
        Vector256<float> signBit = Vector256.Create(-0f),
            one = Vector256.Create(1f);
        Vector256<float> size = Avx.AndNot(signBit, x);
        Vector256<float> power = Avx.Add(ExpV256(Avx.Add(size, size)), one);
        Vector256<float> large = Avx.Subtract(one, Avx.Divide(Vector256.Create(2f), power));
        large = Avx.Or(large, Avx.And(x, signBit));
        return Avx.BlendVariable(large, small, Avx.CompareLessThan(size, Vector256.Create(TanhLimit)));
    }

    [MethodImpl(Inline)]
    internal static Vector512<float> TanhV512(Vector512<float> x)
    {
        Vector512<float> squares = Avx512F.Multiply(x, x);
        Vector512<float> p = Avx512F.FusedMultiplyAdd(squares, Vector512.Create(H4), Vector512.Create(H3));
        p = Avx512F.FusedMultiplyAdd(p, squares, Vector512.Create(H2));
        p = Avx512F.FusedMultiplyAdd(p, squares, Vector512.Create(H1));
        p = Avx512F.FusedMultiplyAdd(p, squares, Vector512.Create(H0));
        Vector512<float> small = Avx512F.FusedMultiplyAdd(Avx512F.Multiply(x, squares), p, x);
        Vector512<int> sign = Avx512F.And(x.AsInt32(), Vector512.Create(int.MinValue));
        Vector512<float> one = Vector512.Create(1f),
            size = Avx512F.Xor(x.AsInt32(), sign).AsSingle();
        Vector512<float> power = Avx512F.Add(ExpV512(Avx512F.Add(size, size)), one);
        Vector512<float> large = Avx512F.Subtract(one, Avx512F.Divide(Vector512.Create(2f), power));
        large = Avx512F.Or(large.AsInt32(), sign).AsSingle();
        return Avx512F.BlendVariable(large, small, Avx512F.CompareLessThan(size, Vector512.Create(TanhLimit)));
    }

    [MethodImpl(Inline)]
    internal static float SumV128(Vector128<float> v) => Vector128.Sum(v);

    [MethodImpl(Inline)]
    internal static float SumV256(Vector256<float> v)
    {
        v = Avx.Add(v, Avx.Permute2x128(v, v, 1));
        v = Avx.Add(v, Avx.Permute(v, 0b01_00_11_10));
        return Avx.Add(v, Avx.Permute(v, 0b10_11_00_01)).ToScalar();
    }

    [MethodImpl(Inline)]
    internal static float SumV512(Vector512<float> v)
    {
        v = Avx512F.Add(v, Avx512F.Shuffle4x128(v, v, 0b01_00_11_10));
        v = Avx512F.Add(v, Avx512F.Shuffle4x128(v, v, 0b10_11_00_01));
        v = Avx512F.Add(v, Avx512F.Permute4x32(v, 0b01_00_11_10));
        return Avx512F.Add(v, Avx512F.Permute4x32(v, 0b10_11_00_01)).ToScalar();
    }

    /// <summary>The sums of four vectors.</summary>
    [MethodImpl(Inline)]
    internal static Vector128<float> SumEachV128(
        Vector128<float> a,
        Vector128<float> b,
        Vector128<float> c,
        Vector128<float> d
    ) => Vector128.Create(Vector128.Sum(a), Vector128.Sum(b), Vector128.Sum(c), Vector128.Sum(d));

    /// <summary>The sums of four vectors, in the lowest quarter of the result.</summary>
    [MethodImpl(Inline)]
    internal static Vector256<float> SumEachV256(Vector256<float> a, Vector256<float> b, Vector256<float> c, Vector256<float> d)
    {
        a = Avx.Add(Avx.UnpackLow(a, b), Avx.UnpackHigh(a, b));
        c = Avx.Add(Avx.UnpackLow(c, d), Avx.UnpackHigh(c, d));
        a = Avx.Add(Avx.Shuffle(a, c, 0b01_00_01_00), Avx.Shuffle(a, c, 0b11_10_11_10));
        return Avx.Add(a, Avx.Permute2x128(a, a, 1));
    }

    [MethodImpl(Inline)]
    internal static Vector512<float> SumEachV512(Vector512<float> a, Vector512<float> b, Vector512<float> c, Vector512<float> d)
    {
        a = Avx512F.Add(Avx512F.UnpackLow(a, b), Avx512F.UnpackHigh(a, b));
        c = Avx512F.Add(Avx512F.UnpackLow(c, d), Avx512F.UnpackHigh(c, d));
        a = Avx512F.Add(Avx512F.Shuffle(a, c, 0b01_00_01_00), Avx512F.Shuffle(a, c, 0b11_10_11_10));
        a = Avx512F.Add(a, Avx512F.Shuffle4x128(a, a, 0b01_00_11_10));
        return Avx512F.Add(a, Avx512F.Shuffle4x128(a, a, 0b10_11_00_01));
    }

    /// <summary>Stores the lowest 16 bytes.</summary>
    [MethodImpl(Inline)]
    internal static void StoreQuarterV256(Vector256<float> v, void* target) => v.GetLower().Store((float*)target);

    [MethodImpl(Inline)]
    internal static void StoreQuarterV512(Vector512<float> v, void* target) => v.GetLower().GetLower().Store((float*)target);

    /// <summary>Reads numbers of F16, each exactly. Infinity becomes what is no number, as it is an error either way.</summary>
    [MethodImpl(Inline)]
    internal static Vector128<float> LoadHalvesV128(short* source)
    {
        Vector128<int> bits = Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(long*)source).AsInt16()) << 13;
        Vector128<int> special = Vector128.GreaterThan(bits & Vector128.Create(HalfSizeBits), Vector128.Create(LargestHalf));
        Vector128<float> number = (bits & Vector128.Create(HalfBits)).AsSingle() * Vector128.Create(HalfScale);
        return number | special.AsSingle();
    }

    [MethodImpl(Inline)]
    internal static Vector256<float> LoadHalvesV256(short* source)
    {
        Vector256<int> bits = Avx2.ShiftLeftLogical(Avx2.ConvertToVector256Int32(source), 13);
        Vector256<int> special = Avx2.CompareGreaterThan(
            Avx2.And(bits, Vector256.Create(HalfSizeBits)),
            Vector256.Create(LargestHalf)
        );
        Vector256<float> number = Avx2.And(bits, Vector256.Create(HalfBits)).AsSingle();
        return Avx.Or(Avx.Multiply(number, Vector256.Create(HalfScale)), special.AsSingle());
    }

    [MethodImpl(Inline)]
    internal static Vector512<float> LoadHalvesV512(short* source)
    {
        Vector512<int> bits = Avx512F.ShiftLeftLogical(Avx512F.ConvertToVector512Int32(Avx.LoadVector256(source)), 13);
        Vector512<int> special = Avx512F.CompareGreaterThan(
            Avx512F.And(bits, Vector512.Create(HalfSizeBits)),
            Vector512.Create(LargestHalf)
        );
        Vector512<float> number = Avx512F.And(bits, Vector512.Create(HalfBits)).AsSingle();
        return Avx512F.Or(Avx512F.Multiply(number, Vector512.Create(HalfScale)).AsInt32(), special).AsSingle();
    }

    [MethodImpl(Inline)]
    private static Vector128<float> SwishV128(Vector128<float> x) => GateV128(x, x);

    [MethodImpl(Inline)]
    private static Vector128<float> GeluTanhV128(Vector128<float> x) =>
        GateV128(x, Vector128.MultiplyAddEstimate(x * x, Vector128.Create(Steep1), Vector128.Create(Steep0)) * x);

    // x / (1 + e^-y). Where the power stays at its highest, it is infinite instead, so that no x is large enough to come back
    // from it.
    [MethodImpl(Inline)]
    private static Vector128<float> GateV128(Vector128<float> x, Vector128<float> y)
    {
        Vector128<float> power = Vector128<float>.One + ExpV128(-y);
        Vector128<float> isFar = Vector128.LessThan(y, Vector128.Create(-HighestExponent));
        return x / Vector128.ConditionalSelect(isFar, Vector128.Create(float.PositiveInfinity), power);
    }

    [MethodImpl(Inline)]
    private static Vector256<float> SwishV256(Vector256<float> x) => GateV256(x, x);

    [MethodImpl(Inline)]
    private static Vector256<float> GeluTanhV256(Vector256<float> x)
    {
        Vector256<float> slope = Fma.MultiplyAdd(Avx.Multiply(x, x), Vector256.Create(Steep1), Vector256.Create(Steep0));
        return GateV256(x, Avx.Multiply(slope, x));
    }

    [MethodImpl(Inline)]
    private static Vector256<float> GateV256(Vector256<float> x, Vector256<float> y)
    {
        Vector256<float> power = Avx.Add(Vector256.Create(1f), ExpV256(Avx.Xor(y, Vector256.Create(-0f))));
        Vector256<float> isFar = Avx.CompareLessThan(y, Vector256.Create(-HighestExponent));
        return Avx.Divide(x, Avx.BlendVariable(power, Vector256.Create(float.PositiveInfinity), isFar));
    }

    [MethodImpl(Inline)]
    private static Vector512<float> SwishV512(Vector512<float> x) => GateV512(x, x);

    [MethodImpl(Inline)]
    private static Vector512<float> GeluTanhV512(Vector512<float> x)
    {
        Vector512<float> squares = Avx512F.Multiply(x, x);
        Vector512<float> slope = Avx512F.FusedMultiplyAdd(squares, Vector512.Create(Steep1), Vector512.Create(Steep0));
        return GateV512(x, Avx512F.Multiply(slope, x));
    }

    [MethodImpl(Inline)]
    private static Vector512<float> GateV512(Vector512<float> x, Vector512<float> y)
    {
        Vector512<float> power = Avx512F.Add(Vector512.Create(1f), ExpV512(Avx512F.Subtract(Vector512<float>.Zero, y)));
        Vector512<float> isFar = Avx512F.CompareLessThan(y, Vector512.Create(-HighestExponent));
        return Avx512F.Divide(x, Avx512F.BlendVariable(power, Vector512.Create(float.PositiveInfinity), isFar));
    }

    [MethodImpl(Inline)]
    private static Vector128<float> GeluV128(Vector128<float> x)
    {
        Vector128<float> size = Vector128.Abs(x);
        Vector128<float> z = size * Vector128.Create(RootHalf);
        Vector128<float> t =
            Vector128<float>.One / Vector128.MultiplyAddEstimate(z, Vector128.Create(TailSlope), Vector128<float>.One);
        Vector128<float> p = Vector128.MultiplyAddEstimate(t, Vector128.Create(Tail4), Vector128.Create(Tail3));
        p = Vector128.MultiplyAddEstimate(p, t, Vector128.Create(Tail2));
        p = Vector128.MultiplyAddEstimate(p, t, Vector128.Create(Tail1));
        p = Vector128.MultiplyAddEstimate(p, t, Vector128.Create(Tail0));
        Vector128<float> tail = p * t * Vector128.Create(0.5f) * ExpV128(-(z * z)) * size;
        return Vector128.ConditionalSelect(Vector128.LessThan(x, Vector128<float>.Zero), -tail, x - tail);
    }

    [MethodImpl(Inline)]
    private static Vector256<float> GeluV256(Vector256<float> x)
    {
        Vector256<float> signBit = Vector256.Create(-0f);
        Vector256<float> size = Avx.AndNot(signBit, x);
        Vector256<float> z = Avx.Multiply(size, Vector256.Create(RootHalf));
        Vector256<float> one = Vector256.Create(1f);
        Vector256<float> t = Avx.Divide(one, Fma.MultiplyAdd(z, Vector256.Create(TailSlope), one));
        Vector256<float> p = Fma.MultiplyAdd(t, Vector256.Create(Tail4), Vector256.Create(Tail3));
        p = Fma.MultiplyAdd(p, t, Vector256.Create(Tail2));
        p = Fma.MultiplyAdd(p, t, Vector256.Create(Tail1));
        p = Fma.MultiplyAdd(p, t, Vector256.Create(Tail0));
        Vector256<float> power = ExpV256(Avx.Xor(Avx.Multiply(z, z), signBit));
        Vector256<float> tail = Avx.Multiply(Avx.Multiply(p, t), Vector256.Create(0.5f));
        tail = Avx.Multiply(Avx.Multiply(tail, power), size);
        // The highest bit of x chooses.
        return Avx.BlendVariable(Avx.Subtract(x, tail), Avx.Xor(tail, signBit), x);
    }

    [MethodImpl(Inline)]
    private static Vector512<float> GeluV512(Vector512<float> x)
    {
        Vector512<float> size = Avx512F.And(x.AsInt32(), Vector512.Create(0x7FFFFFFF)).AsSingle();
        Vector512<float> z = Avx512F.Multiply(size, Vector512.Create(RootHalf));
        Vector512<float> one = Vector512.Create(1f);
        Vector512<float> t = Avx512F.Divide(one, Avx512F.FusedMultiplyAdd(z, Vector512.Create(TailSlope), one));
        Vector512<float> p = Avx512F.FusedMultiplyAdd(t, Vector512.Create(Tail4), Vector512.Create(Tail3));
        p = Avx512F.FusedMultiplyAdd(p, t, Vector512.Create(Tail2));
        p = Avx512F.FusedMultiplyAdd(p, t, Vector512.Create(Tail1));
        p = Avx512F.FusedMultiplyAdd(p, t, Vector512.Create(Tail0));
        Vector512<float> power = ExpV512(Avx512F.Multiply(Avx512F.Subtract(Vector512<float>.Zero, z), z));
        Vector512<float> tail = Avx512F.Multiply(Avx512F.Multiply(p, t), Vector512.Create(0.5f));
        tail = Avx512F.Multiply(Avx512F.Multiply(tail, power), size);
        return Avx512F.BlendVariable(
            Avx512F.Subtract(x, tail),
            Avx512F.Subtract(Vector512<float>.Zero, tail),
            Avx512F.CompareLessThan(x, Vector512<float>.Zero)
        );
    }
}
