using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Formats.Raw.Demosaic;

// The integer and float operations of the interpolations over one sample (the scalar path) or 4 or 8 independent ones, so
// one generic body per kernel serves every width with the same result. Integers wrap; a comparison gives all bits or none;
// Truncate takes only values an int holds, so no platform's own overflow rule can show; no operation is fused.
internal unsafe interface IIntLane<TInt, TFloat>
    where TInt : unmanaged, IIntLane<TInt, TFloat>
    where TFloat : unmanaged, IFloatLane<TInt, TFloat>
{
    static abstract int Count { get; }

    static abstract TInt Load(int* source);

    static abstract TInt Load(ushort* source);

    static abstract void Store(TInt value, int* target);

    // The values must be 0 to 65535.
    static abstract void Store(TInt value, ushort* target);

    static abstract TInt Splat(int value);

    static abstract TInt operator +(TInt a, TInt b);

    static abstract TInt operator -(TInt a, TInt b);

    static abstract TInt operator *(TInt a, TInt b);

    static abstract TInt operator <<(TInt value, int count);

    static abstract TInt operator >>(TInt value, int count);

    static abstract TInt operator &(TInt a, TInt b);

    static abstract TInt Min(TInt a, TInt b);

    static abstract TInt Max(TInt a, TInt b);

    static abstract TInt Abs(TInt value);

    static abstract TInt Less(TInt a, TInt b);

    static abstract TInt LessOrEqual(TInt a, TInt b);

    static abstract TInt Select(TInt mask, TInt then, TInt otherwise);

    static abstract TFloat ToFloat(TInt value);

    static abstract TFloat Lookup(float* table, TInt index);
}

internal unsafe interface IFloatLane<TInt, TFloat>
    where TInt : unmanaged, IIntLane<TInt, TFloat>
    where TFloat : unmanaged, IFloatLane<TInt, TFloat>
{
    static abstract TFloat Load(float* source);

    static abstract void Store(TFloat value, float* target);

    static abstract TFloat Splat(float value);

    static abstract TFloat operator +(TFloat a, TFloat b);

    static abstract TFloat operator -(TFloat a, TFloat b);

    static abstract TFloat operator *(TFloat a, TFloat b);

    static abstract TFloat operator /(TFloat a, TFloat b);

    static abstract TFloat Min(TFloat a, TFloat b);

    static abstract TInt Less(TFloat a, TFloat b);

    static abstract TInt LessOrEqual(TFloat a, TFloat b);

    static abstract TInt Truncate(TFloat value);
}

internal readonly unsafe struct IntLane1(int value) : IIntLane<IntLane1, FloatLane1>
{
    private readonly int _value = value;

    public static int Count => 1;

    public static IntLane1 Load(int* source) => new(*source);

    public static IntLane1 Load(ushort* source) => new(*source);

    public static void Store(IntLane1 value, int* target) => *target = value._value;

    public static void Store(IntLane1 value, ushort* target) => *target = (ushort)value._value;

    public static IntLane1 Splat(int value) => new(value);

    public static IntLane1 operator +(IntLane1 a, IntLane1 b) => new(unchecked(a._value + b._value));

    public static IntLane1 operator -(IntLane1 a, IntLane1 b) => new(unchecked(a._value - b._value));

    public static IntLane1 operator *(IntLane1 a, IntLane1 b) => new(unchecked(a._value * b._value));

    public static IntLane1 operator <<(IntLane1 value, int count) => new(value._value << count);

    public static IntLane1 operator >>(IntLane1 value, int count) => new(value._value >> count);

    public static IntLane1 operator &(IntLane1 a, IntLane1 b) => new(a._value & b._value);

    public static IntLane1 Min(IntLane1 a, IntLane1 b) => new(Math.Min(a._value, b._value));

    public static IntLane1 Max(IntLane1 a, IntLane1 b) => new(Math.Max(a._value, b._value));

    // Math.Abs throws for int.MinValue, which the vector forms give back.
    public static IntLane1 Abs(IntLane1 value) => new(unchecked((value._value ^ (value._value >> 31)) - (value._value >> 31)));

    public static IntLane1 Less(IntLane1 a, IntLane1 b) => new(a._value < b._value ? -1 : 0);

    public static IntLane1 LessOrEqual(IntLane1 a, IntLane1 b) => new(a._value <= b._value ? -1 : 0);

    public static IntLane1 Select(IntLane1 mask, IntLane1 then, IntLane1 otherwise) =>
        new((mask._value & then._value) | (~mask._value & otherwise._value));

    public static FloatLane1 ToFloat(IntLane1 value) => new(value._value);

    public static FloatLane1 Lookup(float* table, IntLane1 index) => new(table[index._value]);
}

