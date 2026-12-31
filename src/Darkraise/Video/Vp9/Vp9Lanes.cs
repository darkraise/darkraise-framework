using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Darkraise.Video.Vp9;

/// <summary>Several numbers beside each other, with what the transforms do with them. Every kind gives the same results.</summary>
internal interface IVp9Lane<T>
    where T : unmanaged, IVp9Lane<T>
{
    /// <summary>How many numbers there are.</summary>
    static abstract int Count { get; }

    static abstract T Load(ref readonly int from);

    static abstract void Store(T value, ref int to);

    static abstract T operator +(T a, T b);

    static abstract T operator -(T a, T b);

    static abstract T operator -(T value);

    /// <summary>Gives a * m + b * n, divided by 16384 and rounded.</summary>
    static abstract T Mix(T a, int m, T b, int n);

    /// <summary>Gives a * m + b * n + c * o + d * p, divided by 16384 and rounded.</summary>
    static abstract T Mix(T a, int m, T b, int n, T c, int o, T d, int p);

    /// <summary>Exchanges rows and columns of as many vectors as each has numbers.</summary>
    static abstract void Transpose(Span<T> values);

    /// <summary>Divides by a power of 2, rounds, and adds that to samples, which stay between 0 and the most.</summary>
    static abstract void Add(T value, int bits, ref ushort samples, int most);
}

/// <summary>Says how products are made.</summary>
internal interface IVp9Precision
{
    /// <summary>Whether numbers have more than 16 bits, so that a product does not fit into 32.</summary>
    static abstract bool IsWide { get; }
}

/// <summary>For samples of 8 bits.</summary>
internal readonly struct Vp9Narrow : IVp9Precision
{
    public static bool IsWide => false;
}

/// <summary>For samples of 10 and 12 bits.</summary>
internal readonly struct Vp9Wide : IVp9Precision
{
    public static bool IsWide => true;
}

