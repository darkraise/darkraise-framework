using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

namespace Darkraise.Imaging.Metadata.Jxl;

// Writes a JPEG XL codestream's headers with another ICC profile: every bit before the colour encoding and from its
// end to the ICC stream is copied, the colour encoding becomes want_icc with the source's colour space (the frames'
// channel count depends on it), and the ICC stream is encoded with one prefix code per used context, no LZ77
// (ISO/IEC 18181-1 §C, §E.4). The result ends at a byte boundary, where the source's first frame is to follow.
internal static class JxlHeaderWriter
{
    private const int PrefixMaxBits = 15;
    private const int CodeLengthMaxBits = 5;
    private const int MaxSimpleContextMapClusters = 8;

    private static readonly JxlU32 Val0 = JxlU32.Val(0);
    private static readonly JxlU32 Val1 = JxlU32.Val(1);

    private static readonly byte[] CodeLengthCodeOrder = [1, 2, 3, 4, 0, 5, 17, 6, 16, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    // The static code of code-length code lengths 0..5 (Brotli §3.5): its bits, written least significant first.
    private static readonly (uint Bits, int Length)[] CodeLengthCodeLengthCode =
    [
        (0, 2),
        (7, 4),
        (3, 3),
        (2, 2),
        (1, 2),
        (15, 4),
    ];

    // The new codestream prefix up to the first frame: append the source's bytes from info.FirstFrameOffset on.
    public static byte[] Replace(ReadOnlySpan<byte> codestream, JxlHeaderInfo info, byte[] icc)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(icc);
        if (icc.Length == 0)
        {
            throw new ArgumentException("A JPEG XL ICC stream cannot hold an empty profile.", nameof(icc));
        }

        if (info.FirstFrameOffset > codestream.Length)
        {
            throw new ArgumentException("The header info does not describe this codestream.", nameof(info));
        }

        var prefix = new ReadOnlyMemory<byte>(codestream[..(int)info.FirstFrameOffset].ToArray());
        var layout = JxlHeader.ReadLayout(prefix);
        if (layout.ImageMetadata != info.ImageMetadataBitRange)
        {
            throw new ArgumentException("The header info does not describe this codestream.", nameof(info));
        }

        var writer = new JxlBitWriter();
        if (layout.MetadataAllDefault)
        {
            CopyBits(writer, prefix, 0, layout.ImageMetadata.Start);
            WriteDefaultMetadata(writer);
            CopyBits(writer, prefix, layout.ImageMetadata.End, layout.IccStreamStart);
        }
        else
        {
            CopyBits(writer, prefix, 0, layout.ColorEncoding.Start);
            WriteIccColorEncoding(writer, ColorSpace(prefix, layout.ColorEncoding));
            CopyBits(writer, prefix, layout.ColorEncoding.End, layout.IccStreamStart);
        }

        WriteIccStream(writer, JxlIccPredictor.Predict(icc));
        writer.ZeroPadToByte();
        return writer.Written.ToArray();
    }

    // Bits [start, end) of the source, in order.
    private static void CopyBits(JxlBitWriter writer, ReadOnlyMemory<byte> source, long start, long end)
    {
        var reader = new JxlBitReader(source);
        reader.Skip(checked((int)start));
        for (long remaining = end - start; remaining > 0; )
        {
            int count = (int)Math.Min(remaining, 32);
            writer.WriteBits(reader.ReadBits(count), count);
            remaining -= count;
        }
    }

    // An all_default ImageMetadata spelled out: 8-bit integer samples, no extra channels, XYB, and no tone mapping or
    // extensions; only the colour encoding differs from the default.
    private static void WriteDefaultMetadata(JxlBitWriter writer)
    {
        writer.WriteBool(false); // all_default
        writer.WriteBool(false); // extra_fields
        writer.WriteBool(false); // floating_point_sample
        writer.WriteU32(8, JxlU32.Val(8), JxlU32.Val(10), JxlU32.Val(12), JxlU32.BitsOffset(6, 1));
        writer.WriteBool(true); // modular_16_bit_buffer_sufficient
        writer.WriteU32(0, Val0, Val1, JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(12, 1));
        writer.WriteBool(true); // xyb_encoded
        WriteIccColorEncoding(writer, 0);
        writer.WriteU64(0); // extensions
    }

    private static void WriteIccColorEncoding(JxlBitWriter writer, uint colorSpace)
    {
        writer.WriteBool(false); // all_default
        writer.WriteBool(true); // want_icc
        writer.WriteU32(colorSpace, Val0, Val1, JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(6, 18));
    }

