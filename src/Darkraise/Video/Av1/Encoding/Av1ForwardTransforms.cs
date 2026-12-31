using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>Turns samples into the values of their waves, as exactly as numbers with a point allow.</summary>
/// <remarks>
/// All kinds are the same sums with other weights. Cosines are the same from both ends but for their signs, so that long ones need half the
/// work. Vectors are always of 256 bits, so that a video is the same everywhere.
/// </remarks>
internal sealed class Av1ForwardTransforms
{
    private const int Most = 64,
        // Only so many waves are ever written along a side.
        MostWaves = 32,
        Lane = 8;

    // How the samples of a column or row are weighed.
    private const int Cosine = 0,
        Sine = 1,
        FlippedSine = 2,
        Same = 3;

    private static readonly float[]?[] Weights = MakeWeights();

    private readonly float[] _samples = new float[Most * Most + Lane];
    private readonly float[] _between = new float[MostWaves * Most * 2 + Lane];

    /// <summary>Transforms the differences of a block.</summary>
    /// <param name="from">The differences.</param>
    /// <param name="stride">How far its rows are apart.</param>
    /// <param name="to">Takes the values, at most 32 x 32.</param>
    /// <param name="size">How large it is.</param>
    /// <param name="kind">Which waves are taken.</param>
    internal void Transform(ReadOnlySpan<short> from, int stride, Span<int> to, TxSize size, TxType kind)
    {
        int width = TxSizes.Width(size),
            height = TxSizes.Height(size),
            across = Math.Min(width, MostWaves),
            down = Math.Min(height, MostWaves),
            // Whole vectors, also of 4 samples.
            columns = Math.Max(height, Lane);
        (int upright, int flat) = WaysOf(kind);
        Load(from, stride, width, height, columns);
        Upright(Weights[IndexOf(flat, width)]!, width, across, columns, IsFolded(flat, width));
        Flat(
            Weights[IndexOf(upright, height)]!,
            height,
            down,
            across,
            columns,
            IsFolded(upright, height),
            to,
            8 >> TxSizes.Scale(size)
        );
    }

    private static bool IsFolded(int way, int length) => way == Cosine && length >= 16;

    private static int IndexOf(int way, int length) => 4 * (System.Numerics.BitOperations.Log2((uint)length) - 2) + way;

    private static (int Upright, int Flat) WaysOf(TxType kind) =>
        kind switch
        {
            TxType.DctDct => (Cosine, Cosine),
            TxType.AdstDct => (Sine, Cosine),
            TxType.DctAdst => (Cosine, Sine),
            TxType.AdstAdst => (Sine, Sine),
            TxType.FlipAdstDct => (FlippedSine, Cosine),
            TxType.DctFlipAdst => (Cosine, FlippedSine),
            TxType.FlipAdstFlipAdst => (FlippedSine, FlippedSine),
            TxType.AdstFlipAdst => (Sine, FlippedSine),
            TxType.FlipAdstAdst => (FlippedSine, Sine),
            TxType.Idtx => (Same, Same),
            TxType.VDct => (Cosine, Same),
            TxType.HDct => (Same, Cosine),
            TxType.VAdst => (Sine, Same),
            TxType.HAdst => (Same, Sine),
            TxType.VFlipAdst => (FlippedSine, Same),
            _ => (Same, FlippedSine),
        };

    // For each sample the weights in all waves, in whole vectors.
    private static float[]?[] MakeWeights()
    {
        var all = new float[]?[5 * 4];
        for (int length = 4; length <= Most; length *= 2)
        {
            for (int way = Cosine; way <= Same; way++)
            {
                if (length > MostWaves && way != Cosine || length == MostWaves && way is Sine or FlippedSine)
                    continue;
                int waves = Math.Max(Math.Min(length, MostWaves), Lane);
                var weights = new float[length * waves];
                for (int sample = 0; sample < length; sample++)
                {
                    for (int wave = 0; wave < Math.Min(length, MostWaves); wave++)
                        weights[sample * waves + wave] = (float)WeightOf(way, length, sample, wave);
                }

                all[IndexOf(way, length)] = weights;
            }
        }

        return all;
    }

    private static double WeightOf(int way, int length, int sample, int wave) =>
        way switch
        {
            Cosine => Math.Sqrt((wave == 0 ? 1.0 : 2.0) / length) * Math.Cos(Math.PI * (2 * sample + 1) * wave / (2 * length)),
            Sine when length == 4 => 2.0 / 3 * Math.Sin(Math.PI * (sample + 1) * (2 * wave + 1) / 9),
            Sine => Math.Sqrt(2.0 / length) * Math.Sin(Math.PI * (2 * sample + 1) * (2 * wave + 1) / (4 * length)),
            FlippedSine => WeightOf(Sine, length, length - 1 - sample, wave),
            _ => sample == wave ? 1 : 0,
        };

