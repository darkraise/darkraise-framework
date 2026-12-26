// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/modular/encoding/enc_ma.cc, enc_encoding.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;

// What the learner is asked for: the predictors a leaf may take, the first for the root; the properties a split may use,
// in libjxl's order; and how many ranges a property's values fall into.
internal sealed record JxlLearnerSettings(JxlPredictor[] Predictors, int[] Properties, int PropertyRanges)
{
    // ModularFrameEncoder::Init. A VarDCT frame learns with the Gradient predictor alone.
    public static JxlLearnerSettings For(JxlEncoderParameters parameters, JxlStreamLayout layout)
    {
        const int FewStreams = 30;
        int[] order = layout.Count < FewStreams ? [0, 15, 9, 10, 11, 12, 13] : [0, 1, 15, 9, 10, 11, 12];
        var (properties, ranges) = parameters.Effort switch
        {
            <= 4 => (3, 16),
            5 => (4, 24),
            6 => (5, 32),
            _ => (7, 48),
        };
        return new JxlLearnerSettings(
            parameters.Kind == JxlFrameKind.Lossless ? [JxlPredictor.Weighted, JxlPredictor.Gradient] : [JxlPredictor.Gradient],
            order[..properties],
            ranges
        );
    }
}

// TreeSamples: half of the samples of some streams, each as the ranges its properties fall into and the tokens its
// residuals would take, equal ones counted once. A token fixes the number of raw bits after it (RawBits). Arrays have
// the size of the samples taken, counted before they are allocated.
internal sealed class JxlTreeSamples
{
    public const int Symbols = 256;

    private const int PropertyRange = 511;
    private const int DifferenceRange = 512;
    private const double Fraction = 0.5;
    private const double MinPerChannel = 1024.0;
    private const int StaticProperties = 2;

    private readonly JxlLearnerSettings _settings;
    private readonly byte[][] _ranges;

    private JxlTreeSamples(JxlLearnerSettings settings, int[][] thresholds, int capacity)
    {
        _settings = settings;
        Thresholds = thresholds;
        _ranges = Array.ConvertAll(thresholds, RangeOfValues);
        Tokens = new uint[capacity];
        Buckets = new byte[thresholds.Length][];
        for (int i = 0; i < Buckets.Length; i++)
        {
            Buckets[i] = new byte[capacity];
        }
    }

    public JxlPredictor[] Predictors => _settings.Predictors;

    public int[] Properties => _settings.Properties;

    // Per property, the upper bounds of its ranges but the last: a value v is in the first range r with v <= Thresholds[r].
    public int[][] Thresholds { get; }

    // Per distinct sample, how often it was taken in the high 16 bits, the first predictor's token in the lowest eight and
    // the second's above.
    public uint[] Tokens { get; }

    // Per property, the range of each distinct sample.
    public byte[][] Buckets { get; }

    // The distinct samples.
    public int Count { get; private set; }

    // The samples taken.
    public long Taken { get; private set; }

    // The raw bits after a token of HybridUintConfig(4, 1, 2).
    public static int RawBits(int token) => token < 16 ? 0 : ((token - 16) >> 3) + 1;

    // CollectPixelSamples and GatherTreeData over streams, in the order of their numbers. The thresholds of the stream
    // property come from the streams' numbers, or, for the tree of one stream, there are none.
    public static JxlTreeSamples Collect(
        IReadOnlyList<JxlModularStream> streams,
        JxlLearnerSettings settings,
        bool localTree,
        CancellationToken cancellationToken
    )
    {
        int[][] thresholds = ChooseThresholds(streams, settings, localTree, cancellationToken);
        var perSize = new Dictionary<long, int>();
        var pieces = new List<Piece>();
        long taken = 0;
        foreach (JxlModularStream stream in streams)
        {
            for (int c = 0; c < stream.Image.Channels.Count; c++)
            {
                JxlEncodeChannel channel = stream.Image.Channels[c];
                long size = (long)channel.Width * channel.Height;
                if (size == 0)
                {
                    continue;
                }

                if (!perSize.TryGetValue(size, out int count))
                {
                    count = Choice.Count(size);
                    perSize.Add(size, count);
                }

                pieces.Add(new Piece(channel, c, stream.Id, count));
                taken += count;
            }
        }

        var samples = new JxlTreeSamples(settings, thresholds, checked((int)taken)) { Taken = taken };
        samples.Gather(pieces, cancellationToken);
        return samples;
    }

