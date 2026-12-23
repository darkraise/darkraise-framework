using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Metadata;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// Streams built here with a bit writer, canonical prefix codes and an rANS encoder (ISO/IEC 18181-1 C.2 run in
// reverse); the end-to-end check against libjxl is the ICC stream comparison with djxl.
public sealed class JxlEntropyTests
{
    private const uint Signature = 0x13_0000;

    public static TheoryData<string> Cases =>
        new()
        {
            "simple-prefix",
            "complex-prefix",
            "ans-flat",
            "ans-explicit",
            "lz77",
            "lz77-before-start",
            "lz77-at-start",
            "clustered",
            "hybrid",
        };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decodes_hand_built_streams(string name)
    {
        var stream = Build(name);

        var reader = new JxlBitReader(stream.Bytes);
        var decoder = JxlEntropyDecoder.Read(reader, stream.Contexts, MetadataLimits.Default.MaxBlockBytes);
        var values = stream.Reads.Select(r => decoder.ReadHybridUint(r.Context)).ToArray();
        decoder.CheckFinalState();

        Assert.Equal(stream.Reads.Select(r => r.Value), values);
    }

    // One cluster with a prefix code of the given size: the code is charged before it is read, and libjxl's 32,768 is
    // the most a prefix code may have (dec_ans.cc's max_alphabet_size).
    [Theory]
    [InlineData(32_768, true)]
    [InlineData(32_769, false)]
    public void Prefix_codes_are_charged_before_they_are_read(int symbols, bool accepted)
    {
        var writer = new JxlBitWriter();
        writer.WriteBool(false);
        writer.WriteBool(true);
        writer.WriteBits(15, 4);
        int value = symbols - 1;
        int bits = 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)value);
        writer.WriteBool(true);
        writer.WriteBits((uint)bits, 4);
        writer.WriteBits((uint)(value - (1 << bits)), bits);
        writer.ZeroPadToByte();
        long charged = 0;

        var error = Record.Exception(() =>
            JxlEntropyCode.Read(new JxlBitReader(writer.Written.ToArray()), 1, long.MaxValue, charge: bytes => charged += bytes)
        );

        Assert.IsAssignableFrom<MalformedFileException>(error);
        if (accepted)
        {
            Assert.True(charged >= symbols * 5L, $"{charged} bytes charged");
        }
        else
        {
            Assert.Contains("more than 32,768", error!.Message);
            Assert.True(charged < 32_768L * 5, $"{charged} bytes charged");
        }
    }

    [Theory]
    [InlineData("truncated", "ends at bit")]
    [InlineData("ans-state", "ANS state")]
    public void Malformed_streams_throw(string fault, string reason)
    {
        var stream =
            fault == "truncated"
                ? Build("complex-prefix") with
                {
                    Bytes = Build("complex-prefix").Bytes[..^4],
                }
                : Build("ans-explicit");
        if (fault == "ans-state")
        {
            // The 32-bit initial state follows the histograms; zero it.
            var bytes = stream.Bytes.ToArray();
            for (int bit = stream.StateBit; bit < stream.StateBit + 32; bit++)
            {
                bytes[bit >> 3] &= (byte)~(1 << (bit & 7));
            }

            stream = stream with { Bytes = bytes };
        }

        var error = Assert.Throws<MalformedFileException>(() =>
        {
            var decoder = JxlEntropyDecoder.Read(
                new JxlBitReader(stream.Bytes),
                stream.Contexts,
                MetadataLimits.Default.MaxBlockBytes
            );
            foreach (var read in stream.Reads)
            {
                decoder.ReadHybridUint(read.Context);
            }

            decoder.CheckFinalState();
        });

        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    private static Built Build(string name)
    {
        var w = new BitWriter();
        switch (name)
        {
            case "simple-prefix":
            {
                // One context, a simple prefix code of four symbols with lengths 1, 2, 3, 3.
                w.Write(0, 1); // no LZ77
                w.Write(1, 1); // prefix codes
                WriteConfig(w, 15, 4, 0, 0);
                WriteVarLenUint16(w, 9); // alphabet of 10
                w.Write(1, 2); // simple code
                w.Write(3, 2); // four symbols
                foreach (int s in new[] { 7, 2, 9, 4 })
                {
                    w.Write((uint)s, 4);
                }

                w.Write(1, 1); // lengths 1, 2, 3, 3
                var lengths = new byte[10];
                (lengths[7], lengths[2], lengths[4], lengths[9]) = (1, 2, 3, 3);
                uint[] symbols = [7, 2, 9, 4, 4, 7, 7, 9, 2];
                var tokens = symbols.Select(s => new Token(0, s, 0, 0)).ToList();
                WritePrefixData(w, tokens, [lengths]);
                return new Built(w.ToArray(), 1, [.. symbols.Select(s => new Read(0, s))], -1);
            }

            case "complex-prefix":
            {
                // One context, a complex prefix code over 20 symbols: lengths 4 and 5 coded by a two-code code.
                w.Write(0, 1);
                w.Write(1, 1);
                WriteConfig(w, 15, 15, 0, 0); // every token below 2^15 is its own value
                WriteVarLenUint16(w, 19);
                w.Write(0, 2); // complex, no skipped code-length codes
                // Code-length code lengths in the order 1, 2, 3, 4, 0, 5: codes 4 and 5 get length 1.
                foreach (int v in new[] { 0, 0, 0, 1, 0, 1 })
                {
                    WriteCodeLengthCodeLength(w, v);
                }

                var lengths = new byte[20];
                for (int s = 0; s < 20; s++)
                {
                    lengths[s] = (byte)(s % 2 == 1 && s < 16 ? 5 : 4);
                    w.Write(lengths[s] == 4 ? 0u : 1u, 1); // code 4 is '0', code 5 is '1'
                }

                uint[] symbols = [0, 19, 3, 3, 12, 15, 1, 18, 7, 0, 11];
                WritePrefixData(w, [.. symbols.Select(s => new Token(0, s, 0, 0))], [lengths]);
                return new Built(w.ToArray(), 1, [.. symbols.Select(s => new Read(0, s))], -1);
            }

            case "ans-flat":
            case "ans-explicit":
            {
                w.Write(0, 1);
                w.Write(0, 1); // ANS
                w.Write(0, 2); // log alphabet size 5
                WriteConfig(w, 5, 4, 0, 0);
                int[] counts;
                if (name == "ans-flat")
                {
                    w.Write(0, 1); // not simple
                    w.Write(1, 1); // flat
                    WriteVarLenUint8(w, 4); // five symbols
                    counts = [820, 819, 819, 819, 819];
                }
                else
                {
                    counts = [2000, 1000, 600, 300, 150, 46];
                    WriteExplicitHistogram(w, counts);
                }

                uint[] symbols = name == "ans-flat" ? [0, 4, 4, 1, 3, 2, 0, 1, 4] : [0, 0, 1, 5, 2, 0, 3, 4, 1, 0, 0, 2, 5];
                int stateBit = w.Count;
                WriteAnsData(w, [.. symbols.Select(s => new Token(0, s, 0, 0))], [counts], 5);
                return new Built(w.ToArray(), 1, [.. symbols.Select(s => new Read(0, s))], stateBit);
            }

            // An LZ77 distance reaching before the first value is clamped to the values decoded, as libjxl does, so a
            // copy with none decoded gives zeros.
            case "lz77":
            case "lz77-before-start":
            case "lz77-at-start":
            {
                w.Write(1, 1); // LZ77
                w.Write(0, 2); // min symbol 224
                w.Write(0, 2); // min length 3
                WriteConfig(w, 8, 4, 0, 0); // length config
                w.Write(1, 1); // simple context map
                w.Write(1, 2); // one bit per entry
                w.Write(0, 1); // context 0 -> cluster 0
                w.Write(1, 1); // the distance context -> cluster 1
                w.Write(1, 1); // prefix codes
                WriteConfig(w, 15, 4, 0, 0);
                WriteConfig(w, 15, 4, 0, 0);
                WriteVarLenUint16(w, 242); // cluster 0: tokens 5, 6, 224, 242
                WriteVarLenUint16(w, 17); // cluster 1: tokens 0, 17
                w.Write(1, 2);
                w.Write(3, 2);
                foreach (int s in new[] { 5, 6, 224, 242 })
                {
                    w.Write((uint)s, 8);
                }

                w.Write(0, 1); // all length 2
                w.Write(1, 2);
                w.Write(1, 2); // two symbols
                w.Write(0, 5);
                w.Write(17, 5);
                var lengths0 = new byte[243];
                (lengths0[5], lengths0[6], lengths0[224], lengths0[242]) = (2, 2, 2, 2);
                var lengths1 = new byte[18];
                (lengths1[0], lengths1[17]) = (1, 1);

                var tokens = new List<Token>();
                var expected = new List<uint>();
                int literals = name switch
                {
                    "lz77" => 40,
                    "lz77-before-start" => 3,
                    _ => 0,
                };
                for (int i = 0; i < literals; i++)
                {
                    uint v = i % 3 == 1 ? 6u : 5u;
                    tokens.Add(new Token(0, v, 0, 0));
                    expected.Add(v);
                }

                if (name == "lz77")
                {
                    // Length 3 (token 224) at distance 1 (distance token 0).
                    tokens.Add(new Token(0, 224, 0, 0));
                    tokens.Add(new Token(1, 0, 0, 0));
                    Copy(expected, 3, 1);
                }

                // Length 70 (length value 67: token 224 + 18, 6 extra bits 3) at distance 40 (value 39: token 17,
                // 5 extra bits 7).
                tokens.Add(new Token(0, 242, 3, 6));
                tokens.Add(new Token(1, 17, 7, 5));
                Copy(expected, 70, 40);
                WritePrefixData(w, tokens, [lengths0, lengths1]);
                return new Built(w.ToArray(), 1, [.. expected.Select(v => new Read(0, v))], -1);
            }

            case "clustered":
            {
                // Three contexts, clustered to two: [0, 1, 0]; ANS with a two-symbol and a one-symbol histogram.
                w.Write(0, 1);
                w.Write(1, 1);
                w.Write(1, 2);
                foreach (uint cluster in new uint[] { 0, 1, 0 })
                {
                    w.Write(cluster, 1);
                }

                w.Write(0, 1); // ANS
                w.Write(0, 2);
                WriteConfig(w, 5, 4, 0, 0);
                WriteConfig(w, 5, 4, 0, 0);
                w.Write(1, 1); // simple histogram
                w.Write(1, 1); // two symbols
                WriteVarLenUint8(w, 1);
                WriteVarLenUint8(w, 3);
                w.Write(1000, 12);
                w.Write(1, 1);
                w.Write(0, 1); // one symbol
                WriteVarLenUint8(w, 2);
                int[] counts0 = [0, 1000, 0, 3096];
                int[] counts1 = [0, 0, 4096];
                (int Context, uint Value)[] reads = [(0, 1), (1, 2), (2, 3), (0, 3), (1, 2), (2, 1), (2, 3), (0, 1)];
                int[] clusterOf = [0, 1, 0];
                int stateBit = w.Count;
                WriteAnsData(w, [.. reads.Select(r => new Token(clusterOf[r.Context], r.Value, 0, 0))], [counts0, counts1], 5);
                return new Built(w.ToArray(), 3, [.. reads.Select(r => new Read(r.Context, r.Value))], stateBit);
            }

            default:
            {
                // Split exponent 4, one most and one least significant bit in the token.
                w.Write(0, 1);
                w.Write(1, 1);
                WriteConfig(w, 15, 4, 1, 1);
                WriteVarLenUint16(w, 78);
                uint[] values = [0, 15, 16, 1_000_000, 16, 0];
                var tokens = values.Select(v => Hybrid(4, 1, 1, v)).ToList();
                uint[] distinct = [.. tokens.Select(t => t.Symbol).Distinct().Order()];
                Assert.Equal([0u, 15u, 16u, 78u], distinct);
                w.Write(1, 2);
                w.Write(3, 2);
                foreach (uint s in distinct)
                {
                    w.Write(s, 7);
                }

                w.Write(0, 1);
                var lengths = new byte[79];
                foreach (uint s in distinct)
                {
                    lengths[s] = 2;
                }

                WritePrefixData(w, tokens, [lengths]);
                return new Built(w.ToArray(), 1, [.. values.Select(v => new Read(0, v))], -1);
            }
        }
    }

    private static void Copy(List<uint> values, int length, int distance)
    {
        int from = values.Count - Math.Min(distance, values.Count);
        for (int i = 0; i < length; i++)
        {
            values.Add(from + i < values.Count ? values[from + i] : 0);
        }
    }

    private static Token Hybrid(int split, int msb, int lsb, uint value)
    {
        uint splitToken = 1u << split;
        if (value < splitToken)
        {
            return new Token(0, value, 0, 0);
        }

        int n = 31 - System.Numerics.BitOperations.LeadingZeroCount(value);
        uint m = value - (1u << n);
        uint token = splitToken + ((uint)(n - split) << (msb + lsb)) + ((m >> (n - msb)) << lsb) + (m & ((1u << lsb) - 1));
        int bits = n - msb - lsb;
        return new Token(0, token, (value >> lsb) & ((1u << bits) - 1), bits);
    }

    private static void WriteConfig(BitWriter w, int logAlphaSize, int split, int msb, int lsb)
    {
        w.Write((uint)split, JxlBitReader.CeilLog2Nonzero((uint)logAlphaSize + 1));
        if (split != logAlphaSize)
        {
            w.Write((uint)msb, JxlBitReader.CeilLog2Nonzero((uint)split + 1));
            w.Write((uint)lsb, JxlBitReader.CeilLog2Nonzero((uint)(split - msb + 1)));
        }
    }

    private static void WriteVarLenUint8(BitWriter w, int value) => WriteVarLen(w, value, 3);

    private static void WriteVarLenUint16(BitWriter w, int value) => WriteVarLen(w, value, 4);

    private static void WriteVarLen(BitWriter w, int value, int lengthBits)
    {
        if (value == 0)
        {
            w.Write(0, 1);
            return;
        }

        int n = 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)value);
        w.Write(1, 1);
        w.Write((uint)n, lengthBits);
        w.Write((uint)(value - (1 << n)), n);
    }

    // The static code of code-length code lengths (Brotli): value -> (bits, length).
    private static void WriteCodeLengthCodeLength(BitWriter w, int value)
    {
        (uint bits, int length) = value switch
        {
            0 => (0u, 2),
            1 => (7u, 4),
            2 => (3u, 3),
            3 => (2u, 2),
            4 => (1u, 2),
            _ => (15u, 4),
        };
        w.Write(bits, length);
    }

    // An explicit ANS histogram at full precision (shift 13): every count exact, the largest derived.
    private static void WriteExplicitHistogram(BitWriter w, int[] counts)
    {
        w.Write(0, 1);
        w.Write(0, 1);
        w.Write(7, 3); // shift + 1 = 14: three 1 bits for its log, then the low bits 6
        w.Write(6, 3);
        WriteVarLenUint8(w, counts.Length - 3);
        int[] codes = [.. counts.Select(c => c == 0 ? 0 : 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)c))];
        int omit = Array.IndexOf(codes, codes.Max());
        foreach (int code in codes)
        {
            (uint bits, int length) = code switch
            {
                10 => (0u, 3),
                7 => (2u, 3),
                6 => (4u, 3),
                8 => (5u, 3),
                9 => (6u, 3),
                3 => (3u, 4),
                5 => (7u, 4),
                4 => (9u, 4),
                1 => (11u, 4),
                2 => (15u, 4),
                0 => (17u, 5),
                11 => (33u, 6),
                _ => (1u, 7),
            };
            w.Write(bits, length);
        }

        for (int i = 0; i < counts.Length; i++)
        {
            if (i != omit && codes[i] >= 2)
            {
                w.Write((uint)(counts[i] - (1 << (codes[i] - 1))), codes[i] - 1);
            }
        }
    }

    private static void WritePrefixData(BitWriter w, IReadOnlyList<Token> tokens, byte[][] lengths)
    {
        var codes = lengths.Select(Canonical).ToArray();
        foreach (var token in tokens)
        {
            var (code, length) = codes[token.Histogram][token.Symbol];
            for (int i = length - 1; i >= 0; i--)
            {
                w.Write((code >> i) & 1, 1);
            }

            w.Write(token.Extra, token.ExtraBits);
        }
    }

    private static (uint Code, int Length)[] Canonical(byte[] lengths)
    {
        var count = new int[16];
        foreach (byte l in lengths)
        {
            count[l]++;
        }

        count[0] = 0;
        var next = new uint[16];
        uint code = 0;
        for (int bits = 1; bits < 16; bits++)
        {
            code = (code + (uint)count[bits - 1]) << 1;
            next[bits] = code;
        }

        var result = new (uint, int)[lengths.Length];
        for (int s = 0; s < lengths.Length; s++)
        {
            if (lengths[s] != 0)
            {
                result[s] = (next[lengths[s]]++, lengths[s]);
            }
        }

        return result;
    }

    private static void WriteAnsData(BitWriter w, IReadOnlyList<Token> tokens, int[][] counts, int logAlphaSize)
    {
        var slots = counts.Select(c => Slots(c, logAlphaSize)).ToArray();
        var chunks = new uint?[tokens.Count];
        uint x = Signature;
        for (int i = tokens.Count - 1; i >= 0; i--)
        {
            var token = tokens[i];
            uint f = (uint)counts[token.Histogram][token.Symbol];
            if (x >= (ulong)f << 20)
            {
                chunks[i] = x & 0xFFFF;
                x >>= 16;
            }

            x = ((x / f) << 12) + (uint)slots[token.Histogram][token.Symbol][x % f];
        }

        w.Write(x, 32);
        for (int i = 0; i < tokens.Count; i++)
        {
            if (chunks[i] is { } chunk)
            {
                w.Write(chunk, 16);
            }

            w.Write(tokens[i].Extra, tokens[i].ExtraBits);
        }
    }

    // For each symbol, the table position of each of its offsets, from the alias table of ISO/IEC 18181-1 C.2.4.
    private static int[][] Slots(int[] counts, int logAlphaSize)
    {
        int tableSize = 1 << logAlphaSize;
        int entrySize = 4096 >> logAlphaSize;
        var cutoffs = new int[tableSize];
        var right = new int[tableSize];
        var rightOffset = new int[tableSize];
        int single = Array.IndexOf(counts, 4096);
        var under = new Stack<int>();
        var over = new Stack<int>();
        for (int i = 0; i < tableSize; i++)
        {
            cutoffs[i] = i < counts.Length ? counts[i] : 0;
            if (cutoffs[i] > entrySize)
            {
                over.Push(i);
            }
            else if (cutoffs[i] < entrySize)
            {
                under.Push(i);
            }
        }

        while (single < 0 && over.TryPop(out int o))
        {
            int u = under.Pop();
            cutoffs[o] -= entrySize - cutoffs[u];
            right[u] = o;
            rightOffset[u] = cutoffs[o];
            if (cutoffs[o] < entrySize)
            {
                under.Push(o);
            }
            else if (cutoffs[o] > entrySize)
            {
                over.Push(o);
            }
        }

        var slots = counts.Select(c => new int[c]).ToArray();
        for (int r = 0; r < 4096; r++)
        {
            int bucket = r / entrySize;
            int pos = r % entrySize;
            int symbol;
            int offset;
            if (single >= 0)
            {
                (symbol, offset) = (single, r);
            }
            else if (cutoffs[bucket] == entrySize || pos < cutoffs[bucket])
            {
                (symbol, offset) = (bucket, pos);
            }
            else
            {
                (symbol, offset) = (right[bucket], rightOffset[bucket] + pos - cutoffs[bucket]);
            }

            slots[symbol][offset] = r;
        }

        return slots;
    }

    private sealed record Built(byte[] Bytes, int Contexts, Read[] Reads, int StateBit);

    private readonly record struct Read(int Context, uint Value);

    private readonly record struct Token(int Histogram, uint Symbol, uint Extra, int ExtraBits);

    private sealed class BitWriter
    {
        private readonly List<byte> _bytes = [];
        private ulong _accumulator;
        private int _bits;

        public int Count => (_bytes.Count * 8) + _bits;

        public void Write(uint value, int count)
        {
            if (count == 0)
            {
                return;
            }

            _accumulator |= ((ulong)value & ((1UL << count) - 1)) << _bits;
            _bits += count;
            while (_bits >= 8)
            {
                _bytes.Add((byte)_accumulator);
                _accumulator >>= 8;
                _bits -= 8;
            }
        }

        public byte[] ToArray()
        {
            var bytes = new List<byte>(_bytes);
            if (_bits > 0)
            {
                bytes.Add((byte)_accumulator);
            }

            return [.. bytes];
        }
    }
}