    // Values stand column after column, and so do the samples from the beginning.
    private void Load(ReadOnlySpan<short> from, int stride, int width, int height, int columns)
    {
        _ = from[(height - 1) * stride + width - 1];
        ref short first = ref MemoryMarshal.GetReference(from);
        ref float to = ref MemoryMarshal.GetArrayDataReference(_samples);
        Span<Vector256<float>> square = stackalloc Vector256<float>[Lane];
        for (int row = 0; row < height; row += Lane)
        {
            for (int column = 0; column < width; column += Lane)
            {
                square.Clear();
                for (int i = 0; i < Math.Min(Lane, height - row); i++)
                {
                    ref short own = ref Unsafe.Add(ref first, (row + i) * stride + column);
                    Vector128<short> samples =
                        width == 4
                            ? Vector128.CreateScalar(Unsafe.ReadUnaligned<long>(ref Unsafe.As<short, byte>(ref own))).AsInt16()
                            : Vector128.LoadUnsafe(ref own);
                    square[i] = Vector256.ConvertToSingle(Vector256.WidenLower(samples.ToVector256()));
                }

                Vp9.Encoding.Vp9ForwardTransforms.Transpose(square);
                for (int i = 0; i < Lane; i++)
                    square[i].StoreUnsafe(ref to, (nuint)((column + i) * columns + row));
            }
        }
    }

    // Adds up the rows, each weighed, for each wave.
    private void Upright(float[] weights, int height, int waves, int columns, bool isFolded)
    {
        ref float samples = ref MemoryMarshal.GetArrayDataReference(_samples),
            between = ref MemoryMarshal.GetArrayDataReference(_between),
            own = ref MemoryMarshal.GetArrayDataReference(weights);
        int step = Math.Max(waves, Lane),
            count = height;
        if (isFolded)
        {
            // The sums of what lies equally far from both ends come first, and their differences behind them.
            count = height / 2;
            for (int row = 0; row < count; row++)
            {
                for (int i = 0; i < columns; i += Lane)
                {
                    nuint first = (nuint)(row * columns + i),
                        last = (nuint)((height - 1 - row) * columns + i);
                    Vector256<float> a = Vector256.LoadUnsafe(ref samples, first),
                        b = Vector256.LoadUnsafe(ref samples, last);
                    (a + b).StoreUnsafe(ref samples, first);
                    (a - b).StoreUnsafe(ref samples, last);
                }
            }
        }

        for (int wave = 0; wave < waves; wave++)
        {
            bool isBehind = isFolded && (wave & 1) != 0;
            nint next = isBehind ? -columns : columns,
                at = isBehind ? (height - 1) * columns : 0;
            for (int i = 0; i < columns; i += 2 * Lane)
            {
                Vector256<float> left = default,
                    right = default;
                ref float from = ref Unsafe.Add(ref samples, at + i);
                ref float weight = ref Unsafe.Add(ref own, wave);
                if (columns == Lane)
                {
                    for (int row = 0; row < count; row++)
                    {
                        left += Vector256.LoadUnsafe(ref from) * weight;
                        from = ref Unsafe.Add(ref from, next);
                        weight = ref Unsafe.Add(ref weight, step);
                    }

                    left.StoreUnsafe(ref between, (nuint)(wave * columns));
                    break;
                }

                for (int row = 0; row < count; row++)
                {
                    var one = Vector256.Create(weight);
                    left += Vector256.LoadUnsafe(ref from) * one;
                    right += Vector256.LoadUnsafe(ref from, Lane) * one;
                    from = ref Unsafe.Add(ref from, next);
                    weight = ref Unsafe.Add(ref weight, step);
                }

                left.StoreUnsafe(ref between, (nuint)(wave * columns + i));
                right.StoreUnsafe(ref between, (nuint)(wave * columns + i + Lane));
            }
        }
    }

    // The same along each row, for all waves at once.
    private void Flat(float[] weights, int width, int waves, int rows, int columns, bool isFolded, Span<int> to, float scale)
    {
        ref float between = ref MemoryMarshal.GetArrayDataReference(_between),
            own = ref MemoryMarshal.GetArrayDataReference(weights);
        int step = Math.Max(waves, Lane),
            count = isFolded ? width / 2 : width;
        var all = Vector256.Create(scale);
        Span<float> pairs = stackalloc float[Most];
        ref float pair = ref MemoryMarshal.GetReference(pairs);
        for (int row = 0; row < rows; row++)
        {
            ref float from = ref Unsafe.Add(ref between, row * columns);
            for (int i = 0; i < count && isFolded; i++)
            {
                float a = Unsafe.Add(ref from, i),
                    b = Unsafe.Add(ref from, width - 1 - i);
                Unsafe.Add(ref pair, 2 * i) = a + b;
                Unsafe.Add(ref pair, 2 * i + 1) = a - b;
            }

            for (int wave = 0; wave < waves; wave += Lane)
            {
                Vector256<float> sum = default;
                ref float weight = ref Unsafe.Add(ref own, wave);
                if (isFolded)
                {
                    // Every second wave takes the differences.
                    for (int i = 0; i < count; i++)
                    {
                        long both = Unsafe.ReadUnaligned<long>(ref Unsafe.As<float, byte>(ref Unsafe.Add(ref pair, 2 * i)));
                        sum += Vector256.Create(both).AsSingle() * Vector256.LoadUnsafe(ref weight, (nuint)(i * step));
                    }
                }
                else
                {
                    for (int i = 0; i < count; i++)
                        sum += Unsafe.Add(ref from, i) * Vector256.LoadUnsafe(ref weight, (nuint)(i * step));
                }

                Vector256<int> values = Vector256.ConvertToInt32(Vector256.Round(sum * all));
                if (waves < Lane)
                    values.GetLower().CopyTo(to[(row * waves)..]);
                else
                    values.CopyTo(to[(row * waves + wave)..]);
            }
        }
    }
}
