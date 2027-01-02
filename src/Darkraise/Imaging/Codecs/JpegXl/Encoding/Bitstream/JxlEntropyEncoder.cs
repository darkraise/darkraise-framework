// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_ans.cc, enc_ans.h, dec_ans.h, dec_ans.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// A HybridUintConfig: how a value splits into a symbol and raw bits.
internal readonly record struct JxlUintConfig(int SplitExponent, int MsbInToken, int LsbInToken)
{
    // What the format's length symbols of LZ77 use, and the default for everything else.
    public static JxlUintConfig Lengths => default;

    public static JxlUintConfig Default => new(4, 2, 0);

    // The symbol of value; the count raw bits of value from bit LsbInToken follow it.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Encode(uint value, out int count, out uint bits)
    {
        if (value < 1u << SplitExponent)
        {
            count = 0;
            bits = 0;
            return value;
        }

        int log = BitOperations.Log2(value);
        count = log - MsbInToken - LsbInToken;
        bits = (value >> LsbInToken) & ((1u << count) - 1);
        uint high = (value - (1u << log)) >> (log - MsbInToken);
        uint low = value & ((1u << LsbInToken) - 1);
        return (1u << SplitExponent) + ((uint)(log - SplitExponent) << (MsbInToken + LsbInToken)) + (high << LsbInToken) + low;
    }

    // One more than the highest symbol of the values up to value.
    public long SymbolLimit(uint value) =>
        value < 1u << SplitExponent
            ? value + 1L
            : (1L << SplitExponent) + ((BitOperations.Log2(value) - SplitExponent + 1L) << (MsbInToken + LsbInToken));

    // EncodeUintConfig.
    public void Write(JxlBitWriter writer, int logAlphabetSize)
    {
        writer.WriteBits((uint)SplitExponent, JxlBitReader.CeilLog2Nonzero((uint)logAlphabetSize + 1));
        if (SplitExponent != logAlphabetSize)
        {
            writer.WriteBits((uint)MsbInToken, JxlBitReader.CeilLog2Nonzero((uint)SplitExponent + 1));
            writer.WriteBits((uint)LsbInToken, JxlBitReader.CeilLog2Nonzero((uint)(SplitExponent - MsbInToken) + 1));
        }
    }
}

// The codes one group of streams shares.
internal sealed class JxlEntropyCodes
{
    // Context to histogram, over the caller's contexts and, with LZ77, one more for distances.
    public required byte[] ContextMap { get; init; }

    public required JxlUintConfig[] UintConfigs { get; init; }

    public required bool UsePrefixCode { get; init; }

    public required bool Lz77 { get; init; }

    // libjxl's estimate of the header's and the data's size, in bits.
    public required long Cost { get; init; }

    // Added to the symbol of a match length.
    internal uint Lz77MinSymbol { get; init; }

    // The first symbol of each histogram in PrefixSymbols or AnsSymbols.
    internal int[] FirstSymbols { get; init; } = [];

    internal JxlPrefixSymbol[] PrefixSymbols { get; init; } = [];

    internal JxlAnsSymbol[] AnsSymbols { get; init; } = [];

    // JxlAnsEncoder.TableSize states for each histogram.
    internal ushort[] AnsSlots { get; init; } = [];
}

// The entropy coder: prefix codes or ANS over clustered contexts, with LZ77 (ISO/IEC 18181-1 Annex C). It holds no
// state; two calls with the same input write the same bits.
internal static class JxlEntropyEncoder
{
    // The tokens between two looks at the cancellation token.
    internal const int TokensPerCheck = 65536;

    private const uint AnsState = 0x13 << 16;

    // Under this many tokens the tables of ANS cost more than they save.
    private const int MinAnsTokens = 100;

    private static readonly JxlUintConfig ContextMapConfig = new(2, 0, 1);

    private static readonly JxlUintConfig[] FastConfigs = [new(4, 2, 0), new(4, 1, 2), new(0, 0, 0), new(2, 0, 1)];

