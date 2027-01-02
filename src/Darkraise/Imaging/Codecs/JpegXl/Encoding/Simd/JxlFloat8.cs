using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Simd;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;

// The encoder's float vector: always eight lanes, so a sum over lanes adds in one order and the encoded bytes do not
// depend on the processor. .NET runs it as two 128-bit halves where 256-bit vectors are not accelerated.
// MulAdd rounds twice. The decoder's lanes fuse it, which without hardware FMA is a library call per lane; the reference
// build of tools/conformance/jxl_encode_build.py rounds twice too, so stage values compare exactly.
internal readonly struct JxlFloat8(Vector256<float> value) : IJxlLane<JxlFloat8>
{
    public Vector256<float> Value { get; } = value;

    public static int Count => 8;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Load(ReadOnlySpan<float> values) => new(Vector256.Create(values));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 LoadIntegers(ReadOnlySpan<int> values) => new(Vector256.ConvertToSingle(Vector256.Create(values)));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Load(ref float first, nuint offset) => new(Vector256.LoadUnsafe(ref first, offset));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(JxlFloat8 value, Span<float> values) => value.Value.CopyTo(values);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(JxlFloat8 value, ref float first, nuint offset) => value.Value.StoreUnsafe(ref first, offset);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Splat(float value) => new(Vector256.Create(value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 operator +(JxlFloat8 a, JxlFloat8 b) => new(a.Value + b.Value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 operator -(JxlFloat8 a, JxlFloat8 b) => new(a.Value - b.Value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 operator *(JxlFloat8 a, JxlFloat8 b) => new(a.Value * b.Value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 operator /(JxlFloat8 a, JxlFloat8 b) => new(a.Value / b.Value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 MulAdd(JxlFloat8 a, JxlFloat8 b, JxlFloat8 c) => new((a.Value * b.Value) + c.Value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Abs(JxlFloat8 value) => new(Vector256.Abs(value.Value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Sqrt(JxlFloat8 value) => new(Vector256.Sqrt(value.Value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Floor(JxlFloat8 value) => new(Vector256.Floor(value.Value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Min(JxlFloat8 a, JxlFloat8 b) => new(Vector256.Min(a.Value, b.Value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 Max(JxlFloat8 a, JxlFloat8 b) => new(Vector256.Max(a.Value, b.Value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 CopySign(JxlFloat8 magnitude, JxlFloat8 sign) => new(Vector256.CopySign(magnitude.Value, sign.Value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 IfLess(JxlFloat8 a, JxlFloat8 b, JxlFloat8 then, JxlFloat8 otherwise) =>
        new(Vector256.ConditionalSelect(Vector256.LessThan(a.Value, b.Value), then.Value, otherwise.Value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 IfLessOrEqual(JxlFloat8 a, JxlFloat8 b, JxlFloat8 then, JxlFloat8 otherwise) =>
        new(Vector256.ConditionalSelect(Vector256.LessThanOrEqual(a.Value, b.Value), then.Value, otherwise.Value));

    public static JxlFloat8 Mantissa(JxlFloat8 value, out JxlFloat8 exponent)
    {
        Vector256<int> bits = value.Value.AsInt32();
        Vector256<int> shifted = Vector256.ShiftRightArithmetic(bits - Vector256.Create(0x3f2aaaab), 23);
        exponent = new(Vector256.ConvertToSingle(shifted));
        return new((bits - Vector256.ShiftLeft(shifted, 23)).AsSingle());
    }

    public static JxlFloat8 PowerOfTwo(JxlFloat8 floor) =>
        new(Vector256.ShiftLeft(Vector256.ConvertToInt32(floor.Value) + Vector256.Create(127), 23).AsSingle());

    // The sum of the lanes in the order Highway's AVX2 SumOfLanes adds them.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Sum(JxlFloat8 value)
    {
        Vector128<float> halves = value.Value.GetLower() + value.Value.GetUpper();
        Vector128<float> pairs = halves + Vector128.Shuffle(halves, Vector128.Create(3, 2, 1, 0));
        return pairs.GetElement(0) + pairs.GetElement(1);
    }
}
