using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Makes the values of a transform from differences of samples: the opposite of <see cref="Vp9Transforms"/>.</summary>
/// <remarks>
/// They are sums of products with the patterns that the VP9 bitstream specification, 8.7.1, gives, as numbers with fractions; a
/// decoder rounds in its own way, so nothing has to be exact here. Where a processor has no vectors of 256 bits, the runtime takes two
/// of 128.
/// </remarks>
internal static class Vp9ForwardTransforms
{
    private const int Eight = 8;

    // For each length how much of the odd patterns is in the differences of opposite samples, and the patterns that begin small.
    private static readonly float[][] Odd = [MakeOdd(4), MakeOdd(8), MakeOdd(16), MakeOdd(32)];
    private static readonly float[][] Small = [MakeSmall4(), MakeSmall(8), MakeSmall(16)];

    /// <summary>Transforms a square.</summary>
    /// <param name="differences">The differences of its samples.</param>
    /// <param name="stride">How many lie between two rows.</param>
    /// <param name="values">Where the values go, column after column, as large as a decoder takes them.</param>
    /// <param name="size">From 0 for 4 x 4 to 3 for 32 x 32.</param>
    /// <param name="kind">1 when the columns begin small, 2 when the rows do, 3 for both.</param>
    internal static void Transform(ReadOnlySpan<short> differences, int stride, Span<float> values, int size, int kind)
    {
        int width = 4 << size;
        _ = differences[(width - 1) * stride + width - 1];
        values = values[..(width * width)];
        if (size == 0)
        {
            Transform4(differences, stride, values, kind);
            return;
        }

        Span<Vector256<float>> from = stackalloc Vector256<float>[32],
            to = stackalloc Vector256<float>[32];
        Span<float> between = stackalloc float[32 * 32];
        ref short first = ref MemoryMarshal.GetReference(differences);
        for (int column = 0; column < width; column += Eight)
        {
            for (int row = 0; row < width; row++)
            {
                Vector128<short> own = Vector128.LoadUnsafe(ref first, (nuint)(row * stride + column));
                (Vector128<int> lower, Vector128<int> upper) = Vector128.Widen(own);
                from[row] = Vector256.ConvertToSingle(Vector256.Create(lower, upper));
            }

            Pass(from[..width], to, size, (kind & 1) != 0);
            for (int row = 0; row < width; row += Eight)
            {
                Transpose(to.Slice(row, Eight));
                // What lies in a row then belongs to a column of the values.
                for (int i = 0; i < Eight; i++)
                    to[row + i].CopyTo(between[((column + i) * width + row)..]);
            }
        }

        // All together the values are eight times those of patterns of length 1, or four times for the largest.
        Vector256<float> scale = Vector256.Create((size == 3 ? 8f : 16f) / width);
        for (int column = 0; column < width; column += Eight)
        {
            for (int row = 0; row < width; row++)
                from[row] = Vector256.Create<float>(between.Slice(row * width + column, Eight));
            Pass(from[..width], to, size, (kind & 2) != 0);
            for (int row = 0; row < width; row++)
                (to[row] * scale).CopyTo(values[(row * width + column)..]);
        }
    }

    // One pass over eight columns.
    private static void Pass(Span<Vector256<float>> from, Span<Vector256<float>> to, int size, bool isSmall)
    {
        if (isSmall)
        {
            Multiply(from, to, 1, Small[size]);
            return;
        }

        int length = from.Length,
            step = 1;
        while (length > 2)
        {
            int half = length / 2;
            for (int i = 0; i < half; i++)
            {
                (Vector256<float> a, Vector256<float> b) = (from[i], from[length - 1 - i]);
                from[i] = a + b;
                from[length - 1 - i] = a - b;
            }

            // The differences are in the order of the last half, which is turned round.
            MultiplyOdd(from.Slice(half, half), to, step, Odd[size]);
            length = half;
            step *= 2;
            size--;
        }

        Vector256<float> root = Vector256.Create(0.70710678f);
        to[0] = (from[0] + from[1]) * root;
        to[step] = (from[0] - from[1]) * root;
    }

    private static void MultiplyOdd(ReadOnlySpan<Vector256<float>> from, Span<Vector256<float>> to, int step, float[] patterns)
    {
        int length = from.Length;
        ref float pattern = ref MemoryMarshal.GetArrayDataReference(patterns);
        ref Vector256<float> own = ref MemoryMarshal.GetReference(from);
        for (int k = 0; k < length; k++)
        {
            Vector256<float> sum = own * pattern;
            for (int i = 1; i < length; i++)
                sum += Unsafe.Add(ref own, i) * Unsafe.Add(ref pattern, i);
            to[step * (2 * k + 1)] = sum;
            pattern = ref Unsafe.Add(ref pattern, length);
        }
    }

