using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// A target curve (linear light to an encoded value) as tables, shared by every transform to the same curve. The cells
/// of both tables divide each power of two into 256, so a curve that rises steeply from black is as finely sampled
/// there as anywhere else.
/// </summary>
internal static class CurveTables
{
    internal const int Shift = 15;
    internal const int One = 0x3F800000; // the bits of 1f

    /// <summary>The values held between <paramref name="smallest"/>, which a NaN reads too, and 1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Vector128<float> Held(Vector128<float> values, float smallest)
    {
        Vector128<float> low = Vector128.Create(smallest);
        Vector128<float> high = Vector128.Create(1f);
        values = Vector128.ConditionalSelect(Vector128.GreaterThan(values, low), values, low);
        return Vector128.ConditionalSelect(Vector128.LessThan(values, high), values, high);
    }

    private sealed class Shared
    {
        public readonly Lock Gate = new();
        public bool HasLevels;
        public bool HasValues;
        public CurveLevels8? Levels;
        public CurveValues? Values;
    }

    private static readonly ConditionalWeakTable<object, Shared> Built = new();

    /// <summary>The 8-bit levels of a curve; null when it does not rise all the way.</summary>
    public static CurveLevels8? Levels(ToneCurve curve) => Levels(curve, curve.FromLinear);

    /// <summary>The 8-bit levels of the inverse of a profile's function; null when it does not rise all the way.</summary>
    public static CurveLevels8? Levels(IccCurve function) => Levels(function, value => Inverse(function, value));

    /// <summary>The values of a curve; null when interpolating them would show at 16 bits.</summary>
    public static CurveValues? Values(ToneCurve curve) => Values(curve, curve.FromLinear);

    /// <summary>The values of the inverse of a profile's function; null when interpolating them would show at 16 bits.</summary>
    public static CurveValues? Values(IccCurve function) => Values(function, value => Inverse(function, value));

    /// <summary>The inverse of a profile's function as a float pipeline takes it; not a number reads zero.</summary>
    internal static float Inverse(IccCurve function, float value)
    {
        double result = function.EvaluateFunction(value, inverse: true);
        return double.IsNaN(result) ? 0f : (float)result;
    }

    private static CurveLevels8? Levels(object key, Func<float, float> curve)
    {
        Shared shared = Built.GetOrCreateValue(key);
        lock (shared.Gate)
        {
            if (!shared.HasLevels)
                shared.Levels = CurveLevels8.Build(curve);
            shared.HasLevels = true;
            return shared.Levels;
        }
    }

    private static CurveValues? Values(object key, Func<float, float> curve)
    {
        Shared shared = Built.GetOrCreateValue(key);
        lock (shared.Gate)
        {
            if (!shared.HasValues)
                shared.Values = CurveValues.Build(curve);
            shared.HasValues = true;
            return shared.Values;
        }
    }
}

/// <summary>
/// The 8-bit level of a rising curve at any linear value, found without evaluating it: the level where the value's cell
/// starts, then the exact values at which the next levels begin. The level is the one the curve itself gives.
/// </summary>
internal sealed class CurveLevels8
{
    private const float Smallest = 1f / (1L << 40);
    private static readonly int First = BitConverter.SingleToInt32Bits(Smallest);
    private static readonly int Cells = (CurveTables.One - First) >> CurveTables.Shift;

    private readonly byte[] _cells;
    private readonly float[] _starts; // the smallest value of each level, infinite for one the curve never reaches

    private CurveLevels8(byte[] cells, float[] starts)
    {
        _cells = cells;
        _starts = starts;
    }