/// <summary>Four numbers.</summary>
internal readonly struct Vp9Four<TPrecision>(Vector128<int> value) : IVp9Lane<Vp9Four<TPrecision>>
    where TPrecision : IVp9Precision
{
    private readonly Vector128<int> _value = value;

    public static int Count => 4;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Four<TPrecision> Load(ref readonly int from) => new(Vector128.LoadUnsafe(in from));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(Vp9Four<TPrecision> value, ref int to) => value._value.StoreUnsafe(ref to);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Four<TPrecision> operator +(Vp9Four<TPrecision> a, Vp9Four<TPrecision> b) => new(a._value + b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Four<TPrecision> operator -(Vp9Four<TPrecision> a, Vp9Four<TPrecision> b) => new(a._value - b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Four<TPrecision> operator -(Vp9Four<TPrecision> value) => new(-value._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Four<TPrecision> Mix(Vp9Four<TPrecision> a, int m, Vp9Four<TPrecision> b, int n)
    {
        if (!TPrecision.IsWide)
            return new((a._value * m + b._value * n + Vector128.Create(1 << 13)) >> 14);
        // The upper and the lower part of each number by itself; the second sum counts 256 times less.
        Vector128<int> low = Vector128.Create(255);
        Vector128<int> upper = (a._value >> 8) * m + (b._value >> 8) * n,
            lower = (a._value & low) * m + (b._value & low) * n + Vector128.Create(1 << 13);
        return new((upper + (lower >> 8)) >> 6);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Four<TPrecision> Mix(
        Vp9Four<TPrecision> a,
        int m,
        Vp9Four<TPrecision> b,
        int n,
        Vp9Four<TPrecision> c,
        int o,
        Vp9Four<TPrecision> d,
        int p
    )
    {
        if (!TPrecision.IsWide)
            return new((a._value * m + b._value * n + c._value * o + d._value * p + Vector128.Create(1 << 13)) >> 14);
        Vector128<int> low = Vector128.Create(255);
        Vector128<int> upper = (a._value >> 8) * m + (b._value >> 8) * n + (c._value >> 8) * o + (d._value >> 8) * p,
            lower =
                (a._value & low) * m
                + (b._value & low) * n
                + (c._value & low) * o
                + (d._value & low) * p
                + Vector128.Create(1 << 13);
        return new((upper + (lower >> 8)) >> 6);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Transpose(Span<Vp9Four<TPrecision>> values)
    {
        values = values[..4];
        Vector128<int> a = values[0]._value,
            b = values[1]._value,
            c = values[2]._value,
            d = values[3]._value;
        Vector128<long> ab = Zip(a, b, false).AsInt64(),
            abUpper = Zip(a, b, true).AsInt64(),
            cd = Zip(c, d, false).AsInt64(),
            cdUpper = Zip(c, d, true).AsInt64();
        values[0] = new(Vector128.Create(ab.GetLower(), cd.GetLower()).AsInt32());
        values[1] = new(Vector128.Create(ab.GetUpper(), cd.GetUpper()).AsInt32());
        values[2] = new(Vector128.Create(abUpper.GetLower(), cdUpper.GetLower()).AsInt32());
        values[3] = new(Vector128.Create(abUpper.GetUpper(), cdUpper.GetUpper()).AsInt32());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Add(Vp9Four<TPrecision> value, int bits, ref ushort samples, int most)
    {
        ref ulong four = ref Unsafe.As<ushort, ulong>(ref samples);
        Vector128<int> sum =
            Vector128
                .WidenLower(Vector128.CreateScalar(Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<ulong, byte>(ref four))).AsUInt16())
                .AsInt32() + ((value._value + Vector128.Create(1 << bits - 1)) >> bits);
        sum = Vector128.Min(Vector128.Max(sum, Vector128<int>.Zero), Vector128.Create(most));
        ulong result = Vector128.Narrow(sum.AsUInt32(), sum.AsUInt32()).AsUInt64().ToScalar();
        Unsafe.WriteUnaligned(ref Unsafe.As<ulong, byte>(ref four), result);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Zip(Vector128<int> a, Vector128<int> b, bool isUpper)
    {
        if (Sse2.IsSupported)
            return isUpper ? Sse2.UnpackHigh(a, b) : Sse2.UnpackLow(a, b);
        if (AdvSimd.Arm64.IsSupported)
            return isUpper ? AdvSimd.Arm64.ZipHigh(a, b) : AdvSimd.Arm64.ZipLow(a, b);
        int at = isUpper ? 2 : 0;
        return Vector128.Create(a[at], b[at], a[at + 1], b[at + 1]);
    }
}

/// <summary>Eight numbers.</summary>
internal readonly struct Vp9Eight<TPrecision>(Vector256<int> value) : IVp9Lane<Vp9Eight<TPrecision>>
    where TPrecision : IVp9Precision
{
    private readonly Vector256<int> _value = value;

    public static int Count => 8;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Eight<TPrecision> Load(ref readonly int from) => new(Vector256.LoadUnsafe(in from));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Store(Vp9Eight<TPrecision> value, ref int to) => value._value.StoreUnsafe(ref to);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Eight<TPrecision> operator +(Vp9Eight<TPrecision> a, Vp9Eight<TPrecision> b) => new(a._value + b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Eight<TPrecision> operator -(Vp9Eight<TPrecision> a, Vp9Eight<TPrecision> b) => new(a._value - b._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Eight<TPrecision> operator -(Vp9Eight<TPrecision> value) => new(-value._value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Eight<TPrecision> Mix(Vp9Eight<TPrecision> a, int m, Vp9Eight<TPrecision> b, int n)
    {
        if (!TPrecision.IsWide)
            return new((a._value * m + b._value * n + Vector256.Create(1 << 13)) >> 14);
        Vector256<int> low = Vector256.Create(255);
        Vector256<int> upper = (a._value >> 8) * m + (b._value >> 8) * n,
            lower = (a._value & low) * m + (b._value & low) * n + Vector256.Create(1 << 13);
        return new((upper + (lower >> 8)) >> 6);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vp9Eight<TPrecision> Mix(
        Vp9Eight<TPrecision> a,
        int m,
        Vp9Eight<TPrecision> b,
        int n,
        Vp9Eight<TPrecision> c,
        int o,
        Vp9Eight<TPrecision> d,
        int p
    )
    {
        if (!TPrecision.IsWide)
            return new((a._value * m + b._value * n + c._value * o + d._value * p + Vector256.Create(1 << 13)) >> 14);
        Vector256<int> low = Vector256.Create(255);
        Vector256<int> upper = (a._value >> 8) * m + (b._value >> 8) * n + (c._value >> 8) * o + (d._value >> 8) * p,
            lower =
                (a._value & low) * m
                + (b._value & low) * n
                + (c._value & low) * o
                + (d._value & low) * p
                + Vector256.Create(1 << 13);
        return new((upper + (lower >> 8)) >> 6);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Transpose(Span<Vp9Eight<TPrecision>> values)
    {
        if (!Avx2.IsSupported)
        {
            Span<int> numbers = MemoryMarshal.Cast<Vp9Eight<TPrecision>, int>(values);
            for (int i = 0; i < 8; i++)
            {
                for (int j = 0; j < i; j++)
                    (numbers[8 * i + j], numbers[8 * j + i]) = (numbers[8 * j + i], numbers[8 * i + j]);
            }

            return;
        }

        values = values[..8];
        Quarter(values[0], values[1], values[2], values[3], out Vector256<long> a, out var b, out var c, out var d);
        Quarter(values[4], values[5], values[6], values[7], out Vector256<long> e, out var f, out var g, out var h);
        values[0] = new(Avx2.Permute2x128(a, e, 0x20).AsInt32());
        values[1] = new(Avx2.Permute2x128(b, f, 0x20).AsInt32());
        values[2] = new(Avx2.Permute2x128(c, g, 0x20).AsInt32());
        values[3] = new(Avx2.Permute2x128(d, h, 0x20).AsInt32());
        values[4] = new(Avx2.Permute2x128(a, e, 0x31).AsInt32());
        values[5] = new(Avx2.Permute2x128(b, f, 0x31).AsInt32());
        values[6] = new(Avx2.Permute2x128(c, g, 0x31).AsInt32());
        values[7] = new(Avx2.Permute2x128(d, h, 0x31).AsInt32());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Add(Vp9Eight<TPrecision> value, int bits, ref ushort samples, int most)
    {
        Vector256<int> sum =
            Vector256.WidenLower(Vector128.LoadUnsafe(ref samples).ToVector256Unsafe()).AsInt32()
            + ((value._value + Vector256.Create(1 << bits - 1)) >> bits);
        sum = Vector256.Min(Vector256.Max(sum, Vector256<int>.Zero), Vector256.Create(most));
        Vector128.Narrow(sum.GetLower().AsUInt32(), sum.GetUpper().AsUInt32()).StoreUnsafe(ref samples);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Quarter(
        Vp9Eight<TPrecision> a,
        Vp9Eight<TPrecision> b,
        Vp9Eight<TPrecision> c,
        Vp9Eight<TPrecision> d,
        out Vector256<long> first,
        out Vector256<long> second,
        out Vector256<long> third,
        out Vector256<long> fourth
    )
    {
        Vector256<long> ab = Avx2.UnpackLow(a._value, b._value).AsInt64(),
            abUpper = Avx2.UnpackHigh(a._value, b._value).AsInt64(),
            cd = Avx2.UnpackLow(c._value, d._value).AsInt64(),
            cdUpper = Avx2.UnpackHigh(c._value, d._value).AsInt64();
        first = Avx2.UnpackLow(ab, cd);
        second = Avx2.UnpackHigh(ab, cd);
        third = Avx2.UnpackLow(abUpper, cdUpper);
        fourth = Avx2.UnpackHigh(abUpper, cdUpper);
    }
}