    // The colour space of a colour encoding: RGB when it is all_default, else the enum after all_default and want_icc.
    private static uint ColorSpace(ReadOnlyMemory<byte> prefix, JxlBitRange colorEncoding)
    {
        if (colorEncoding.End - colorEncoding.Start == 1)
        {
            return 0;
        }

        var reader = new JxlBitReader(prefix);
        reader.Skip(checked((int)colorEncoding.Start + 2));
        return reader.ReadU32(Val0, Val1, JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(6, 18));
    }

    private static void WriteIccStream(JxlBitWriter writer, byte[] encoded)
    {
        writer.WriteU64((ulong)encoded.Length);

        var contexts = new int[encoded.Length];
        var counts = new int[JxlIccPredictor.Contexts][];
        for (int i = 0; i < encoded.Length; i++)
        {
            byte b1 = i > 0 ? encoded[i - 1] : (byte)0;
            byte b2 = i > 1 ? encoded[i - 2] : (byte)0;
            int context = JxlIccPredictor.Context(i, b1, b2);
            contexts[i] = context;
            counts[context] ??= new int[256];
            counts[context][encoded[i]]++;
        }

        // Trivial clustering: each used context is its own cluster, in context order; unused contexts share the first.
        var contextMap = new int[JxlIccPredictor.Contexts];
        var histograms = new List<int[]>();
        for (int context = 0; context < counts.Length; context++)
        {
            if (counts[context] is { } histogram)
            {
                contextMap[context] = histograms.Count;
                histograms.Add(histogram);
            }
        }

        writer.WriteBool(false); // LZ77
        WriteContextMap(writer, contextMap, histograms.Count);
        var codes = WritePrefixCodes(writer, histograms);
        for (int i = 0; i < encoded.Length; i++)
        {
            codes[contextMap[contexts[i]]].Write(writer, encoded[i]);
        }
    }

    private static void WriteContextMap(JxlBitWriter writer, int[] map, int clusters)
    {
        if (clusters <= MaxSimpleContextMapClusters)
        {
            int bits = clusters == 1 ? 0 : JxlBitReader.CeilLog2Nonzero((uint)clusters);
            writer.WriteBool(true); // is_simple
            writer.WriteBits((uint)bits, 2);
            foreach (int cluster in map)
            {
                writer.WriteBits((uint)cluster, bits);
            }

            return;
        }

        writer.WriteBool(false); // is_simple
        writer.WriteBool(false); // use_mtf
        writer.WriteBool(false); // LZ77
        var histogram = new int[clusters];
        foreach (int cluster in map)
        {
            histogram[cluster]++;
        }

        var code = WritePrefixCodes(writer, [histogram])[0];
        foreach (int cluster in map)
        {
            code.Write(writer, cluster);
        }
    }

    // use_prefix_code, every histogram's hybrid-uint config (a split exponent of 15, so every byte is its own token),
    // the alphabet sizes, then the codes.
    private static PrefixCode[] WritePrefixCodes(JxlBitWriter writer, List<int[]> histograms)
    {
        writer.WriteBool(true);
        var codes = histograms.Select(PrefixCode.Build).ToArray();
        foreach (var _ in codes)
        {
            writer.WriteBits(PrefixMaxBits, JxlBitReader.CeilLog2Nonzero(PrefixMaxBits + 1));
        }

        foreach (var code in codes)
        {
            WriteVarLenUint16(writer, code.AlphabetSize - 1);
        }

        foreach (var code in codes)
        {
            code.WriteCode(writer);
        }

        return codes;
    }

    private static void WriteVarLenUint16(JxlBitWriter writer, int value)
    {
        if (value == 0)
        {
            writer.WriteBool(false);
            return;
        }

        writer.WriteBool(true);
        int bits = 31 - int.LeadingZeroCount(value);
        writer.WriteBits((uint)bits, 4);
        writer.WriteBits((uint)(value - (1 << bits)), bits);
    }

    // Code lengths of a Huffman code over the nonzero counts, at most maxBits long: Brotli's approach of raising the
    // smallest counts until the tree is shallow enough.
    private static byte[] HuffmanLengths(int[] counts, int maxBits)
    {
        var lengths = new byte[counts.Length];
        for (long floor = 1; ; floor *= 2)
        {
            var weights = new List<long>();
            var parents = new List<int>();
            var leaves = new List<(int Symbol, int Node)>();
            var queue = new PriorityQueue<int, (long Weight, int Node)>();
            for (int symbol = 0; symbol < counts.Length; symbol++)
            {
                if (counts[symbol] > 0)
                {
                    int node = weights.Count;
                    weights.Add(Math.Max(counts[symbol], floor));
                    parents.Add(-1);
                    leaves.Add((symbol, node));
                    queue.Enqueue(node, (weights[node], node));
                }
            }

            while (queue.Count > 1)
            {
                int a = queue.Dequeue();
                int b = queue.Dequeue();
                int node = weights.Count;
                weights.Add(weights[a] + weights[b]);
                parents.Add(-1);
                parents[a] = node;
                parents[b] = node;
                queue.Enqueue(node, (weights[node], node));
            }

            int deepest = 0;
            foreach (var (symbol, node) in leaves)
            {
                int depth = 0;
                for (int n = node; parents[n] >= 0; n = parents[n])
                {
                    depth++;
                }

                lengths[symbol] = (byte)Math.Min(depth, byte.MaxValue);
                deepest = Math.Max(deepest, depth);
            }

            if (deepest <= maxBits)
            {
                return lengths;
            }
        }
    }

