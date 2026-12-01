using System.Buffers;
using System.Numerics;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.IO.Bits;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

/// <summary>Builds JPEG streams segment by segment for the decoder's unit tests.</summary>
internal sealed class JpegStreamBuilder
{
    private readonly List<byte> _bytes = [];

    /// <summary>The offset of the last segment's <c>FF</c>.</summary>
    public int LastOffset { get; private set; }

    /// <summary>The number of bytes written so far.</summary>
    public int Length => _bytes.Count;

    public JpegStreamBuilder Soi() => Marker(0xD8);

    public JpegStreamBuilder Eoi() => Marker(0xD9);

    /// <summary>One table, its 64 values in zigzag order (all 1 when null); precision 1 writes 16-bit values.</summary>
    public JpegStreamBuilder Dqt(int table, int precision = 0, IReadOnlyList<int>? zigzag = null)
    {
        var payload = new List<byte> { (byte)((precision << 4) | table) };
        for (int i = 0; i < 64; i++)
        {
            int value = zigzag?[i] ?? 1;
            if (precision != 0)
                payload.Add((byte)(value >> 8));
            payload.Add((byte)value);
        }
        return Segment(0xDB, payload);
    }

    public JpegStreamBuilder Sof(
        int marker,
        int precision,
        int width,
        int height,
        params (int Id, int H, int V, int Q)[] components
    )
    {
        var payload = new List<byte>
        {
            (byte)precision,
            (byte)(height >> 8),
            (byte)height,
            (byte)(width >> 8),
            (byte)width,
            (byte)components.Length,
        };
        foreach (var (id, h, v, q) in components)
            payload.AddRange([(byte)id, (byte)((h << 4) | v), (byte)q]);
        return Segment(marker, payload);
    }

    /// <summary>One table: <paramref name="tableClass"/> 0 for DC and 1 for AC, <paramref name="counts"/> the 16 code counts.</summary>
    public JpegStreamBuilder Dht(int tableClass, int index, IReadOnlyList<int> counts, IReadOnlyList<byte> values) =>
        Segment(0xC4, [(byte)((tableClass << 4) | index), .. counts.Select(c => (byte)c), .. values]);

    /// <summary>A table with one 1-bit code for symbol 0.</summary>
    public JpegStreamBuilder Dht(int tableClass, int index) => Dht(tableClass, index, [1, .. new int[15]], [0]);

    public JpegStreamBuilder Dac(params (int Class, int Index, int Value)[] entries) =>
        Segment(0xCC, [.. entries.SelectMany(e => new[] { (byte)((e.Class << 4) | e.Index), (byte)e.Value })]);

    public JpegStreamBuilder Dri(int interval) => Segment(0xDD, [(byte)(interval >> 8), (byte)interval]);

    public JpegStreamBuilder Sos((int Id, int Dc, int Ac)[] components, int ss = 0, int se = 63, int ah = 0, int al = 0) =>
        Segment(
            0xDA,
            [
                (byte)components.Length,
                .. components.SelectMany(c => new[] { (byte)c.Id, (byte)((c.Dc << 4) | c.Ac) }),
                (byte)ss,
                (byte)se,
                (byte)((ah << 4) | al),
            ]
        );

    public JpegStreamBuilder App(int n, IReadOnlyList<byte> data) => Segment(0xE0 + n, data);

    public JpegStreamBuilder Com(string text) => Segment(0xFE, [.. text.Select(c => (byte)c)]);

    public JpegStreamBuilder Raw(params byte[] bytes)
    {
        _bytes.AddRange(bytes);
        return this;
    }

    /// <summary>A marker followed by a length that counts itself and <paramref name="payload"/>.</summary>
    public JpegStreamBuilder Segment(int marker, IReadOnlyList<byte> payload)
    {
        Marker(marker);
        int length = payload.Count + 2;
        _bytes.AddRange([(byte)(length >> 8), (byte)length]);
        _bytes.AddRange(payload);
        return this;
    }

    public byte[] ToArray() => [.. _bytes];

    public JpegStreamBuilder Dht(int tableClass, int index, JpegHuffmanSpec spec) =>
        Dht(tableClass, index, [.. spec.Counts.Select(c => (int)c)], spec.Values);

    /// <summary>Entropy-coded bits written by <paramref name="write"/>, byte-stuffed and padded with ones.</summary>
    public JpegStreamBuilder Entropy(Action<MsbBitWriter> write)
    {
        var output = new ArrayBufferWriter<byte>();
        var writer = new MsbBitWriter(output, ByteStuffing.Jpeg);
        write(writer);
        writer.PadToByte(ones: true);
        writer.Flush();
        _bytes.AddRange(output.WrittenSpan);
        return this;
    }

    /// <summary>
    /// Sequential entropy data, one table pair for every block, in zigzag order; each block's element 0 is the DC
    /// difference written, so the caller restarts predictions after a restart marker.
    /// </summary>
    public JpegStreamBuilder HuffmanBlocks(JpegHuffmanSpec dc, JpegHuffmanSpec ac, params short[][] zigzagBlocks) =>
        HuffmanBlocks(dc, ac, 0, zigzagBlocks);

