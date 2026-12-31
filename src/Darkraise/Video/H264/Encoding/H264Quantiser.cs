using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Video.H264.Encoding;

/// <summary>Turns differences into coefficients, and chooses the values that stand for them.</summary>
/// <remarks>Coefficients are of patterns of length 1, so that errors are those of samples and all have the same step.</remarks>
internal sealed class H264Quantiser
{
    // How many ones, and then larger values, came before a value in the order in which they are told: none; one, two or more ones;
    // one, two, three or more larger ones.
    private const int States = 8;

    private static readonly float[] s_small = Normalize([1, 1, 1, 1, 2, 1, -1, -2, 1, -1, -1, 1, 1, -2, 2, -1], 4);

    // csharpier-ignore
    private static readonly float[] s_large = Normalize(
        [
            1, 1, 1, 1, 1, 1, 1, 1,
            12, 10, 6, 3, -3, -6, -10, -12,
            8, 4, -4, -8, -8, -4, 4, 8,
            10, -3, -12, -6, 6, 12, 3, -10,
            1, -1, -1, 1, 1, -1, -1, 1,
            6, -12, 3, 10, -10, -3, 12, -6,
            4, -8, 8, -4, -4, 8, -8, 4,
            3, -6, 10, -12, 12, -10, 6, -3,
        ],
        8
    );

    private static ReadOnlySpan<byte> OnesContexts => [1, 2, 3, 4, 0, 0, 0, 0];

    private static ReadOnlySpan<byte> LargerContexts => [5, 5, 5, 5, 6, 7, 8, 9];

    private static ReadOnlySpan<byte> AfterOne => [1, 2, 3, 3, 4, 5, 6, 7];

    private static ReadOnlySpan<byte> AfterLarger => [4, 4, 4, 4, 5, 6, 7, 7];

    private readonly double[] _least = new double[States];
    private readonly double[] _next = new double[States];
    private readonly short[] _values = new short[64 * States];
    private readonly byte[] _from = new byte[64 * States];
    private readonly byte[] _steps = new byte[64];

    private static float[] Normalize(ReadOnlySpan<int> rows, int size)
    {
        var made = new float[size * size];
        for (int row = 0; row < size; row++)
        {
            double sum = 0;
            for (int i = 0; i < size; i++)
                sum += rows[row * size + i] * rows[row * size + i];
            for (int i = 0; i < size; i++)
                made[row * size + i] = (float)(rows[row * size + i] / Math.Sqrt(sum));
        }

        return made;
    }

    /// <summary>Turns a block of 4 by 4, and gives its coefficients in steps, in the order of the stream.</summary>
    internal static void TurnSmall(ReadOnlySpan<short> from, int stride, Span<float> to, float part)
    {
        Span<float> rows = stackalloc float[16];
        ReadOnlySpan<float> turn = s_small;
        ref float first = ref MemoryMarshal.GetReference(rows);
        Vector128<float> r0 = Row(from, 0),
            r1 = Row(from, stride),
            r2 = Row(from, 2 * stride),
            r3 = Row(from, 3 * stride),
            // The columns of the rows of the transform.
            c0 = Vector128.Create(turn[0], turn[4], turn[8], turn[12]) * part,
            c1 = Vector128.Create(turn[1], turn[5], turn[9], turn[13]) * part,
            c2 = Vector128.Create(turn[2], turn[6], turn[10], turn[14]) * part,
            c3 = Vector128.Create(turn[3], turn[7], turn[11], turn[15]) * part;
        for (int row = 0; row < 16; row += 4)
        {
            Vector128<float> v = r0 * turn[row] + r1 * turn[row + 1] + r2 * turn[row + 2] + r3 * turn[row + 3];
            (c0 * v[0] + c1 * v[1] + c2 * v[2] + c3 * v[3]).StoreUnsafe(ref first, (nuint)row);
        }

        ReadOnlySpan<byte> scan = H264Tables.ZigZag4;
        for (int i = 0; i < 16; i++)
            to[i] = rows[scan[i]];

        static Vector128<float> Row(ReadOnlySpan<short> from, int at) =>
            Vector128.ConvertToSingle(Vector128.Create(from[at], from[at + 1], from[at + 2], (int)from[at + 3]));
    }

