using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Codecs.JpegXl.Simd;

// Highway's float operations as the JPEG XL kernels use them, over one sample (the scalar path) or 4 or 8 independent
// samples, so one generic body per kernel serves every width. Each operation rounds as its scalar form does: MulAdd is
// fused, as on libjxl's x86 and Arm targets; Min, Max and the comparisons treat NaN and signed zeros as MathF.Min,
// MathF.Max and the float operators do. Only cross-platform vector operators are used, so Arm runs the same code.
internal interface IJxlLane<T>
    where T : unmanaged, IJxlLane<T>
{
    static abstract int Count { get; }

    static abstract T Load(ReadOnlySpan<float> values);

    // The integers as floats.
    static abstract T LoadIntegers(ReadOnlySpan<int> values);

    static abstract void Store(T value, Span<float> values);

    static abstract T Splat(float value);

    static abstract T operator +(T a, T b);

    static abstract T operator -(T a, T b);

    static abstract T operator *(T a, T b);

    static abstract T operator /(T a, T b);

    // a * b + c with one rounding.
    static abstract T MulAdd(T a, T b, T c);

    static abstract T Abs(T value);

    static abstract T Sqrt(T value);

    static abstract T Floor(T value);

    static abstract T Min(T a, T b);

    static abstract T Max(T a, T b);

    static abstract T CopySign(T magnitude, T sign);

    // a < b ? then : otherwise, lane by lane.
    static abstract T IfLess(T a, T b, T then, T otherwise);

    // a <= b ? then : otherwise, lane by lane.
    static abstract T IfLessOrEqual(T a, T b, T then, T otherwise);

    // FastLog2f's split: the bits less (bits - 0x3f2aaaab) >> 23 exponents as a float, and that exponent.
    static abstract T Mantissa(T value, out T exponent);

    // FastPow2f's 2^floor: ((int)floor + 127) << 23 as a float's bits.
    static abstract T PowerOfTwo(T floor);
}

internal readonly struct JxlScalarLane(float value) : IJxlLane<JxlScalarLane>
{
    public float Value { get; } = value;

    public static int Count => 1;

    public static JxlScalarLane Load(ReadOnlySpan<float> values) => new(values[0]);

    public static JxlScalarLane LoadIntegers(ReadOnlySpan<int> values) => new(values[0]);

    public static void Store(JxlScalarLane value, Span<float> values) => values[0] = value.Value;

    public static JxlScalarLane Splat(float value) => new(value);

    public static JxlScalarLane operator +(JxlScalarLane a, JxlScalarLane b) => new(a.Value + b.Value);

    public static JxlScalarLane operator -(JxlScalarLane a, JxlScalarLane b) => new(a.Value - b.Value);

    public static JxlScalarLane operator *(JxlScalarLane a, JxlScalarLane b) => new(a.Value * b.Value);

    public static JxlScalarLane operator /(JxlScalarLane a, JxlScalarLane b) => new(a.Value / b.Value);

    public static JxlScalarLane MulAdd(JxlScalarLane a, JxlScalarLane b, JxlScalarLane c) =>
        new(MathF.FusedMultiplyAdd(a.Value, b.Value, c.Value));

    public static JxlScalarLane Abs(JxlScalarLane value) => new(MathF.Abs(value.Value));

    public static JxlScalarLane Sqrt(JxlScalarLane value) => new(MathF.Sqrt(value.Value));

    public static JxlScalarLane Floor(JxlScalarLane value) => new(MathF.Floor(value.Value));

    public static JxlScalarLane Min(JxlScalarLane a, JxlScalarLane b) => new(MathF.Min(a.Value, b.Value));

    public static JxlScalarLane Max(JxlScalarLane a, JxlScalarLane b) => new(MathF.Max(a.Value, b.Value));

    public static JxlScalarLane CopySign(JxlScalarLane magnitude, JxlScalarLane sign) =>
        new(MathF.CopySign(magnitude.Value, sign.Value));

    public static JxlScalarLane IfLess(JxlScalarLane a, JxlScalarLane b, JxlScalarLane then, JxlScalarLane otherwise) =>
        a.Value < b.Value ? then : otherwise;

    public static JxlScalarLane IfLessOrEqual(JxlScalarLane a, JxlScalarLane b, JxlScalarLane then, JxlScalarLane otherwise) =>
        a.Value <= b.Value ? then : otherwise;

    public static JxlScalarLane Mantissa(JxlScalarLane value, out JxlScalarLane exponent)
    {
        int bits = BitConverter.SingleToInt32Bits(value.Value);
        int expShifted = (bits - 0x3f2aaaab) >> 23;
        exponent = new(expShifted);
        return new(BitConverter.Int32BitsToSingle(bits - (expShifted << 23)));
    }

    public static JxlScalarLane PowerOfTwo(JxlScalarLane floor) =>
        new(BitConverter.Int32BitsToSingle(((int)floor.Value + 127) << 23));
}