    /// <summary>
    /// Sequential entropy data with an RSTn marker after every <paramref name="restartEvery"/> blocks (0: none); the caller
    /// counts blocks, so an interleaved restart interval of n MCUs is n times the blocks per MCU.
    /// </summary>
    public JpegStreamBuilder HuffmanBlocks(
        JpegHuffmanSpec dc,
        JpegHuffmanSpec ac,
        int restartEvery,
        params short[][] zigzagBlocks
    ) =>
        Segments(
            zigzagBlocks.Length,
            restartEvery,
            (writer, i) =>
            {
                short[] block = zigzagBlocks[i];
                WriteValue(writer, dc, block[0], 0);
                int run = 0;
                for (int k = 1; k < 64; k++)
                {
                    if (block[k] == 0)
                    {
                        run++;
                        continue;
                    }
                    for (; run > 15; run -= 16)
                        WriteSymbol(writer, ac, 0xF0);
                    WriteValue(writer, ac, block[k], run);
                    run = 0;
                }
                if (run > 0)
                    WriteSymbol(writer, ac, 0x00);
            },
            _ => { }
        );

    /// <summary>
    /// One progressive scan over <paramref name="zigzagBlocks"/>, encoded as libjpeg's <c>jcphuff.c</c> does: a DC first
    /// scan codes element 0 as the difference given (already point-transformed by the caller); a DC refinement writes bit
    /// <paramref name="al"/> of element 0; AC scans take the full coefficients, apply the point transform and code
    /// <paramref name="ss"/>..<paramref name="se"/> with EOB runs and, when refining, correction bits.
    /// </summary>
    public JpegStreamBuilder ProgressiveScan(
        JpegHuffmanSpec? table,
        int ss,
        int se,
        int ah,
        int al,
        int restartEvery,
        params short[][] zigzagBlocks
    )
    {
        var eob = new EobState();
        return Segments(
            zigzagBlocks.Length,
            restartEvery,
            (writer, i) =>
            {
                short[] block = zigzagBlocks[i];
                if (ss == 0 && ah == 0)
                    WriteValue(writer, table!, block[0], 0);
                else if (ss == 0)
                    writer.Write((uint)(block[0] >> al) & 1, 1);
                else if (ah == 0)
                    AcFirst(writer, table!, block, ss, se, al, eob);
                else
                    AcRefine(writer, table!, block, ss, se, al, eob);
            },
            writer => eob.Emit(writer, table)
        );
    }

    /// <summary>Lossless differences, each coded with <paramref name="table"/> (a size of 16 has no extra bits).</summary>
    public JpegStreamBuilder LosslessDifferences(JpegHuffmanSpec table, int restartEvery, params int[] differences) =>
        Segments(
            differences.Length,
            restartEvery,
            (writer, i) =>
            {
                int diff = differences[i];
                int size = SizeOf(diff);
                WriteSymbol(writer, table, size);
                if (size is > 0 and < 16)
                    writer.Write((uint)(diff < 0 ? diff - 1 : diff), size);
            },
            _ => { }
        );

    // Writes the items in restart segments: each segment's bits are padded with ones and followed by RSTn.
    private JpegStreamBuilder Segments(int count, int restartEvery, Action<MsbBitWriter, int> item, Action<MsbBitWriter> end)
    {
        int restart = 0;
        for (int first = 0; first < count || first == 0; first += restartEvery > 0 ? restartEvery : Math.Max(count, 1))
        {
            if (first > 0)
                Marker(0xD0 + (restart++ & 7));
            int last = restartEvery > 0 ? Math.Min(count, first + restartEvery) : count;
            Entropy(writer =>
            {
                for (int i = first; i < last; i++)
                    item(writer, i);
                end(writer);
            });
        }
        return this;
    }

    private static int SizeOf(int value) => value == 0 ? 0 : 32 - BitOperations.LeadingZeroCount((uint)Math.Abs(value));

    private static void WriteSymbol(MsbBitWriter writer, JpegHuffmanSpec table, int symbol)
    {
        (int code, int length) = table.Codes[symbol];
        if (length == 0)
            throw new ArgumentException($"The table has no code for symbol 0x{symbol:X2}.");
        writer.Write((uint)code, length);
    }

    // A run/size symbol (run 0 for DC) and the value's bits, negative values as value - 1 in the low bits.
    private static void WriteValue(MsbBitWriter writer, JpegHuffmanSpec table, int value, int run)
    {
        int size = SizeOf(value);
        WriteSymbol(writer, table, (run << 4) | size);
        if (size > 0)
            writer.Write((uint)(value < 0 ? value - 1 : value), size);
    }