    /// <summary>The same for a block of 8 by 8.</summary>
    internal static void TurnLarge(ReadOnlySpan<short> from, int stride, Span<float> to, float part)
    {
        Span<float> rows = stackalloc float[64],
            columns = stackalloc float[64];
        ref float turn = ref MemoryMarshal.GetArrayDataReference(s_large);
        ref float first = ref MemoryMarshal.GetReference(rows),
            second = ref MemoryMarshal.GetReference(columns);
        ref short source = ref MemoryMarshal.GetReference(from[..(7 * stride + 8)]);
        for (int row = 0; row < 8; row++)
        {
            (Vector128<int> lower, Vector128<int> upper) = Vector128.Widen(
                Vector128.LoadUnsafe(ref source, (nuint)(row * stride))
            );
            Vector256.ConvertToSingle(Vector256.Create(lower, upper)).StoreUnsafe(ref first, (nuint)(8 * row));
        }

        // Down, and then across with the sums of whole rows of the turned transform.
        for (int row = 0; row < 8; row++)
        {
            Vector256<float> sum = default;
            for (int i = 0; i < 8; i++)
                sum +=
                    Vector256.LoadUnsafe(ref first, (nuint)(8 * i))
                    * System.Runtime.CompilerServices.Unsafe.Add(ref turn, 8 * row + i);
            sum.StoreUnsafe(ref second, (nuint)(8 * row));
        }

        ref float across = ref MemoryMarshal.GetArrayDataReference(s_largeTurned);
        for (int row = 0; row < 8; row++)
        {
            Vector256<float> sum = default;
            for (int i = 0; i < 8; i++)
                sum += Vector256.LoadUnsafe(ref across, (nuint)(8 * i)) * columns[8 * row + i];
            (sum * part).StoreUnsafe(ref first, (nuint)(8 * row));
        }

        ReadOnlySpan<byte> scan = H264Tables.ZigZag8;
        for (int i = 0; i < 64; i++)
            to[i] = rows[scan[i]];
    }

    private static readonly float[] s_largeTurned = [.. Enumerable.Range(0, 64).Select(i => s_large[(i & 7) * 8 + (i >> 3)])];

