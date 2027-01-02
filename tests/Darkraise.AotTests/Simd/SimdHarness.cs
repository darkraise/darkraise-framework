using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Simd;

internal enum NaNRule
{
    BitExact,
    NaNWhereScalarIsNaN,
}

internal static class SimdHarness
{
    public static readonly SimdWidth[] Widths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256];

    private static readonly float[] MixedEdges =
    [
        0f,
        -0f,
        float.PositiveInfinity,
        float.NegativeInfinity,
        BitConverter.UInt32BitsToSingle(0x7FC00000),
        BitConverter.UInt32BitsToSingle(0x7FC12345),
        float.Epsilon,
        float.MaxValue,
        -float.MaxValue,
    ];

    private static readonly float[] PlainEdges = [0f, -0f, BitConverter.UInt32BitsToSingle(0x7FC00000), float.Epsilon];

    public static IEnumerable<int> Lengths(int step) => Enumerable.Range(0, (2 * step) + 2);

    public static float[] Floats(Random random, int count, bool mixed)
    {
        float[] edges = mixed ? MixedEdges : PlainEdges;
        if (count <= edges.Length)
            return edges[..count];

        float[] values = new float[count];
        for (int i = 0; i < count; i++)
            values[i] = random.Next(8) == 0 ? (float)random.NextDouble() : (float)((random.NextDouble() * 8) - 4);
        WriteAtDistinctPositions(random, values, edges);
        return values;
    }

    public static T[] Integers<T>(Random random, int count)
        where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
    {
        T[] values = new T[count];
        random.NextBytes(MemoryMarshal.AsBytes(values.AsSpan()));
        T[] edges = [T.MinValue, T.MaxValue, T.Zero];
        if (count >= edges.Length)
            WriteAtDistinctPositions(random, values, edges);
        return values;
    }

    public static NaNRule RuleFor(ReadOnlySpan<float> inputs, bool moveOrSelect)
    {
        if (moveOrSelect)
            return NaNRule.BitExact;

        uint? firstNaN = null;
        bool secondNaN = false;
        bool infinity = false;
        foreach (float value in inputs)
        {
            if (float.IsInfinity(value))
            {
                infinity = true;
            }
            else if (float.IsNaN(value))
            {
                uint bits = BitConverter.SingleToUInt32Bits(value);
                if (firstNaN is null)
                    firstNaN = bits;
                else if (firstNaN != bits)
                    secondNaN = true;
            }
        }

        return firstNaN is null || (!secondNaN && !infinity) ? NaNRule.BitExact : NaNRule.NaNWhereScalarIsNaN;
    }

    public static void Agree<T>(
        CheckContext context,
        string label,
        Enum width,
        ReadOnlySpan<T> scalar,
        ReadOnlySpan<T> other,
        NaNRule rule
    )
        where T : unmanaged
    {
        context.Require(scalar.Length == other.Length, $"{label}: {width} gave {other.Length} elements, Scalar {scalar.Length}");
        int size = Unsafe.SizeOf<T>();
        ReadOnlySpan<byte> a = MemoryMarshal.AsBytes(scalar);
        ReadOnlySpan<byte> b = MemoryMarshal.AsBytes(other);
        for (int i = 0; i < scalar.Length; i++)
        {
            ReadOnlySpan<byte> x = a.Slice(i * size, size);
            ReadOnlySpan<byte> y = b.Slice(i * size, size);
            if (x.SequenceEqual(y))
                continue;
            if (
                rule == NaNRule.NaNWhereScalarIsNaN
                && typeof(T) == typeof(float)
                && float.IsNaN(Unsafe.As<T, float>(ref Unsafe.AsRef(in scalar[i])))
                && float.IsNaN(Unsafe.As<T, float>(ref Unsafe.AsRef(in other[i])))
            )
            {
                continue;
            }

            context.Require(false, $"{label}: {width} differs from Scalar at element {i}: 0x{Hex(x)} / 0x{Hex(y)}");
        }
    }

    /// <summary>
    /// For kernels that may round differently at each width, as a sum of more lanes does. Each number may differ by
    /// <paramref name="relative"/> times its size, or times <paramref name="floor"/> where that is more; the floor is the size of
    /// the terms, for a sum in which they cancel. What is not finite must be the same.
    /// </summary>
    public static void AgreeWithin(
        CheckContext context,
        string label,
        Enum width,
        ReadOnlySpan<float> scalar,
        ReadOnlySpan<float> other,
        float relative,
        float floor = 0
    )
    {
        context.Require(scalar.Length == other.Length, $"{label}: {width} gave {other.Length} elements, Scalar {scalar.Length}");
        for (int i = 0; i < scalar.Length; i++)
        {
            float expected = scalar[i],
                actual = other[i];
            bool agrees =
                expected.Equals(actual)
                || (
                    float.IsFinite(expected)
                    && Math.Abs((double)expected - actual) <= (double)relative * Math.Max(Math.Abs(expected), floor)
                );
            context.Require(agrees, $"{label}: {width} differs from Scalar at element {i}: {expected:R} / {actual:R}");
        }
    }

    public static void Intact<T>(CheckContext context, string label, Enum width, Guarded<T> destination)
        where T : unmanaged => context.Require(destination.GuardsIntact, $"{label}: {width} wrote outside its destination");

    public static void Unchanged<T>(CheckContext context, string label, Enum width, Guarded<T> source, ReadOnlySpan<T> original)
        where T : unmanaged =>
        context.Require(
            source.GuardsIntact
                && MemoryMarshal.AsBytes((ReadOnlySpan<T>)source.Body).SequenceEqual(MemoryMarshal.AsBytes(original)),
            $"{label}: {width} changed its source"
        );

    private static void WriteAtDistinctPositions<T>(Random random, T[] values, T[] edges)
    {
        HashSet<int> used = [];
        foreach (T edge in edges)
        {
            int position;
            do
            {
                position = random.Next(values.Length);
            } while (!used.Add(position));
            values[position] = edge;
        }
    }

    private static string Hex(ReadOnlySpan<byte> littleEndian)
    {
        StringBuilder text = new(littleEndian.Length * 2);
        for (int i = littleEndian.Length - 1; i >= 0; i--)
            text.Append(littleEndian[i].ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        return text.ToString();
    }
}
