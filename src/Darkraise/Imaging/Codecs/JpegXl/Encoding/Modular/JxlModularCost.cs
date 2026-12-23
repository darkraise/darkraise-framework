// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_modular.cc, enc_cluster.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.Modular;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// EstimateCost: the bits an image would take with the gradient predictor and one histogram per range of the three
// neighbours. An instance gathers one channel, row by row; the estimate adds the channels' entropies in channel and context
// order, because the float sum decides between transforms.
internal sealed class JxlModularCost
{
    // The tokens of HybridUintConfig(4, 2, 0): a residual below 16 is its own token, a larger one keeps its two highest
    // bits beside its length. A 32-bit residual gives token 127.
    private const int SplitToken = 16;
    private const int SplitExponent = 4;
    private const int MsbInToken = 2;
    private const int Tokens = 128;

    private const int WidestRange = 500;
    private const int Contexts = 17;

    private static readonly byte[] ContextOfRange = BuildContexts();

    private readonly int[] _counts = new int[Contexts * Tokens];
    private long _extraBits;

    private static ReadOnlySpan<int> Cutoffs => [0, 1, 3, 5, 7, 11, 15, 23, 31, 47, 63, 95, 127, 191, 255, 392, WidestRange];

    public static float Estimate(JxlEncodeImage image, CancellationToken cancellationToken)
    {
        var costs = new JxlModularCost[image.Channels.Count];
        for (int c = 0; c < costs.Length; c++)
        {
            costs[c] = Of(image.Channels[c], cancellationToken);
        }

        return Total(costs);
    }