    // Equal samples are looked for among those with the same ranges of the two static properties: these are gathered one
    // after another, so that the table that finds them stays small.
    private void Gather(List<Piece> pieces, CancellationToken cancellationToken)
    {
        int StaticKey(Piece piece)
        {
            int key = 0;
            for (int i = 0; i < Properties.Length; i++)
            {
                if (Properties[i] < StaticProperties)
                {
                    key = (key << 8) | Range(i, Properties[i] == 0 ? piece.ChannelIndex : piece.StreamId);
                }
            }

            return key;
        }

        foreach (var run in pieces.GroupBy(StaticKey))
        {
            var distinct = new DistinctSamples(run.Sum(piece => piece.Count));
            foreach (Piece piece in run)
            {
                Gather(piece, distinct, cancellationToken);
            }

            Append(distinct, run.First());
        }
    }

    private void Gather(Piece piece, DistinctSamples distinct, CancellationToken cancellationToken)
    {
        int width = piece.Channel.Width;
        ReadOnlySpan<int> samples = piece.Channel.Samples;
        var state = new JxlWeightedState(JxlWpHeader.Default, width);
        var choice = new Choice((long)width * piece.Channel.Height);
        int[] error = new int[1];
        bool onlyGradient = Predictors.Length == 1;
        for (int y = 0; y < piece.Channel.Height; y++)
        {
            JxlTreeBuilder.CheckRow(y, cancellationToken);
            for (int x = 0; x < width; x++)
            {
                int sample = samples[(y * width) + x];
                var around = new JxlNeighbours(samples, width, x, y);
                int weighted = around.Weighted(state, width, x, y, error);
                if (choice.Next())
                {
                    uint tokens = Token(sample - around.Gradient);
                    distinct.Add(Key(around, error[0], onlyGradient ? tokens : (tokens << 8) | Token(sample - weighted)));
                }

                state.UpdateErrors(sample, x, y, width);
            }
        }
    }

    // The tokens in the lowest 16 bits, then eight bits per property that is not static, in the order of the properties.
    private ulong Key(in JxlNeighbours around, int error, uint tokens)
    {
        ulong key = tokens;
        int shift = 16;
        for (int i = 0; i < Properties.Length; i++)
        {
            int value;
            switch (Properties[i])
            {
                case < StaticProperties:
                    continue;
                case JxlNeighbours.GradientProperty:
                    value = around.PlainGradient;
                    break;
                case 10:
                    value = around.Left - around.TopLeft;
                    break;
                case 11:
                    value = around.TopLeft - around.Top;
                    break;
                case 12:
                    value = around.Top - around.TopRight;
                    break;
                case 13:
                    value = around.Top - around.TopTop;
                    break;
                default:
                    value = error;
                    break;
            }

            key |= (ulong)Range(i, value) << shift;
            shift += 8;
        }

        return key;
    }