    private static void Multiply(ReadOnlySpan<Vector256<float>> from, Span<Vector256<float>> to, int step, float[] patterns)
    {
        int length = from.Length;
        for (int k = 0; k < length; k++)
        {
            Vector256<float> sum = default;
            for (int i = 0; i < length; i++)
                sum += from[i] * patterns[k * length + i];
            to[step * k] = sum;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Transpose(Span<Vector256<float>> rows)
    {
        rows = rows[..Eight];
        // Exchanges places that are one, two and four apart.
        for (int i = 0; i < Eight; i += 2)
            (rows[i], rows[i + 1]) = (Ones(rows[i], rows[i + 1], 0), Ones(rows[i], rows[i + 1], 1));
        for (int i = 0; i < Eight; i++)
        {
            if ((i & 2) == 0)
                (rows[i], rows[i + 2]) = Twos(rows[i], rows[i + 2]);
        }

        for (int i = 0; i < Eight / 2; i++)
            (rows[i], rows[i + 4]) = (
                Vector256.Create(rows[i].GetLower(), rows[i + 4].GetLower()),
                Vector256.Create(rows[i].GetUpper(), rows[i + 4].GetUpper())
            );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Ones(Vector256<float> a, Vector256<float> b, int odd)
    {
        Vector256<int> mask = Vector256.Create(-1, 0, -1, 0, -1, 0, -1, 0);
        return odd == 0
            ? Vector256.ConditionalSelect(mask.AsSingle(), a, Vector256.ShiftLeft(b.AsUInt64(), 32).AsSingle())
            : Vector256.ConditionalSelect(mask.AsSingle(), Vector256.ShiftRightLogical(a.AsUInt64(), 32).AsSingle(), b);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector256<float>, Vector256<float>) Twos(Vector256<float> a, Vector256<float> b)
    {
        (Vector256<ulong> x, Vector256<ulong> y) = (a.AsUInt64(), b.AsUInt64());
        Vector256<ulong> mask = Vector256.Create(ulong.MaxValue, 0, ulong.MaxValue, 0);
        return (
            Vector256.ConditionalSelect(mask, x, Vector256.Shuffle(y, Vector256.Create(0ul, 0, 2, 2))).AsSingle(),
            Vector256.ConditionalSelect(mask, Vector256.Shuffle(x, Vector256.Create(1ul, 1, 3, 3)), y).AsSingle()
        );
    }

    private static void Transform4(ReadOnlySpan<short> differences, int stride, Span<float> values, int kind)
    {
        Span<Vector128<float>> rows = stackalloc Vector128<float>[4];
        for (int row = 0; row < 4; row++)
        {
            ReadOnlySpan<short> own = differences.Slice(row * stride, 4);
            rows[row] = Vector128.Create((float)own[0], own[1], own[2], own[3]);
        }

        Pass4(rows, (kind & 1) != 0);
        (rows[0], rows[1], rows[2], rows[3]) = (
            Vector128.Create(rows[0][0], rows[1][0], rows[2][0], rows[3][0]),
            Vector128.Create(rows[0][1], rows[1][1], rows[2][1], rows[3][1]),
            Vector128.Create(rows[0][2], rows[1][2], rows[2][2], rows[3][2]),
            Vector128.Create(rows[0][3], rows[1][3], rows[2][3], rows[3][3])
        );
        Pass4(rows, (kind & 2) != 0);
        for (int i = 0; i < 4; i++)
            (rows[i] * 4f).CopyTo(values[(4 * i)..]);
    }

    private static void Pass4(Span<Vector128<float>> rows, bool isSmall)
    {
        rows = rows[..4];
        (Vector128<float> a, Vector128<float> b, Vector128<float> c, Vector128<float> d) = (rows[0], rows[1], rows[2], rows[3]);
        if (isSmall)
        {
            ReadOnlySpan<float> small = Small[0];
            for (int i = 0; i < 4; i++)
                rows[i] = a * small[4 * i] + b * small[4 * i + 1] + c * small[4 * i + 2] + d * small[4 * i + 3];
            return;
        }

        const float Root = 0.70710678f,
            Long = 0.92387953f,
            Short = 0.38268343f;
        (Vector128<float> e, Vector128<float> f, Vector128<float> g, Vector128<float> h) = (a + d, b + c, a - d, b - c);
        (rows[0], rows[1], rows[2], rows[3]) = ((e + f) * Root, g * Long + h * Short, (e - f) * Root, g * Short - h * Long);
    }

    // The odd patterns of a length, for differences that come from the middle outwards.
    private static float[] MakeOdd(int length)
    {
        int half = length / 2;
        var patterns = new float[half * half];
        for (int k = 0; k < half; k++)
        {
            for (int i = 0; i < half; i++)
                patterns[k * half + i] = (float)Math.Cos((2 * (half - 1 - i) + 1) * (2 * k + 1) * Math.PI / (2 * length));
        }

        return patterns;
    }

    private static float[] MakeSmall(int length)
    {
        var patterns = new float[length * length];
        for (int k = 0; k < length; k++)
        {
            for (int i = 0; i < length; i++)
                patterns[k * length + i] = (float)Math.Sin((2 * i + 1) * (2 * k + 1) * Math.PI / (4 * length));
        }

        return patterns;
    }

    private static float[] MakeSmall4()
    {
        var patterns = new float[16];
        for (int k = 0; k < 4; k++)
        {
            for (int i = 0; i < 4; i++)
                patterns[4 * k + i] = (float)(2 * Math.Sqrt(2) / 3 * Math.Sin((i + 1) * (2 * k + 1) * Math.PI / 9));
        }

        return patterns;
    }
}