    public static JxlModularCost Of(JxlEncodeChannel channel, CancellationToken cancellationToken)
    {
        var cost = new JxlModularCost();
        ReadOnlySpan<int> above = [];
        for (int y = 0; y < channel.Height; y++)
        {
            if (y % JxlForwardRct.RowsPerCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            ReadOnlySpan<int> row = channel.Row(y);
            cost.AddRow(above, row);
            above = row;
        }

        return cost;
    }

    public static float Total(ReadOnlySpan<JxlModularCost> channels)
    {
        float entropy = 0;
        long extraBits = 0;
        foreach (JxlModularCost channel in channels)
        {
            for (int context = 0; context < Contexts; context++)
            {
                entropy += Entropy(channel._counts.AsSpan(context * Tokens, Tokens));
            }

            extraBits += channel._extraBits;
        }

        return entropy + extraBits;
    }

    public void Clear()
    {
        Array.Clear(_counts);
        _extraBits = 0;
    }

    // The next row, below above, which is empty for the first one.
    public void AddRow(ReadOnlySpan<int> above, ReadOnlySpan<int> row)
    {
        if (row.IsEmpty)
        {
            return;
        }

        // Without a row above, the sample to the left stands for all three neighbours; without one to the left, the
        // sample above does.
        int left = above.IsEmpty ? 0 : above[0];
        Add(left, left, left, row[0]);
        if (above.IsEmpty)
        {
            for (int i = 1; i < row.Length; i++)
            {
                Add(row[i - 1], row[i - 1], row[i - 1], row[i]);
            }

            return;
        }

        above = above[..row.Length];
        for (int x = JxlSimd.Width == SimdWidth.Scalar ? 1 : AddVectors(above, row); x < row.Length; x++)
        {
            Add(row[x - 1], above[x], above[x - 1], row[x]);
        }
    }

    // Add for the samples from the second on, four at a time; the index of the first one left. The scalar comparisons
    // become branches that noise makes unpredictable, which costs several times as much.
    private int AddVectors(ReadOnlySpan<int> above, ReadOnlySpan<int> row)
    {
        int[] counts = _counts;
        byte[] contexts = ContextOfRange;
        ref int aboveStart = ref MemoryMarshal.GetReference(above);
        ref int rowStart = ref MemoryMarshal.GetReference(row);
        Span<int> ranges = stackalloc int[Vector128<int>.Count];
        Span<int> tokens = stackalloc int[Vector128<int>.Count];
        Vector128<int> extraBits = Vector128<int>.Zero;
        int x = 1;
        for (; x <= row.Length - Vector128<int>.Count; x += Vector128<int>.Count)
        {
            var left = Vector128.LoadUnsafe(ref rowStart, (nuint)x - 1);
            var value = Vector128.LoadUnsafe(ref rowStart, (nuint)x);
            var topLeft = Vector128.LoadUnsafe(ref aboveStart, (nuint)x - 1);
            var top = Vector128.LoadUnsafe(ref aboveStart, (nuint)x);
            Vector128<int> low = Vector128.Min(left, top);
            Vector128<int> high = Vector128.Max(left, top);
            Vector128<int> range = Vector128.Max(high, topLeft) - Vector128.Min(low, topLeft);
            Vector128<int> residual = value - Vector128.Min(Vector128.Max(left + top - topLeft, low), high);
            Vector128<int> packed = (residual << 1) ^ (residual >> 31);

            // A float's exponent and its two highest fraction bits are the token of a value from 16 on. The values, below
            // 2^18, convert exactly.
            Vector128<int> token = (Vector128.ConvertToSingle(packed).AsInt32() >> 21) - Vector128.Create(127 << MsbInToken);
            Vector128<int> isSplit = Vector128.GreaterThanOrEqual(packed, Vector128.Create(SplitToken));
            extraBits += ((token >> MsbInToken) - Vector128.Create(MsbInToken)) & isSplit;
            Vector128.ConditionalSelect(isSplit, token, packed).CopyTo(tokens);
            Vector128.Min(range, Vector128.Create(WidestRange)).CopyTo(ranges);
            for (int lane = 0; lane < tokens.Length; lane++)
            {
                counts[(contexts[ranges[lane]] * Tokens) + tokens[lane]]++;
            }
        }

        _extraBits += Vector128.Sum(extraBits);
        return x;
    }

    private void Add(int left, int top, int topLeft, int value)
    {
        int range = Math.Max(Math.Max(left, top), topLeft) - Math.Min(Math.Min(left, top), topLeft);
        int residual = value - JxlModularDecoder.ClampedGradient(top, left, topLeft);
        uint packed = (uint)((residual << 1) ^ (residual >> 31));
        int token = (int)packed;
        if (packed >= SplitToken)
        {
            int log = BitOperations.Log2(packed);
            int extraBits = log - MsbInToken;
            token = SplitToken + ((log - SplitExponent) << MsbInToken) + (int)((packed - (1u << log)) >> extraBits);
            _extraBits += extraBits;
        }

        _counts[(ContextOfRange[Math.Min(range, WidestRange)] * Tokens) + token]++;
    }

    // HistogramEntropy.
    private static float Entropy(ReadOnlySpan<int> counts)
    {
        int total = 0;
        foreach (int count in counts)
        {
            total += count;
        }

        if (total == 0)
        {
            return 0;
        }

        var zero = JxlFloat8.Splat(0);
        var all = JxlFloat8.Splat(total);
        var inverse = JxlFloat8.Splat(1.0f / total);
        JxlFloat8 sum = zero;
        Span<float> lanes = stackalloc float[8];
        for (int i = 0; i < counts.Length; i += lanes.Length)
        {
            ReadOnlySpan<int> block = counts.Slice(i, lanes.Length);
            if (!block.ContainsAnyExcept(0))
            {
                continue;
            }

            for (int lane = 0; lane < lanes.Length; lane++)
            {
                lanes[lane] = block[lane];
            }

            var count = JxlFloat8.Load(lanes);
            sum += JxlFloat8.IfLess(count, all, zero - (count * JxlFastMath.FastLog2f(inverse * count)), zero);
        }

        return JxlFloat8.Sum(sum);
    }

    // A range's context is the number of cutoffs above it.
    private static byte[] BuildContexts()
    {
        byte[] contexts = new byte[WidestRange + 1];
        for (int range = 0; range < contexts.Length; range++)
        {
            foreach (int cutoff in Cutoffs)
            {
                contexts[range] += cutoff > range ? (byte)1 : (byte)0;
            }
        }

        return contexts;
    }
}