    private static readonly JxlUintConfig[] BestConfigs =
    [
        new(4, 2, 0),
        new(4, 1, 0),
        new(4, 2, 1),
        new(4, 2, 2),
        new(4, 1, 2),
        new(5, 2, 0),
        new(5, 1, 0),
        new(5, 2, 1),
        new(5, 2, 2),
        new(5, 1, 2),
        new(3, 2, 0),
        new(3, 1, 0),
        new(3, 2, 1),
        new(3, 1, 2),
        new(4, 1, 3),
        new(5, 1, 4),
        new(5, 2, 3),
        new(6, 1, 5),
        new(6, 2, 4),
        new(6, 0, 0),
        new(0, 0, 0),
        new(2, 0, 1),
        new(7, 0, 0),
        new(8, 0, 0),
        new(9, 0, 0),
        new(10, 0, 0),
        new(11, 0, 0),
        new(12, 0, 0),
    ];

    // Chooses the codes for streams, whose contexts are below contexts, and writes them to writer when it is not null.
    // Where LZ77 is chosen, the streams' tokens are replaced; the caller passes the same buffers to WriteTokens.
    public static JxlEntropyCodes BuildCodes(
        JxlHistogramParameters parameters,
        int contexts,
        IReadOnlyList<JxlTokenBuffer> streams,
        JxlBitWriter? writer,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentOutOfRangeException.ThrowIfLessThan(contexts, 1);
        ArgumentNullException.ThrowIfNull(streams);

        // Without a caller's writer the header goes into a scratch and is part of the estimate; with one, libjxl leaves most
        // of it out. The estimate decides nothing but the form a context map is written in.
        JxlBitWriter target = writer ?? new JxlBitWriter();
        long cost = 0;
        long start = target.Position;
        uint minSymbol = parameters.ForceHuffman ? 512u : 224u;
        bool lz77 = JxlLz77.Apply(parameters, contexts, streams, minSymbol, cancellationToken);
        target.WriteBool(lz77);
        if (lz77)
        {
            target.WriteU32(minSymbol, JxlU32.Val(224), JxlU32.Val(512), JxlU32.Val(4096), JxlU32.BitsOffset(15, 8));
            target.WriteU32(JxlLz77.MinLength, JxlU32.Val(3), JxlU32.Val(4), JxlU32.BitsOffset(2, 5), JxlU32.BitsOffset(8, 9));
        }

        CountScratch();
        if (lz77)
        {
            start = target.Position;
            JxlUintConfig.Lengths.Write(target, logAlphabetSize: 8);
            cost += target.Position - start;
            contexts++;
        }

        // The contexts are compared under one configuration; ConfigSearch then finds each cluster its own.
        JxlUintConfig config = FixedConfig(parameters.UintMethod);
        JxlHistogram[] histograms = CountSymbols(config, contexts, streams, minSymbol, cancellationToken);
        long tokens = 0;
        foreach (JxlTokenBuffer stream in streams)
        {
            tokens += stream.Count;
        }

        bool usePrefixCode =
            parameters.ForceHuffman
            || tokens < MinAnsTokens
            || parameters.Clustering == JxlClustering.Fastest
            || HaveOneSymbolEach(histograms);

        // BuildAndStoreEntropyCodes.
        var contextMap = new byte[contexts];
        List<JxlHistogram> clusters = [histograms[0]];
        if (contexts > 1)
        {
            clusters = JxlHistogramClustering.Cluster(parameters, histograms, contextMap, cancellationToken);
            if (writer is not null)
            {
                JxlContextMapEncoder.Write(writer, contextMap, clusters.Count, cancellationToken);
            }
        }

        var search = new ConfigSearch(streams, contextMap, usePrefixCode, lz77 ? minSymbol : null, cancellationToken);
        JxlUintConfig[] configs = search.Choose(parameters.UintMethod, clusters, out int logAlphabetSize);
        logAlphabetSize = usePrefixCode ? JxlPrefixEncoder.MaxLength : Math.Max(logAlphabetSize, 5);
        cost += usePrefixCode ? 1 : 3;
        target.WriteBool(usePrefixCode);
        if (!usePrefixCode)
        {
            target.WriteBits((uint)logAlphabetSize - 5, 2);
        }

        start = target.Position;
        foreach (JxlUintConfig chosen in configs)
        {
            chosen.Write(target, logAlphabetSize);
        }

        var firstSymbols = new int[clusters.Count];
        int symbols = 0;
        for (int i = 0; i < clusters.Count; i++)
        {
            firstSymbols[i] = symbols;
            symbols += clusters[i].AlphabetSize;
            if (usePrefixCode)
            {
                JxlAnsEncoder.WriteVarLength(target, clusters[i].AlphabetSize - 1, 4);
            }
        }

        CountScratch();
        var prefixSymbols = new JxlPrefixSymbol[usePrefixCode ? symbols : 0];
        var ansSymbols = new JxlAnsSymbol[usePrefixCode ? 0 : symbols];
        var ansSlots = new ushort[usePrefixCode ? 0 : clusters.Count * JxlAnsEncoder.TableSize];
        for (int i = 0; i < clusters.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<int> histogram = clusters[i].Counts;
            histogram = histogram[..Math.Min(histogram.Length, clusters[i].AlphabetSize)];
            if (usePrefixCode)
            {
                cost += BuildPrefixCode(histogram, prefixSymbols.AsSpan(firstSymbols[i]), target);
            }
            else
            {
                int firstSlot = i * JxlAnsEncoder.TableSize;
                cost += JxlAnsEncoder.Build(
                    parameters.Strategy,
                    histogram,
                    logAlphabetSize,
                    ansSymbols.AsSpan(firstSymbols[i], histogram.Length),
                    ansSlots.AsSpan(firstSlot, JxlAnsEncoder.TableSize),
                    firstSlot,
                    writer
                );
            }
        }

        return new JxlEntropyCodes
        {
            ContextMap = contextMap,
            UintConfigs = configs,
            UsePrefixCode = usePrefixCode,
            Lz77 = lz77,
            Cost = cost,
            Lz77MinSymbol = minSymbol,
            FirstSymbols = firstSymbols,
            PrefixSymbols = prefixSymbols,
            AnsSymbols = ansSymbols,
            AnsSlots = ansSlots,
        };

        void CountScratch()
        {
            if (writer is null)
            {
                cost += target.Position - start;
            }
        }
    }