    private void Append(DistinctSamples distinct, Piece piece)
    {
        ReadOnlySpan<ulong> keys = distinct.Keys;
        ReadOnlySpan<ushort> counts = distinct.Counts;
        Span<uint> tokens = Tokens.AsSpan(Count, keys.Length);
        for (int i = 0; i < keys.Length; i++)
        {
            tokens[i] = (ushort)keys[i] | ((uint)counts[i] << 16);
        }

        int shift = 16;
        for (int p = 0; p < Properties.Length; p++)
        {
            Span<byte> buckets = Buckets[p].AsSpan(Count, keys.Length);
            if (Properties[p] < StaticProperties)
            {
                buckets.Fill(Range(p, Properties[p] == 0 ? piece.ChannelIndex : piece.StreamId));
                continue;
            }

            for (int i = 0; i < keys.Length; i++)
            {
                buckets[i] = (byte)(keys[i] >> shift);
            }

            shift += 8;
        }

        Count += keys.Length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Token(int residual)
    {
        uint value = JxlNeighbours.Pack(residual);
        if (value < 16)
        {
            return value;
        }

        int bits = BitOperations.Log2(value);
        uint below = value - (1u << bits);
        return 16 + ((uint)(bits - 4) << 3) + ((below >> (bits - 1)) << 2) + (below & 3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte Range(int property, int value) =>
        _ranges[property][Math.Clamp(value, -PropertyRange, PropertyRange) + PropertyRange];

    // property_mapping: the range of every value from -PropertyRange to PropertyRange. Where the thresholds are more than
    // 255 it keeps the range's low eight bits, as libjxl does, which only puts rare values into a wrong range.
    private static byte[] RangeOfValues(int[] thresholds)
    {
        byte[] ranges = new byte[(2 * PropertyRange) + 1];
        int range = 0;
        for (int i = 0; i < ranges.Length; i++)
        {
            while (range < thresholds.Length && i - PropertyRange > thresholds[range])
            {
                range++;
            }

            ranges[i] = unchecked((byte)range);
        }

        return ranges;
    }

    private static int[][] ChooseThresholds(
        IReadOnlyList<JxlModularStream> streams,
        JxlLearnerSettings settings,
        bool localTree,
        CancellationToken cancellationToken
    )
    {
        uint[] perStream = new uint[localTree ? 1 : streams[^1].Id + 1];
        uint[] perChannel = new uint[streams.Max(stream => stream.Image.Channels.Count)];
        uint[] differences = new uint[(2 * DifferenceRange) + 1];
        foreach (JxlModularStream stream in streams)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CountDifferences(stream.Image, localTree ? 0 : stream.Id, perStream, perChannel, differences);
        }

        int[] ofDifferences = QuantizeDifferences(differences, settings.PropertyRanges);
        return Array.ConvertAll(
            settings.Properties,
            property =>
                property switch
                {
                    0 => QuantizeHistogram(perChannel, settings.PropertyRanges),
                    1 => QuantizeHistogram(perStream, settings.PropertyRanges),
                    JxlNeighbours.WeightedProperty => settings.PropertyRanges < 32
                        ? [-127, -63, -31, -15, -7, -3, -1, 0, 1, 3, 7, 15, 31, 63, 127]
                        :
                        [
                            .. (ReadOnlySpan<int>)[-255, -191, -127, -95, -63, -47, -31, -23, -15, -11, -7, -5, -3, -1, 0],
                            .. (ReadOnlySpan<int>)[1, 3, 5, 7, 11, 15, 23, 31, 47, 63, 95, 127, 191, 255],
                        ],
                    _ => ofDifferences,
                }
        );
    }

    // CollectPixelSamples: a twentieth of the samples, for the differences between neighbours in a row.
    private static void CountDifferences(
        JxlEncodeImage image,
        int streamId,
        uint[] perStream,
        uint[] perChannel,
        uint[] differences
    )
    {
        var random = new Xorshift((uint)streamId);
        float scale = (float)(1.0 / (float)Math.Log(1 - (float)(Fraction * 0.1)));
        long skip = random.Geometric(scale);
        for (int c = 0; c < image.Channels.Count; c++)
        {
            JxlEncodeChannel channel = image.Channels[c];
            if (channel.Width <= 1 || channel.Height == 0)
            {
                continue;
            }

            long size = (long)channel.Width * channel.Height;
            perStream[streamId] += (uint)size;
            perChannel[c] += (uint)size;
            for (; skip < size; skip += random.Geometric(scale) + 1L)
            {
                int at = (int)skip;
                int beside = at % channel.Width == 0 ? at + 1 : at - 1;
                long difference = (long)channel.Samples[at] - channel.Samples[beside];
                int clamped = Math.Clamp(unchecked((int)difference), -DifferenceRange, DifferenceRange);
                differences[clamped + DifferenceRange]++;
            }

            skip -= size;
        }
    }

    // QuantizeSamples over the counts of the clamped values.
    private static int[] QuantizeDifferences(uint[] counts, int ranges)
    {
        int first = Array.FindIndex(counts, count => count != 0);
        if (first < 0)
        {
            return [];
        }

        // libjxl counts from the smallest value on, over as many values as there are in the whole range.
        uint[] shifted = new uint[counts.Length];
        counts.AsSpan(first).CopyTo(shifted);
        return Array.ConvertAll(QuantizeHistogram(shifted, ranges), threshold => threshold + first - DifferenceRange);
    }

    // The values that split a histogram into at most ranges parts of about equal weight; after the last value that occurs,
    // every value is one, as in libjxl.
    private static int[] QuantizeHistogram(uint[] histogram, int ranges)
    {
        var thresholds = new List<int>();
        ulong sum = 0;
        foreach (uint count in histogram)
        {
            sum += count;
        }

        ulong below = 0;
        ulong part = 1;
        for (int i = 0; i + 1 < histogram.Length; i++)
        {
            below += histogram[i];
            if (below >= part * sum / (ulong)ranges)
            {
                thresholds.Add(i);
                while (below > part * sum / (ulong)ranges)
                {
                    part++;
                }
            }
        }

        return [.. thresholds];
    }

    // One channel of one stream and the samples taken from it.
    private readonly record struct Piece(JxlEncodeChannel Channel, int ChannelIndex, int StreamId, int Count);

    // libjxl's Rng.
    private struct Xorshift(ulong seed)
    {
        private ulong _s0 = 0x94D049BB133111EB;
        private ulong _s1 = unchecked(0xBF58476D1CE4E5B9 + seed);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong Next()
        {
            ulong a = _s0;
            ulong b = _s1;
            ulong bits = unchecked(a + b);
            _s0 = b;
            a ^= a << 23;
            _s1 = a ^ b ^ (a >> 18) ^ (b >> 5);
            return bits;
        }

        public uint Geometric(float scale)
        {
            float uniform = BitConverter.UInt32BitsToSingle((uint)(Next() >> 41) | 0x3F800000) - 1.0f;
            return (uint)((float)Math.Log(1 - uniform) * scale);
        }
    }

    // Which samples of a channel are taken; the choice depends only on the channel's size.
    private struct Choice(long size)
    {
        private readonly uint _threshold = (uint)(uint.MaxValue * Math.Max(Fraction, Math.Min(1.0, MinPerChannel / size)));
        private Xorshift _random = new(0);

        public static int Count(long size)
        {
            var choice = new Choice(size);
            int count = 0;
            for (long i = 0; i < size; i++)
            {
                count += choice.Next() ? 1 : 0;
            }

            return count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Next() => (uint)(_random.Next() >> 32) <= _threshold;
    }

    // The different keys among up to capacity ones, found through a table that looks at two places per key and gives up
    // when both hold others, as libjxl's; a key met more than 65,535 times is entered again.
    private sealed class DistinctSamples(int capacity)
    {
        private readonly ulong[] _keys = new ulong[capacity];
        private readonly ushort[] _counts = new ushort[capacity];
        private readonly int[] _table = new int[BitOperations.RoundUpToPowerOf2((uint)capacity | 1)];
        private int _count;

        public ReadOnlySpan<ulong> Keys => _keys.AsSpan(0, _count);

        public ReadOnlySpan<ushort> Counts => _counts.AsSpan(0, _count);

        public void Add(ulong key)
        {
            int[] table = _table;
            ulong hash = unchecked(key * 0x9E3779B97F4A7C15);
            ref int first = ref table[(int)(hash >> 32) & (table.Length - 1)];
            if (Matches(ref first, key))
            {
                return;
            }

            ref int second = ref table[(int)((hash ^ (key >> 32)) >> 16) & (table.Length - 1)];
            if (Matches(ref second, key))
            {
                return;
            }

            _keys[_count] = key;
            _counts[_count] = 1;
            _count++;
            if (first == 0)
            {
                first = _count;
            }
            else if (second == 0)
            {
                second = _count;
            }
        }

        // Entries are one more than the key's place, 0 where there is none.
        private bool Matches(ref int entry, ulong key)
        {
            int at = entry - 1;
            if (at < 0 || _keys[at] != key)
            {
                return false;
            }

            if (++_counts[at] == ushort.MaxValue)
            {
                entry = 0;
            }

            return true;
        }
    }
}