internal readonly struct JxlLane128(Vector128<float> value) : IJxlLane<JxlLane128>
{
    private readonly Vector128<float> _value = value;

    public static int Count => 4;

    public static JxlLane128 Load(ReadOnlySpan<float> values) => new(Vector128.Create(values));

    public static JxlLane128 LoadIntegers(ReadOnlySpan<int> values) => new(Vector128.ConvertToSingle(Vector128.Create(values)));

    public static void Store(JxlLane128 value, Span<float> values) => value._value.CopyTo(values);

    public static JxlLane128 Splat(float value) => new(Vector128.Create(value));

    public static JxlLane128 operator +(JxlLane128 a, JxlLane128 b) => new(a._value + b._value);

    public static JxlLane128 operator -(JxlLane128 a, JxlLane128 b) => new(a._value - b._value);

    public static JxlLane128 operator *(JxlLane128 a, JxlLane128 b) => new(a._value * b._value);

    public static JxlLane128 operator /(JxlLane128 a, JxlLane128 b) => new(a._value / b._value);

    public static JxlLane128 MulAdd(JxlLane128 a, JxlLane128 b, JxlLane128 c) =>
        new(Vector128.FusedMultiplyAdd(a._value, b._value, c._value));

    public static JxlLane128 Abs(JxlLane128 value) => new(Vector128.Abs(value._value));

    public static JxlLane128 Sqrt(JxlLane128 value) => new(Vector128.Sqrt(value._value));

    public static JxlLane128 Floor(JxlLane128 value) => new(Vector128.Floor(value._value));

    public static JxlLane128 Min(JxlLane128 a, JxlLane128 b) => new(Vector128.Min(a._value, b._value));

    public static JxlLane128 Max(JxlLane128 a, JxlLane128 b) => new(Vector128.Max(a._value, b._value));

    public static JxlLane128 CopySign(JxlLane128 magnitude, JxlLane128 sign) =>
        new(Vector128.CopySign(magnitude._value, sign._value));

    public static JxlLane128 IfLess(JxlLane128 a, JxlLane128 b, JxlLane128 then, JxlLane128 otherwise) =>
        new(Vector128.ConditionalSelect(Vector128.LessThan(a._value, b._value), then._value, otherwise._value));

    public static JxlLane128 IfLessOrEqual(JxlLane128 a, JxlLane128 b, JxlLane128 then, JxlLane128 otherwise) =>
        new(Vector128.ConditionalSelect(Vector128.LessThanOrEqual(a._value, b._value), then._value, otherwise._value));

    public static JxlLane128 Mantissa(JxlLane128 value, out JxlLane128 exponent)
    {
        Vector128<int> bits = value._value.AsInt32();
        Vector128<int> expShifted = Vector128.ShiftRightArithmetic(bits - Vector128.Create(0x3f2aaaab), 23);
        exponent = new(Vector128.ConvertToSingle(expShifted));
        return new((bits - Vector128.ShiftLeft(expShifted, 23)).AsSingle());
    }

    public static JxlLane128 PowerOfTwo(JxlLane128 floor) =>
        new(Vector128.ShiftLeft(Vector128.ConvertToInt32(floor._value) + Vector128.Create(127), 23).AsSingle());
}

internal readonly struct JxlLane256(Vector256<float> value) : IJxlLane<JxlLane256>
{
    private readonly Vector256<float> _value = value;

    public static int Count => 8;

    public static JxlLane256 Load(ReadOnlySpan<float> values) => new(Vector256.Create(values));

    public static JxlLane256 LoadIntegers(ReadOnlySpan<int> values) => new(Vector256.ConvertToSingle(Vector256.Create(values)));

    public static void Store(JxlLane256 value, Span<float> values) => value._value.CopyTo(values);

    public static JxlLane256 Splat(float value) => new(Vector256.Create(value));

    public static JxlLane256 operator +(JxlLane256 a, JxlLane256 b) => new(a._value + b._value);

    public static JxlLane256 operator -(JxlLane256 a, JxlLane256 b) => new(a._value - b._value);

    public static JxlLane256 operator *(JxlLane256 a, JxlLane256 b) => new(a._value * b._value);

    public static JxlLane256 operator /(JxlLane256 a, JxlLane256 b) => new(a._value / b._value);

    public static JxlLane256 MulAdd(JxlLane256 a, JxlLane256 b, JxlLane256 c) =>
        new(Vector256.FusedMultiplyAdd(a._value, b._value, c._value));

    public static JxlLane256 Abs(JxlLane256 value) => new(Vector256.Abs(value._value));

    public static JxlLane256 Sqrt(JxlLane256 value) => new(Vector256.Sqrt(value._value));

    public static JxlLane256 Floor(JxlLane256 value) => new(Vector256.Floor(value._value));

    public static JxlLane256 Min(JxlLane256 a, JxlLane256 b) => new(Vector256.Min(a._value, b._value));

    public static JxlLane256 Max(JxlLane256 a, JxlLane256 b) => new(Vector256.Max(a._value, b._value));

    public static JxlLane256 CopySign(JxlLane256 magnitude, JxlLane256 sign) =>
        new(Vector256.CopySign(magnitude._value, sign._value));

    public static JxlLane256 IfLess(JxlLane256 a, JxlLane256 b, JxlLane256 then, JxlLane256 otherwise) =>
        new(Vector256.ConditionalSelect(Vector256.LessThan(a._value, b._value), then._value, otherwise._value));

    public static JxlLane256 IfLessOrEqual(JxlLane256 a, JxlLane256 b, JxlLane256 then, JxlLane256 otherwise) =>
        new(Vector256.ConditionalSelect(Vector256.LessThanOrEqual(a._value, b._value), then._value, otherwise._value));

    public static JxlLane256 Mantissa(JxlLane256 value, out JxlLane256 exponent)
    {
        Vector256<int> bits = value._value.AsInt32();
        Vector256<int> expShifted = Vector256.ShiftRightArithmetic(bits - Vector256.Create(0x3f2aaaab), 23);
        exponent = new(Vector256.ConvertToSingle(expShifted));
        return new((bits - Vector256.ShiftLeft(expShifted, 23)).AsSingle());
    }

    public static JxlLane256 PowerOfTwo(JxlLane256 floor) =>
        new(Vector256.ShiftLeft(Vector256.ConvertToInt32(floor._value) + Vector256.Create(127), 23).AsSingle());
}