    // Writes one stream with codes built from a set that held it. contextOffset is added to every token's context.
    public static void WriteTokens(
        ReadOnlySpan<JxlToken> tokens,
        JxlEntropyCodes codes,
        int contextOffset,
        JxlBitWriter writer,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(codes);
        ArgumentNullException.ThrowIfNull(writer);
        ReadOnlySpan<byte> contextMap = codes.ContextMap.AsSpan(contextOffset);
        if (codes.UsePrefixCode)
        {
            WritePrefixTokens(tokens, codes, contextMap, writer, cancellationToken);
        }
        else
        {
            WriteAnsTokens(tokens, codes, contextMap, writer, cancellationToken);
        }
    }

    // The next tokens to handle before the cancellation token is looked at again, taken off tokens.
    internal static ReadOnlySpan<JxlToken> TakeSlice(ref ReadOnlySpan<JxlToken> tokens, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int count = Math.Min(tokens.Length, TokensPerCheck);
        ReadOnlySpan<JxlToken> slice = tokens[..count];
        tokens = tokens[count..];
        return slice;
    }

    // Each context's symbols with every value under one configuration.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static JxlHistogram[] CountSymbols(
        JxlUintConfig config,
        int contexts,
        IReadOnlyList<JxlTokenBuffer> streams,
        uint minSymbol,
        CancellationToken cancellationToken
    )
    {
        var histograms = new JxlHistogram[contexts];
        for (int i = 0; i < contexts; i++)
        {
            histograms[i] = new JxlHistogram();
        }

        foreach (JxlTokenBuffer stream in streams)
        {
            ReadOnlySpan<JxlToken> tokens = stream.Tokens;
            while (!tokens.IsEmpty)
            {
                foreach (JxlToken token in TakeSlice(ref tokens, cancellationToken))
                {
                    uint symbol = token.IsLz77Length
                        ? minSymbol + JxlUintConfig.Lengths.Encode(token.Value, out _, out _)
                        : config.Encode(token.Value, out _, out _);
                    histograms[token.Context].Add(symbol);
                }
            }
        }

        return histograms;
    }

    // The configuration of the methods that try none, and the one the others start with.
    private static JxlUintConfig FixedConfig(JxlUintMethod method) =>
        method switch
        {
            JxlUintMethod.ContextMap => ContextMapConfig,
            JxlUintMethod.Fastest => default,
            _ => JxlUintConfig.Default,
        };

    private static bool HaveOneSymbolEach(JxlHistogram[] histograms)
    {
        foreach (JxlHistogram histogram in histograms)
        {
            histogram.UpdateEntropy();
            if (histogram.Entropy >= 1e-5)
            {
                return false;
            }
        }

        return true;
    }

    // The prefix code half of BuildAndStoreANSEncodingData: the bits of the code and of the data. symbols starts at the
    // histogram's first.
    private static long BuildPrefixCode(ReadOnlySpan<int> histogram, Span<JxlPrefixSymbol> symbols, JxlBitWriter writer)
    {
        if (histogram.Length <= 1)
        {
            return 0;
        }

        long start = writer.Position;
        JxlPrefixEncoder.Build(histogram, symbols[..histogram.Length], writer);
        long cost = writer.Position - start;
        for (int i = 0; i < histogram.Length; i++)
        {
            cost += (long)histogram[i] * symbols[i].Length;
        }

        return cost;
    }

    private static void WritePrefixTokens(
        ReadOnlySpan<JxlToken> tokens,
        JxlEntropyCodes codes,
        ReadOnlySpan<byte> contextMap,
        JxlBitWriter writer,
        CancellationToken cancellationToken
    )
    {
        while (!tokens.IsEmpty)
        {
            foreach (JxlToken token in TakeSlice(ref tokens, cancellationToken))
            {
                int histogram = contextMap[(int)token.Context];
                uint symbol = EncodeValue(token, codes, histogram, out int count, out uint bits);
                JxlPrefixSymbol code = codes.PrefixSymbols[codes.FirstSymbols[histogram] + (int)symbol];
                writer.WriteBits(code.Bits | ((ulong)bits << code.Length), code.Length + count);
            }
        }
    }

    // ANS codes the last token first and its bits are read in the opposite order, so they are gathered backwards: each
    // word holds 32 of them, the last ones in the first word.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void WriteAnsTokens(
        ReadOnlySpan<JxlToken> tokens,
        JxlEntropyCodes codes,
        ReadOnlySpan<byte> contextMap,
        JxlBitWriter writer,
        CancellationToken cancellationToken
    )
    {
        uint[] words = ArrayPool<uint>.Shared.Rent(1);
        int wordCount = 0;
        ulong pending = 0;
        int pendingBits = 0;
        uint state = AnsState;
        try
        {
            while (!tokens.IsEmpty)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int first = Math.Max(tokens.Length - TokensPerCheck, 0);
                ReadOnlySpan<JxlToken> slice = tokens[first..];
                tokens = tokens[..first];

                // A token gives at most 47 bits, so it ends at most two words.
                words = Grow(words, wordCount, checked(wordCount + (2 * slice.Length)));
                for (int i = slice.Length - 1; i >= 0; i--)
                {
                    int histogram = contextMap[(int)slice[i].Context];
                    uint symbol = EncodeValue(slice[i], codes, histogram, out int count, out uint bits);
                    pending = (pending << count) | bits;
                    pendingBits += count;
                    if (pendingBits >= 32)
                    {
                        pendingBits -= 32;
                        words[wordCount++] = (uint)(pending >> pendingBits);
                    }

                    // ANSCoder::PutSymbol.
                    ref readonly JxlAnsSymbol code = ref codes.AnsSymbols[codes.FirstSymbols[histogram] + (int)symbol];
                    Debug.Assert(code.Frequency > 0, "The codes were built without this token.");
                    if (state >> (32 - JxlAnsEncoder.LogTableSize) >= (uint)code.Frequency)
                    {
                        pending = (pending << 16) | (state & 0xFFFF);
                        pendingBits += 16;
                        state >>= 16;
                        if (pendingBits >= 32)
                        {
                            pendingBits -= 32;
                            words[wordCount++] = (uint)(pending >> pendingBits);
                        }
                    }

                    uint quotient = (uint)((state * code.InverseFrequency) >> JxlAnsEncoder.ReciprocalPrecision);
                    uint remainder = state - (quotient * (uint)code.Frequency);
                    state = (quotient << JxlAnsEncoder.LogTableSize) + codes.AnsSlots[code.Start + (int)remainder];
                }
            }

            writer.WriteBits(state, 32);
            writer.WriteBits(pending & ((1ul << pendingBits) - 1), pendingBits);
            for (int i = wordCount - 1; i >= 0; i--)
            {
                writer.WriteBits(words[i], 32);
            }
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(words);
        }
    }

    private static uint[] Grow(uint[] words, int used, int needed)
    {
        if (needed <= words.Length)
        {
            return words;
        }

        uint[] larger = ArrayPool<uint>.Shared.Rent(Math.Max(needed, (int)Math.Min(2L * words.Length, Array.MaxLength)));
        words.AsSpan(0, used).CopyTo(larger);
        ArrayPool<uint>.Shared.Return(words);
        return larger;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint EncodeValue(JxlToken token, JxlEntropyCodes codes, int histogram, out int count, out uint bits) =>
        token.IsLz77Length
            ? codes.Lz77MinSymbol + JxlUintConfig.Lengths.Encode(token.Value, out count, out bits)
            : codes.UintConfigs[histogram].Encode(token.Value, out count, out bits);

    // ChooseUintConfigs: tries configurations on the clusters' tokens. minLengthSymbol is null without LZ77.
    private readonly struct ConfigSearch(
        IReadOnlyList<JxlTokenBuffer> streams,
        byte[] contextMap,
        bool usePrefixCode,
        uint? minLengthSymbol,
        CancellationToken cancellationToken
    )
    {
        private const int FirstRawSymbol = 16;

        // The configuration of each cluster, whose histogram is counted again under it, and the bits of the highest symbol.
        public JxlUintConfig[] Choose(JxlUintMethod method, List<JxlHistogram> clusters, out int logAlphabetSize)
        {
            var chosen = new JxlUintConfig[clusters.Count];
            Array.Fill(chosen, FixedConfig(method));
            logAlphabetSize = minLengthSymbol is null ? 7 : 8;
            if (method is JxlUintMethod.Fast or JxlUintMethod.Best)
            {
                int[]?[] counts = ChooseCheapest(method == JxlUintMethod.Fast ? FastConfigs : BestConfigs, clusters, chosen);
                logAlphabetSize =
                    minLengthSymbol is null && Array.TrueForAll(counts, count => count is not null)
                        ? TakeCounts(clusters, counts)
                        : Recount(clusters, chosen);
            }

            return chosen;
        }

        // The counts of each cluster under its configuration, null where none of the candidates could be used.
        private int[]?[] ChooseCheapest(JxlUintConfig[] candidates, List<JxlHistogram> clusters, JxlUintConfig[] chosen)
        {
            // Without LZ77 the clusters hold every token's count under the default configuration.
            uint highest = minLengthSymbol is null ? HighestValue(clusters) : HighestValue();
            var best = new int[]?[chosen.Length];
            uint symbolLimit = (uint)(usePrefixCode ? JxlPrefixEncoder.MaxAlphabetSize : JxlAnsEncoder.MaxAlphabetSize);
            symbolLimit = Math.Min(symbolLimit, minLengthSymbol ?? symbolLimit);
            var costs = new float[chosen.Length];
            Array.Fill(costs, float.MaxValue);
            var rawBits = new uint[chosen.Length];
            var refused = new bool[chosen.Length];
            int[] counts = [];
            foreach (JxlUintConfig config in candidates)
            {
                Array.Clear(rawBits);
                Array.Clear(refused);
                int limit = (int)Math.Min(symbolLimit, config.SymbolLimit(highest));
                int stride = (limit + 7) & ~7;
                if (counts.Length < stride * chosen.Length)
                {
                    counts = new int[stride * chosen.Length];
                }

                Array.Clear(counts);
                bool counted = minLengthSymbol is null && config == JxlUintConfig.Default;
                for (int i = 0; counted && i < clusters.Count; i++)
                {
                    ReadOnlySpan<int> held = clusters[i].Counts;
                    held.CopyTo(counts.AsSpan(i * stride, stride));
                    rawBits[i] = RawBits(held);
                }

                foreach (JxlTokenBuffer stream in counted ? [] : streams)
                {
                    ReadOnlySpan<JxlToken> tokens = stream.Tokens;
                    while (!tokens.IsEmpty)
                    {
                        Count(TakeSlice(ref tokens, cancellationToken), config, (uint)limit, stride, counts, rawBits, refused);
                    }
                }

                for (int i = 0; i < chosen.Length; i++)
                {
                    if (refused[i])
                    {
                        continue;
                    }

                    ReadOnlySpan<int> histogram = counts.AsSpan(i * stride, stride);
                    histogram = histogram[..((histogram.LastIndexOfAnyExcept(0) + 8) & ~7)];
                    float cost = JxlAnsEncoder.PopulationCost(histogram);
                    cost += rawBits[i];
                    cost += JxlBitReader.CeilLog2Nonzero((uint)config.SplitExponent + 1);
                    cost += JxlBitReader.CeilLog2Nonzero((uint)(config.SplitExponent - config.MsbInToken) + 1);
                    if (cost < costs[i])
                    {
                        chosen[i] = config;
                        costs[i] = cost;
                        best[i] = histogram.ToArray();
                    }
                }
            }

            return best;
        }

        // The highest value a symbol of the clusters can stand for under the default configuration.
        private static uint HighestValue(List<JxlHistogram> clusters)
        {
            int symbol = 0;
            foreach (JxlHistogram cluster in clusters)
            {
                symbol = Math.Max(symbol, cluster.AlphabetSize - 1);
            }

            return symbol < FirstRawSymbol ? (uint)symbol : uint.MaxValue >> (29 - RawBits(symbol));
        }

        // The raw bits after a symbol of the default configuration, whose first 16 symbols are the values below 16.
        private static int RawBits(int symbol) => symbol < FirstRawSymbol ? 0 : 2 + ((symbol - FirstRawSymbol) >> 2);

        private static uint RawBits(ReadOnlySpan<int> counts)
        {
            uint bits = 0;
            for (int symbol = FirstRawSymbol; symbol < counts.Length; symbol++)
            {
                bits += (uint)(counts[symbol] * RawBits(symbol));
            }

            return bits;
        }

        private static int TakeCounts(List<JxlHistogram> clusters, int[]?[] counts)
        {
            int highest = 15;
            for (int i = 0; i < clusters.Count; i++)
            {
                clusters[i].Replace(counts[i]!);
                highest = Math.Max(highest, clusters[i].AlphabetSize - 1);
            }

            return BitOperations.Log2((uint)highest) + 1;
        }

        private uint HighestValue()
        {
            uint highest = 0;
            foreach (JxlTokenBuffer stream in streams)
            {
                ReadOnlySpan<JxlToken> tokens = stream.Tokens;
                while (!tokens.IsEmpty)
                {
                    foreach (JxlToken token in TakeSlice(ref tokens, cancellationToken))
                    {
                        highest = Math.Max(highest, token.Value);
                    }
                }
            }

            return highest;
        }

        // Match lengths are left out: their symbols do not depend on the configuration. A cluster with a symbol from limit
        // on cannot use it.
        private void Count(
            ReadOnlySpan<JxlToken> tokens,
            JxlUintConfig config,
            uint limit,
            int stride,
            int[] counts,
            uint[] rawBits,
            bool[] refused
        )
        {
            byte[] map = contextMap;
            foreach (JxlToken token in tokens)
            {
                if (token.IsLz77Length)
                {
                    continue;
                }

                int cluster = map[token.Context];
                uint symbol = config.Encode(token.Value, out int count, out _);
                if (symbol >= limit)
                {
                    refused[cluster] = true;
                    continue;
                }

                rawBits[cluster] += (uint)count;
                counts[(cluster * stride) + (int)symbol]++;
            }
        }

        private int Recount(List<JxlHistogram> clusters, JxlUintConfig[] chosen)
        {
            foreach (JxlHistogram cluster in clusters)
            {
                cluster.Clear();
            }

            uint highest = 15;
            foreach (JxlTokenBuffer stream in streams)
            {
                ReadOnlySpan<JxlToken> tokens = stream.Tokens;
                while (!tokens.IsEmpty)
                {
                    foreach (JxlToken token in TakeSlice(ref tokens, cancellationToken))
                    {
                        int cluster = contextMap[token.Context];
                        uint symbol = token.IsLz77Length
                            ? minLengthSymbol.GetValueOrDefault() + JxlUintConfig.Lengths.Encode(token.Value, out _, out _)
                            : chosen[cluster].Encode(token.Value, out _, out _);
                        clusters[cluster].Add(symbol);
                        highest = Math.Max(highest, symbol);
                    }
                }
            }

            return BitOperations.Log2(highest) + 1;
        }
    }
}