internal readonly unsafe struct FloatLane1(float value) : IFloatLane<IntLane1, FloatLane1>
{
    private readonly float _value = value;

    public static FloatLane1 Load(float* source) => new(*source);

    public static void Store(FloatLane1 value, float* target) => *target = value._value;

    public static FloatLane1 Splat(float value) => new(value);

    public static FloatLane1 operator +(FloatLane1 a, FloatLane1 b) => new(a._value + b._value);

    public static FloatLane1 operator -(FloatLane1 a, FloatLane1 b) => new(a._value - b._value);

    public static FloatLane1 operator *(FloatLane1 a, FloatLane1 b) => new(a._value * b._value);

    public static FloatLane1 operator /(FloatLane1 a, FloatLane1 b) => new(a._value / b._value);

    public static FloatLane1 Min(FloatLane1 a, FloatLane1 b) => new(MathF.Min(a._value, b._value));

    public static IntLane1 Less(FloatLane1 a, FloatLane1 b) => new(a._value < b._value ? -1 : 0);

    public static IntLane1 LessOrEqual(FloatLane1 a, FloatLane1 b) => new(a._value <= b._value ? -1 : 0);

    public static IntLane1 Truncate(FloatLane1 value) => new((int)value._value);
}

internal readonly unsafe struct IntLane4(Vector128<int> value) : IIntLane<IntLane4, FloatLane4>
{
    private readonly Vector128<int> _value = value;

    public static int Count => 4;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Load(int* source) => new(Vector128.Load(source));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Load(ushort* source) =>
        new(Vector128.WidenLower(Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<ulong>(source)).AsUInt16()).AsInt32());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(IntLane4 value, int* target) => value._value.Store(target);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(IntLane4 value, ushort* target)
    {
        Vector128<uint> wide = value._value.AsUInt32();
        Unsafe.WriteUnaligned(target, Vector128.Narrow(wide, wide).AsUInt64().ToScalar());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Splat(int value) => new(Vector128.Create(value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 operator +(IntLane4 a, IntLane4 b) => new(a._value + b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 operator -(IntLane4 a, IntLane4 b) => new(a._value - b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 operator *(IntLane4 a, IntLane4 b) => new(a._value * b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 operator <<(IntLane4 value, int count) => new(value._value << count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 operator >>(IntLane4 value, int count) => new(value._value >> count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 operator &(IntLane4 a, IntLane4 b) => new(a._value & b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Min(IntLane4 a, IntLane4 b) => new(Vector128.Min(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Max(IntLane4 a, IntLane4 b) => new(Vector128.Max(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Abs(IntLane4 value) => new(Vector128.Abs(value._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Less(IntLane4 a, IntLane4 b) => new(Vector128.LessThan(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 LessOrEqual(IntLane4 a, IntLane4 b) => new(Vector128.LessThanOrEqual(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Select(IntLane4 mask, IntLane4 then, IntLane4 otherwise) =>
        new(Vector128.ConditionalSelect(mask._value, then._value, otherwise._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane4 ToFloat(IntLane4 value) => new(Vector128.ConvertToSingle(value._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane4 Lookup(float* table, IntLane4 index) =>
        new(
            Vector128.Create(
                table[index._value.ToScalar()],
                table[index._value.GetElement(1)],
                table[index._value.GetElement(2)],
                table[index._value.GetElement(3)]
            )
        );
}

internal readonly unsafe struct FloatLane4(Vector128<float> value) : IFloatLane<IntLane4, FloatLane4>
{
    private readonly Vector128<float> _value = value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane4 Load(float* source) => new(Vector128.Load(source));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(FloatLane4 value, float* target) => value._value.Store(target);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane4 Splat(float value) => new(Vector128.Create(value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane4 operator +(FloatLane4 a, FloatLane4 b) => new(a._value + b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane4 operator -(FloatLane4 a, FloatLane4 b) => new(a._value - b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane4 operator *(FloatLane4 a, FloatLane4 b) => new(a._value * b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane4 operator /(FloatLane4 a, FloatLane4 b) => new(a._value / b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane4 Min(FloatLane4 a, FloatLane4 b) => new(Vector128.MinNative(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Less(FloatLane4 a, FloatLane4 b) => new(Vector128.LessThan(a._value, b._value).AsInt32());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 LessOrEqual(FloatLane4 a, FloatLane4 b) =>
        new(Vector128.LessThanOrEqual(a._value, b._value).AsInt32());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane4 Truncate(FloatLane4 value) => new(Vector128.ConvertToInt32Native(value._value));
}

internal readonly unsafe struct IntLane8(Vector256<int> value) : IIntLane<IntLane8, FloatLane8>
{
    private readonly Vector256<int> _value = value;

    public static int Count => 8;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Load(int* source) => new(Vector256.Load(source));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Load(ushort* source) =>
        new(Vector256.WidenLower(Vector128.Load(source).ToVector256Unsafe()).AsInt32());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(IntLane8 value, int* target) => value._value.Store(target);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(IntLane8 value, ushort* target) =>
        Vector128.Narrow(value._value.GetLower().AsUInt32(), value._value.GetUpper().AsUInt32()).Store(target);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Splat(int value) => new(Vector256.Create(value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 operator +(IntLane8 a, IntLane8 b) => new(a._value + b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 operator -(IntLane8 a, IntLane8 b) => new(a._value - b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 operator *(IntLane8 a, IntLane8 b) => new(a._value * b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 operator <<(IntLane8 value, int count) => new(value._value << count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 operator >>(IntLane8 value, int count) => new(value._value >> count);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 operator &(IntLane8 a, IntLane8 b) => new(a._value & b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Min(IntLane8 a, IntLane8 b) => new(Vector256.Min(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Max(IntLane8 a, IntLane8 b) => new(Vector256.Max(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Abs(IntLane8 value) => new(Vector256.Abs(value._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Less(IntLane8 a, IntLane8 b) => new(Vector256.LessThan(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 LessOrEqual(IntLane8 a, IntLane8 b) => new(Vector256.LessThanOrEqual(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Select(IntLane8 mask, IntLane8 then, IntLane8 otherwise) =>
        new(Vector256.ConditionalSelect(mask._value, then._value, otherwise._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane8 ToFloat(IntLane8 value) => new(Vector256.ConvertToSingle(value._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane8 Lookup(float* table, IntLane8 index)
    {
        Vector128<int> low = index._value.GetLower();
        Vector128<int> high = index._value.GetUpper();
        return new(
            Vector256.Create(
                table[low.ToScalar()],
                table[low.GetElement(1)],
                table[low.GetElement(2)],
                table[low.GetElement(3)],
                table[high.ToScalar()],
                table[high.GetElement(1)],
                table[high.GetElement(2)],
                table[high.GetElement(3)]
            )
        );
    }
}

internal readonly unsafe struct FloatLane8(Vector256<float> value) : IFloatLane<IntLane8, FloatLane8>
{
    private readonly Vector256<float> _value = value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane8 Load(float* source) => new(Vector256.Load(source));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(FloatLane8 value, float* target) => value._value.Store(target);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane8 Splat(float value) => new(Vector256.Create(value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane8 operator +(FloatLane8 a, FloatLane8 b) => new(a._value + b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane8 operator -(FloatLane8 a, FloatLane8 b) => new(a._value - b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane8 operator *(FloatLane8 a, FloatLane8 b) => new(a._value * b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane8 operator /(FloatLane8 a, FloatLane8 b) => new(a._value / b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FloatLane8 Min(FloatLane8 a, FloatLane8 b) => new(Vector256.MinNative(a._value, b._value));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Less(FloatLane8 a, FloatLane8 b) => new(Vector256.LessThan(a._value, b._value).AsInt32());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 LessOrEqual(FloatLane8 a, FloatLane8 b) =>
        new(Vector256.LessThanOrEqual(a._value, b._value).AsInt32());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IntLane8 Truncate(FloatLane8 value) => new(Vector256.ConvertToInt32Native(value._value));
}