    // encode_mcu_AC_first.
    private static void AcFirst(MsbBitWriter writer, JpegHuffmanSpec table, short[] block, int ss, int se, int al, EobState eob)
    {
        int run = 0;
        for (int k = ss; k <= se; k++)
        {
            int value = block[k];
            int magnitude = Math.Abs(value) >> al;
            if (magnitude == 0)
            {
                run++;
                continue;
            }
            eob.Emit(writer, table);
            for (; run > 15; run -= 16)
                WriteSymbol(writer, table, 0xF0);
            WriteValue(writer, table, value < 0 ? -magnitude : magnitude, run);
            run = 0;
        }
        if (run > 0 && ++eob.Run == 0x7FFF)
            eob.Emit(writer, table);
    }

    // encode_mcu_AC_refine: newly nonzero coefficients get a symbol and a sign bit, earlier ones a correction bit that
    // travels with the next symbol (or the EOB run).
    private static void AcRefine(MsbBitWriter writer, JpegHuffmanSpec table, short[] block, int ss, int se, int al, EobState eob)
    {
        Span<int> absolute = stackalloc int[64];
        int lastNew = 0;
        for (int k = ss; k <= se; k++)
        {
            absolute[k] = Math.Abs((int)block[k]) >> al;
            if (absolute[k] == 1)
                lastNew = k;
        }
        int run = 0;
        // This block's correction bits; older ones wait in the EOB state and are written with the EOB run.
        var pending = new List<int>();
        for (int k = ss; k <= se; k++)
        {
            int magnitude = absolute[k];
            if (magnitude == 0)
            {
                run++;
                continue;
            }
            while (run > 15 && k <= lastNew)
            {
                eob.Emit(writer, table);
                WriteSymbol(writer, table, 0xF0);
                run -= 16;
                WriteBits(writer, pending);
                pending.Clear();
            }
            if (magnitude > 1)
            {
                pending.Add(magnitude & 1);
                continue;
            }
            eob.Emit(writer, table);
            WriteSymbol(writer, table, (run << 4) | 1);
            writer.Write(block[k] < 0 ? 0u : 1u, 1);
            WriteBits(writer, pending);
            pending.Clear();
            run = 0;
        }
        if (run > 0 || pending.Count > 0)
        {
            eob.Run++;
            eob.Corrections.AddRange(pending);
            if (eob.Run == 0x7FFF || eob.Corrections.Count > 1000 - 64 + 1)
                eob.Emit(writer, table);
        }
    }

    private static void WriteBits(MsbBitWriter writer, List<int> bits)
    {
        foreach (int bit in bits)
            writer.Write((uint)bit, 1);
    }

    // The EOB run of a progressive AC scan and the refinement correction bits that follow its symbol (emit_eobrun).
    private sealed class EobState
    {
        public int Run;
        public List<int> Corrections { get; } = [];

        public void Emit(MsbBitWriter writer, JpegHuffmanSpec? table)
        {
            if (Run > 0)
            {
                int bits = 31 - BitOperations.LeadingZeroCount((uint)Run);
                WriteSymbol(writer, table!, bits << 4);
                if (bits > 0)
                    writer.Write((uint)Run, bits);
                Run = 0;
            }
            WriteBits(writer, Corrections);
            Corrections.Clear();
        }
    }

    private JpegStreamBuilder Marker(int marker)
    {
        LastOffset = _bytes.Count;
        _bytes.AddRange([0xFF, (byte)marker]);
        return this;
    }
}

/// <summary>A Huffman table as a DHT stores it, with the code of each symbol (Annex C) for the builder to write.</summary>
internal sealed class JpegHuffmanSpec
{
    public JpegHuffmanSpec(byte[] counts, byte[] values)
    {
        Counts = counts;
        Values = values;
        int code = 0,
            p = 0;
        for (int length = 1; length <= 16; length++)
        {
            for (int i = 0; i < counts[length - 1]; i++)
                Codes[values[p++]] = (code++, length);
            code <<= 1;
        }
    }

    /// <summary>The number of codes of each length 1..16.</summary>
    public byte[] Counts { get; }

    public byte[] Values { get; }

    /// <summary>The code and its length for each symbol; length 0 for a symbol the table lacks.</summary>
    public (int Code, int Length)[] Codes { get; } = new (int, int)[256];

    public static JpegHuffmanSpec DcLuminance { get; } = Standard(dc: true, 0);
    public static JpegHuffmanSpec AcLuminance { get; } = Standard(dc: false, 0);
    public static JpegHuffmanSpec DcChrominance { get; } = Standard(dc: true, 1);
    public static JpegHuffmanSpec AcChrominance { get; } = Standard(dc: false, 1);

    // The Annex K.3 tables, as the codec installs them into empty slots.
    private static JpegHuffmanSpec Standard(bool dc, int slot)
    {
        var headers = new JpegHeaders();
        JpegStandardHuffmanTables.InstallMissing(headers);
        JpegHuffmanTable table = (dc ? headers.HuffmanDc : headers.HuffmanAc)[slot]!;
        return new JpegHuffmanSpec(table.Bits[1..17], table.Values);
    }
}