    // One histogram's prefix code. The alphabet ends at the last used symbol; a code of one used symbol costs no bits.
    private sealed class PrefixCode
    {
        private readonly byte[] _lengths;
        private readonly uint[] _codes;
        private readonly int _used;

        private PrefixCode(byte[] lengths, int used)
        {
            _lengths = lengths;
            _used = used;
            _codes = used > 1 ? CanonicalCodes(lengths) : [];
        }

        public int AlphabetSize => _lengths.Length;

        public static PrefixCode Build(int[] counts) =>
            Create(counts[..(Array.FindLastIndex(counts, c => c > 0) + 1)], PrefixMaxBits);

        // A lone used symbol gets length 1, which the reader turns into a code of no bits.
        private static PrefixCode Create(int[] counts, int maxBits)
        {
            int used = counts.Count(c => c > 0);
            byte[] lengths = used > 1 ? HuffmanLengths(counts, maxBits) : new byte[counts.Length];
            if (used == 1)
            {
                lengths[Array.FindIndex(counts, c => c > 0)] = 1;
            }

            return new PrefixCode(lengths, used);
        }

        public void WriteCode(JxlBitWriter writer)
        {
            if (AlphabetSize == 1)
            {
                return;
            }

            if (_used == 1)
            {
                writer.WriteBits(1, 2); // simple
                writer.WriteBits(0, 2); // one symbol
                writer.WriteBits((uint)(AlphabetSize - 1), JxlBitReader.CeilLog2Nonzero((uint)AlphabetSize));
                return;
            }

            // A complex code with no skipped code-length codes and no run-length codes: each symbol's length is
            // written through a code over the lengths 0 to 15.
            var lengthCounts = new int[16];
            foreach (byte length in _lengths)
            {
                lengthCounts[length]++;
            }

            var lengthCode = Create(lengthCounts, CodeLengthMaxBits);
            writer.WriteBits(0, 2);
            int space = 32;
            for (int i = 0; i < CodeLengthCodeOrder.Length && space > 0; i++)
            {
                int symbol = CodeLengthCodeOrder[i];
                byte length = symbol < lengthCode._lengths.Length ? lengthCode._lengths[symbol] : (byte)0;
                var (bits, count) = CodeLengthCodeLengthCode[length];
                writer.WriteBits(bits, count);
                if (length != 0 && lengthCode._used > 1)
                {
                    space -= 32 >> length;
                }
            }

            foreach (byte length in _lengths)
            {
                lengthCode.Write(writer, length);
            }
        }

        public void Write(JxlBitWriter writer, int symbol)
        {
            if (_used > 1)
            {
                writer.WriteBits(_codes[symbol], _lengths[symbol]);
            }
        }

        // Canonical codes, shorter first and by symbol within one length; each is stored bit-reversed because the
        // reader takes a code's most significant bit first from a least-significant-first stream.
        private static uint[] CanonicalCodes(byte[] lengths)
        {
            var counts = new int[PrefixMaxBits + 1];
            foreach (byte length in lengths)
            {
                counts[length]++;
            }

            counts[0] = 0;
            var next = new uint[PrefixMaxBits + 2];
            uint code = 0;
            for (int length = 1; length <= PrefixMaxBits; length++)
            {
                code = (code + (uint)counts[length - 1]) << 1;
                next[length] = code;
            }

            var codes = new uint[lengths.Length];
            for (int symbol = 0; symbol < lengths.Length; symbol++)
            {
                int length = lengths[symbol];
                if (length != 0)
                {
                    codes[symbol] = Reverse(next[length]++, length);
                }
            }

            return codes;
        }

        private static uint Reverse(uint value, int length)
        {
            uint reversed = 0;
            for (int i = 0; i < length; i++)
            {
                reversed = (reversed << 1) | ((value >> i) & 1);
            }

            return reversed;
        }
    }
}