    /// <summary>The levels of three curves at the first three lanes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (byte First, byte Second, byte Third) At(
        CurveLevels8 first,
        CurveLevels8 second,
        CurveLevels8 third,
        Vector128<float> values
    )
    {
        values = CurveTables.Held(values, Smallest);
        Vector128<int> cells = (values.AsInt32() - Vector128.Create(First)) >> CurveTables.Shift;
        return (
            first.Level(values.ToScalar(), cells.ToScalar()),
            second.Level(values.GetElement(1), cells.GetElement(1)),
            third.Level(values.GetElement(2), cells.GetElement(2))
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte Level(float value, int cell)
    {
        int level = _cells[cell];
        while (value >= _starts[level + 1])
            level++;
        return (byte)level;
    }

    public static CurveLevels8? Build(Func<float, float> curve)
    {
        int first = Level(curve(0f));
        int last = Level(curve(1f));
        if (last < first || Level(curve(-1f)) != first || Level(curve(Smallest)) != first || Level(curve(2f)) != last)
            return null;

        var starts = new float[257];
        Array.Fill(starts, float.PositiveInfinity);
        Array.Fill(starts, float.NegativeInfinity, 0, first + 1);
        int below = 0; // the bits of a value under the level sought
        for (int level = first + 1; level <= last; level++)
        {
            int low = below;
            int high = CurveTables.One;
            while (high - low > 1)
            {
                int middle = low + ((high - low) / 2);
                if (Level(curve(BitConverter.Int32BitsToSingle(middle))) >= level)
                    high = middle;
                else
                    low = middle;
            }
            starts[level] = BitConverter.Int32BitsToSingle(high);
            below = low;
        }

        var cells = new byte[Cells + 1];
        int current = first;
        for (int cell = 0; cell < cells.Length; cell++)
        {
            float start = BitConverter.Int32BitsToSingle(First + (cell << CurveTables.Shift));
            while (start >= starts[current + 1])
                current++;
            cells[cell] = (byte)current;
            // A curve that falls anywhere has no such table.
            if ((cell & 7) == 0 && Level(curve(start)) != current)
                return null;
        }
        return new CurveLevels8(cells, starts);
    }

    private static int Level(float value)
    {
        float level = (value * 255f) + 0.5f;
        return level >= 255f ? 255
            : level > 0f ? (int)level
            : 0;
    }
}

/// <summary>A target curve on values in 0..1, interpolated linearly in its cells; what lies outside reads the end.</summary>
internal sealed class CurveValues
{
    // Small enough that a gamma of 3 is under a sixteenth of a 16-bit level there.
    private const float Smallest = 1f / (1L << 60);
    private const float PerCell = 1f / (1 << CurveTables.Shift);

    // Half a 16-bit level, the most the interpolation may add to the rounding that follows it: sRGB's stored parameters
    // jump by a third of a level where its two pieces meet.
    private const float Tolerance = 0.5f / 65535f;

    private static readonly int First = BitConverter.SingleToInt32Bits(Smallest);
    private static readonly int Cells = (CurveTables.One - First) >> CurveTables.Shift;

    private readonly float[] _values; // the last one twice, for a value of 1

    private CurveValues(float[] values)
    {
        _values = values;
    }

    /// <summary>The values of three curves at the first three lanes; the fourth lane is unspecified.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector128<float> At(CurveValues first, CurveValues second, CurveValues third, Vector128<float> values)
    {
        Vector128<int> bits = CurveTables.Held(values, Smallest).AsInt32() - Vector128.Create(First);
        Vector128<int> cells = bits >> CurveTables.Shift;
        Vector128<float> rest =
            Vector128.ConvertToSingle(bits & Vector128.Create((1 << CurveTables.Shift) - 1)) * Vector128.Create(PerCell);
        int x = cells.ToScalar(),
            y = cells.GetElement(1),
            z = cells.GetElement(2);
        Vector128<float> low = Vector128.Create(first._values[x], second._values[y], third._values[z], 0f);
        Vector128<float> high = Vector128.Create(first._values[x + 1], second._values[y + 1], third._values[z + 1], 0f);
        return low + ((high - low) * rest);
    }

    public static CurveValues? Build(Func<float, float> curve)
    {
        var values = new float[Cells + 2];
        for (int cell = 0; cell <= Cells; cell++)
            values[cell] = Unit(curve(BitConverter.Int32BitsToSingle(First + (cell << CurveTables.Shift))));

        values[^1] = values[^2];

        if (!Close(values[0], curve(0f)) || !Close(values[0], curve(-1f)) || !Close(values[^1], curve(2f)))
            return null;
        for (int cell = 0; cell < Cells; cell += 2)
        {
            float middle = BitConverter.Int32BitsToSingle(First + (cell << CurveTables.Shift) + (1 << (CurveTables.Shift - 1)));
            if (!Close((values[cell] + values[cell + 1]) / 2, curve(middle)))
                return null;
        }
        return new CurveValues(values);
    }

    private static bool Close(float value, float exact) => Math.Abs(value - Unit(exact)) <= Tolerance;

    private static float Unit(float value) =>
        value >= 1f ? 1f
        : value > 0f ? value
        : 0f;
}