    /// <summary>Chooses the values of a block, so that the squares of the errors and the price of the bits are the least together.</summary>
    /// <param name="coefficients">The coefficients in steps.</param>
    /// <param name="levels">Where the values go.</param>
    /// <param name="kind">What the block is, as the contexts count it.</param>
    /// <param name="contexts">The states of the contexts.</param>
    /// <param name="price">What 1/512 of a bit is worth, in squares of steps.</param>
    /// <param name="energy">What is lost without any value.</param>
    /// <param name="error">What is lost with those that are chosen.</param>
    /// <returns>What is lost and paid, or the greatest number when there is no value but 0.</returns>
    internal double Choose(
        ReadOnlySpan<float> coefficients,
        Span<short> levels,
        int kind,
        byte[] contexts,
        double price,
        out double energy,
        out double error
    )
    {
        const float Least = 0.5f;
        levels = levels[..coefficients.Length];
        levels.Clear();
        int end = -1;
        energy = 0;
        for (int i = 0; i < coefficients.Length; i++)
        {
            energy += coefficients[i] * coefficients[i];
            if (Math.Abs(coefficients[i]) >= Least)
                end = i;
        }

        error = energy;
        if (end < 0)
            return double.MaxValue;
        H264BlockCoder.ContextsOf(kind, out int places, out int lasts, out int sizes);
        double[] least = _least,
            next = _next;
        least.AsSpan().Fill(double.MaxValue);
        least[0] = 0;
        // What is lost where a coefficient becomes 0 counts for all; here stands what is won, and paid, beside that. What it costs to
        // say that there is none is collected in between, for all but the state before the last value.
        double absent = 0;
        int steps = 0;
        for (int i = end; i >= 0; i--)
        {
            float size = Math.Abs(coefficients[i]);
            var nearest = (int)(size + 0.5f);
            double there = 0,
                isLast = 0,
                isNotLast = 0,
                notThere = 0;
            if (i < coefficients.Length - 1)
            {
                (int forPlace, int forLast) = H264BlockCoder.PlacesOf(kind, i);
                byte ofPlace = contexts[places + forPlace],
                    ofLast = contexts[lasts + forLast];
                notThere = price * H264SymbolCosts.CostOf(ofPlace, 0);
                there = price * H264SymbolCosts.CostOf(ofPlace, 1);
                isLast = price * H264SymbolCosts.CostOf(ofLast, 1);
                isNotLast = price * H264SymbolCosts.CostOf(ofLast, 0);
            }

            if (nearest == 0)
            {
                absent += notThere;
                continue;
            }

            int row = steps * States;
            _steps[steps++] = (byte)i;
            next[0] = 0;
            (_values[row], _from[row]) = (0, 0);
            for (int state = 1; state < States; state++)
            {
                if (least[state] < double.MaxValue)
                    least[state] += absent;
                next[state] = least[state] < double.MaxValue ? least[state] + notThere : double.MaxValue;
                (_values[row + state], _from[row + state]) = (0, (byte)state);
            }

            absent = 0;
            double whole = (double)size * size;
            for (int state = 0; state < States; state++)
            {
                if (least[state] == double.MaxValue)
                    continue;
                double before = least[state] - whole + there + (state == 0 ? isLast : isNotLast);
                byte ofOnes = contexts[sizes + OnesContexts[state]];
                int larger = sizes + LargerContexts[state];
                if (kind == H264BlockCoder.ColorFirstKind && state == States - 1)
                    larger--;
                for (int value = nearest; value > 0 && value >= nearest - 1; value--)
                {
                    double apart = size - value,
                        cost = before + apart * apart + price * CostOf(value, ofOnes, contexts[larger]);
                    int to = value == 1 ? AfterOne[state] : AfterLarger[state];
                    if (cost < next[to])
                        (next[to], _values[row + to], _from[row + to]) = (cost, (short)value, (byte)state);
                }
            }

            (least, next) = (next, least);
        }

        int best = 1;
        for (int state = 2; state < States; state++)
        {
            if (least[state] < least[best])
                best = state;
        }

        if (least[best] == double.MaxValue)
            return double.MaxValue;
        double all = energy + least[best] + absent;
        while (--steps >= 0)
        {
            int i = _steps[steps],
                row = steps * States + best,
                value = _values[row];
            best = _from[row];
            if (value == 0)
                continue;
            float size = Math.Abs(coefficients[i]),
                apart = size - value;
            error += apart * apart - (double)size * size;
            levels[i] = coefficients[i] < 0 ? (short)-value : (short)value;
        }

        return all;
    }

    // What a value costs with its sign.
    private static int CostOf(int value, byte ofOnes, byte ofLarger)
    {
        const int MostUnary = 15,
            Bit = H264SymbolCosts.Bit;
        if (value == 1)
            return H264SymbolCosts.CostOf(ofOnes, 0) + Bit;
        int cost =
            H264SymbolCosts.CostOf(ofOnes, 1) + Bit + (Math.Min(value, MostUnary) - 2) * H264SymbolCosts.CostOf(ofLarger, 1);
        return value < MostUnary
            ? cost + H264SymbolCosts.CostOf(ofLarger, 0)
            : cost + (2 * (31 - int.LeadingZeroCount(value - MostUnary + 1)) + 1) * Bit;
    }
}
