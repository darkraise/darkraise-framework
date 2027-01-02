using System.Buffers;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.IO.Bits;
using Darkraise.IO.Compression;

namespace Darkraise.Tests.IO.Compression;

public sealed class LzwTests
{
    [Theory]
    [InlineData("gif2")]
    [InlineData("kwkwk")]
    [InlineData("tiff-crossing")]
    [InlineData("pdf-crossing")]
    [InlineData("gif1")]
    public void Decodes_hand_built_streams(string name)
    {
        (LzwOptions options, byte[] stream, byte[] expected) = name switch
        {
            // Clear=4, End=5; the second 6 adds entry 7, after which codes are 4 bits.
            "gif2" => (
                LzwOptions.Gif(2),
                Pack(BitOrder.Lsb, [(4, 3), (1, 3), (6, 3), (6, 3), (2, 4), (5, 4)]),
                Bytes(1, 1, 1, 1, 1, 2)
            ),
            "kwkwk" => (LzwOptions.Gif(8), Pack(BitOrder.Lsb, [(256, 9), (65, 9), (258, 9), (257, 9)]), Bytes(65, 65, 65)),
            "tiff-crossing" => Literals(LzwOptions.Tiff, 300, terminate: true),
            "pdf-crossing" => Literals(LzwOptions.Pdf(0), 300, terminate: true),
            // Clear=2, End=3, codes of 2 bits until entry 4 is added.
            "gif1" => (LzwOptions.Gif(1), Pack(BitOrder.Lsb, [(2, 2), (1, 2), (0, 2), (4, 3), (3, 3)]), Bytes(1, 0, 1, 0)),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        var output = new byte[expected.Length + 16];
        LzwResult result = new LzwDecoder(options).Decode(stream, output);

        Assert.Equal(LzwStatus.End, result.Status);
        Assert.Equal(expected, output.AsSpan(0, result.Written).ToArray());
    }

    [Fact]
    public void Damage_statuses_keep_the_bytes_before()
    {
        byte[] aboveNext = Pack(BitOrder.Lsb, [(4, 3), (1, 3), (7, 3), (5, 3)]);
        var output = new byte[16];
        LzwResult corrupt = new LzwDecoder(LzwOptions.Gif(2)).Decode(aboveNext, output);
        Assert.Equal(new LzwResult(1, LzwStatus.Corrupt), corrupt);
        Assert.Equal(1, output[0]);

        byte[] six = Pack(BitOrder.Lsb, [(4, 3), (1, 3), (6, 3), (6, 3), (2, 4), (5, 4)]);
        var guarded = new byte[8];
        guarded.AsSpan().Fill(0xEE);
        LzwResult full = new LzwDecoder(LzwOptions.Gif(2)).Decode(six, guarded.AsSpan(0, 4));
        Assert.Equal(new LzwResult(4, LzwStatus.OutputFull), full);
        Assert.Equal(Bytes(1, 1, 1, 1, 0xEE, 0xEE, 0xEE, 0xEE), guarded);

        byte[] unterminated = Pack(BitOrder.Lsb, [(4, 3), (1, 3), (6, 3), (6, 3), (2, 4)]);
        LzwResult exhausted = new LzwDecoder(LzwOptions.Gif(2)).Decode(unterminated, output);
        Assert.Equal(new LzwResult(6, LzwStatus.InputExhausted), exhausted);
        Assert.Equal(Bytes(1, 1, 1, 1, 1, 2), output.AsSpan(0, 6).ToArray());

        // 3,839 literals fill the table (entry 4095 holds literals 3,838 and 3,839); then code 4095 and one more
        // literal are read at 12 bits, and the table is not touched.
        var codes = new List<(int Code, int Width)> { (256, 9) };
        var expected = new List<byte>();
        for (int k = 1; k <= 3839; k++)
        {
            codes.Add((Literal(k), LiteralWidth(k, first: 258, earlyChange: 0, minimumCodeSize: 8)));
            expected.Add(Literal(k));
        }
        codes.Add((4095, 12));
        expected.Add(Literal(3838));
        expected.Add(Literal(3839));
        codes.Add((Literal(1), 12));
        expected.Add(Literal(1));
        codes.Add((257, 12));
        var large = new byte[expected.Count + 16];
        LzwResult saturated = new LzwDecoder(LzwOptions.Gif(8)).Decode(Pack(BitOrder.Lsb, codes), large);
        Assert.Equal(new LzwResult(expected.Count, LzwStatus.End), saturated);
        Assert.Equal(expected, large.AsSpan(0, expected.Count).ToArray());
    }

    [Fact]
    public void Sub_block_feeding_gives_the_same_bytes()
    {
        (LzwOptions options, byte[] stream, byte[] expected) = Literals(LzwOptions.Gif(8), 520, terminate: true);
        Assert.True(stream.Length >= 600);

        var whole = new byte[expected.Length];
        Assert.Equal(new LzwResult(expected.Length, LzwStatus.End), new LzwDecoder(options).Decode(stream, whole));
        Assert.Equal(expected, whole);

        foreach (int piece in new[] { 255, 1, 7 })
        {
            var decoder = new LzwDecoder(options);
            var output = new byte[expected.Length];
            int written = 0;
            LzwStatus status = LzwStatus.InputExhausted;
            for (int offset = 0; offset < stream.Length; offset += piece)
            {
                int length = Math.Min(piece, stream.Length - offset);
                LzwResult result = decoder.Decode(stream.AsSpan(offset, length), output.AsSpan(written));
                written += result.Written;
                status = result.Status;
                if (status != LzwStatus.InputExhausted)
                    break;
            }
            Assert.Equal(LzwStatus.End, status);
            Assert.Equal(expected, output.AsSpan(0, written).ToArray());
        }
    }

    // Random codes, most of them in the table, fed and drained in random pieces, against a table of whole strings.
    [Theory]
    [MemberData(nameof(EncoderOptions))]
    public void Random_streams_decode_as_a_plain_table_decodes_them(bool lsb, int earlyChange, int minimumCodeSize)
    {
        BitOrder order = lsb ? BitOrder.Lsb : BitOrder.Msb;
        var options = new LzwOptions(order, earlyChange, minimumCodeSize);
        for (int seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            (List<(int, int)> codes, byte[] expected, bool corrupt) = RandomCodes(options, random, seed % 3 == 0 ? 9000 : 700);
            byte[] stream = Pack(order, codes);
            LzwStatus last = corrupt ? LzwStatus.Corrupt : LzwStatus.End;

            var whole = new byte[expected.Length + random.Next(20)];
            Assert.Equal(new LzwResult(expected.Length, last), new LzwDecoder(options).Decode(stream, whole));
            Assert.Equal(expected, whole.AsSpan(0, expected.Length).ToArray());

            // One byte of input a call, because a full output does not say how much input was taken.
            var decoder = new LzwDecoder(options);
            var drained = new List<byte>(expected.Length);
            var output = new byte[64];
            LzwStatus status = LzwStatus.InputExhausted;
            foreach (byte b in stream)
            {
                int room = random.Next(1, output.Length);
                LzwResult result = decoder.Decode([b], output.AsSpan(0, room));
                drained.AddRange(output.AsSpan(0, result.Written));
                while (result.Status == LzwStatus.OutputFull)
                {
                    result = decoder.Decode([], output);
                    drained.AddRange(output.AsSpan(0, result.Written));
                }

                status = result.Status;
                if (status != LzwStatus.InputExhausted)
                    break;
            }

            Assert.Equal(last, status);
            Assert.Equal(expected, drained.ToArray());
        }
    }

    // Codes with their widths up to an end code or, one time in four, a code past the table's end, and what they mean.
    private static (List<(int Code, int Width)> Codes, byte[] Expected, bool Corrupt) RandomCodes(
        LzwOptions options,
        Random random,
        int count
    )
    {
        int clear = 1 << options.MinimumCodeSize;
        var codes = new List<(int, int)>();
        var expected = new List<byte>();
        List<byte[]> table = [];
        int width = 0;
        byte[]? previous = null;
        void Clear()
        {
            codes.Add((clear, width == 0 ? options.MinimumCodeSize + 1 : width));
            table = [.. Enumerable.Range(0, clear + 2).Select(v => (byte[])[(byte)v])];
            width = options.MinimumCodeSize + 1;
            previous = null;
        }

        Clear();
        for (int i = 0; i < count; i++)
        {
            if (random.Next(5000) == 0)
            {
                Clear();
                continue;
            }

            // The newest codes most often, the one being defined among them, so that strings grow long.
            int highest = previous is not null && table.Count < 4096 ? table.Count : table.Count - 1;
            int code = random.Next(3) == 0 ? random.Next(clear) : Math.Max(0, highest - random.Next(4));
            if (code == clear || code == clear + 1)
                code = 0;
            byte[] text = code < table.Count ? table[code] : [.. previous!, previous![0]];
            codes.Add((code, width));
            expected.AddRange(text);
            if (previous is not null && table.Count < 4096)
            {
                table.Add([.. previous, text[0]]);
                if (table.Count + options.EarlyChange >= 1 << width && width < 12)
                    width++;
            }

            previous = text;
        }

        bool corrupt = random.Next(4) == 0 && table.Count + 1 < 1 << width;
        codes.Add((corrupt ? table.Count + 1 : clear + 1, width));
        return (codes, expected.ToArray(), corrupt);
    }

    public static TheoryData<bool, int, int> EncoderOptions()
    {
        var data = new TheoryData<bool, int, int>();
        foreach (bool lsb in new[] { true, false })
            for (int earlyChange = 0; earlyChange <= 1; earlyChange++)
            for (int minimumCodeSize = 2; minimumCodeSize <= 8; minimumCodeSize++)
                data.Add(lsb, earlyChange, minimumCodeSize);
        return data;
    }

    [Fact]
    public void Coders_refuse_misuse()
    {
        var stream = new ArrayBufferWriter<byte>();
        var symbol = Assert.Throws<ArgumentException>(() => new LzwEncoder(LzwOptions.Gif(2), stream).Encode([4]));
        Assert.Contains("Symbol 4 is not below 2^2", symbol.Message, StringComparison.Ordinal);

        var finished = new LzwEncoder(LzwOptions.Gif(2), stream);
        finished.Finish();
        Assert.Throws<InvalidOperationException>(() => finished.Encode([1]));
        Assert.Throws<InvalidOperationException>(finished.Finish);

        var unsupported = new LzwOptions(BitOrder.Msb, 5, 8);
        Assert.Throws<ArgumentOutOfRangeException>(() => new LzwEncoder(unsupported, stream));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LzwEncoder(unsupported with { EarlyChange = -1 }, stream));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LzwDecoder(unsupported));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LzwDecoder(unsupported with { EarlyChange = -1 }));
    }

    [Theory]
    [MemberData(nameof(EncoderOptions))]
    public void Encoder_round_trips_every_option(bool lsb, int earlyChange, int minimumCodeSize)
    {
        var options = new LzwOptions(lsb ? BitOrder.Lsb : BitOrder.Msb, earlyChange, minimumCodeSize);
        var random = new Random(6);
        for (int round = 0; round < 50; round++)
        {
            // Round 0 is one symbol repeated (every code after the first two is KwKwK); the rest are random.
            var input = new byte[random.Next(0, 70_001)];
            if (round == 0)
                input.AsSpan().Fill((byte)random.Next(1 << minimumCodeSize));
            else
                for (int i = 0; i < input.Length; i++)
                    input[i] = (byte)random.Next(1 << minimumCodeSize);

            var stream = new ArrayBufferWriter<byte>();
            var encoder = new LzwEncoder(options, stream);
            for (int offset = 0; offset < input.Length; )
            {
                int piece = Math.Min(random.Next(1, 20_000), input.Length - offset);
                encoder.Encode(input.AsSpan(offset, piece));
                offset += piece;
            }
            encoder.Finish();

            var codes = new CodeReader(stream.WrittenSpan.ToArray(), options.BitOrder);
            Assert.Equal(1 << minimumCodeSize, codes.Read(minimumCodeSize + 1));

            var output = new byte[input.Length + 16];
            LzwResult result = new LzwDecoder(options).Decode(stream.WrittenSpan, output);
            Assert.Equal(new LzwResult(input.Length, LzwStatus.End), result);
            Assert.Equal(input, output.AsSpan(0, input.Length).ToArray());
        }
    }

    [Theory]
    [InlineData("gif8", 0)]
    [InlineData("tiff", 1)]
    [InlineData("tiffLegacy", 0)]
    [InlineData("pdf1", 1)]
    public void Encoder_clears_when_the_table_is_full(string name, int earlyChange)
    {
        LzwOptions options = name switch
        {
            "gif8" => LzwOptions.Gif(8),
            "tiff" => LzwOptions.Tiff,
            "tiffLegacy" => LzwOptions.TiffLegacy,
            "pdf1" => LzwOptions.Pdf(1),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        Assert.Equal(earlyChange, options.EarlyChange);
        var input = new byte[20_000];
        new Random(7).NextBytes(input);

        var stream = new ArrayBufferWriter<byte>();
        var encoder = new LzwEncoder(options, stream);
        encoder.Encode(input);
        encoder.Finish();

        // A decoder's view of the stream: the next free code when each Clear after the first is read.
        int clear = 1 << options.MinimumCodeSize;
        var reader = new CodeReader(stream.WrittenSpan.ToArray(), options.BitOrder);
        var nextAtClear = new List<int>();
        int width = options.MinimumCodeSize + 1;
        int next = clear + 2;
        bool started = false;
        bool previous = false;
        while (true)
        {
            int code = reader.Read(width);
            if (code == clear)
            {
                if (started)
                    nextAtClear.Add(next);
                started = true;
                width = options.MinimumCodeSize + 1;
                next = clear + 2;
                previous = false;
                continue;
            }
            if (code == clear + 1)
                break;
            Assert.True(code <= next, $"code {code} above the next free code {next}");
            if (previous && next < 4096)
            {
                next++;
                if (next + earlyChange >= 1 << width && width < 12)
                    width++;
            }
            previous = true;
        }

        Assert.NotEmpty(nextAtClear);
        Assert.All(nextAtClear, n => Assert.Equal(earlyChange == 0 ? 4096 : 4093, n));
    }

    [Fact]
    public void Gif_sub_block_writer_holds_one_block()
    {
        var data = new byte[10_000];
        var random = new Random(8);
        random.NextBytes(data);

        using var stream = new MemoryStream();
        var writer = new GifSubBlockWriter(stream);
        for (int offset = 0; offset < data.Length; )
        {
            Span<byte> span = writer.GetSpan(random.Next(0, 600));
            int count = Math.Min(Math.Min(span.Length, random.Next(1, 700)), data.Length - offset);
            data.AsSpan(offset, count).CopyTo(span);
            writer.Advance(count);
            offset += count;
        }
        writer.Complete();

        var expected = new List<byte>();
        for (int offset = 0; offset < data.Length; offset += 255)
        {
            int length = Math.Min(255, data.Length - offset);
            expected.Add((byte)length);
            expected.AddRange(data.AsSpan(offset, length).ToArray());
        }
        expected.Add(0);
        Assert.Equal(55, expected[^57]);
        Assert.Equal(expected, stream.ToArray());
        Assert.InRange(writer.PeakBuffered, 1, 255);
        // The buffer grows with the largest span asked for (held + hint, at most 254 + 599), never with the data.
        Assert.InRange(writer.Capacity, 256, 1024);
    }

    [Fact]
    public void Gif_lzw_cases_moved()
    {
        // The canonical one-pixel stream: Clear (4), index 0, End (5) at three bits each, packed low bit first.
        Assert.Equal([0x02, 0x44, 0x01, 0x00], GifFrameData([0]));

        var random = new Random(5);
        byte[] indices = new byte[60_000];
        for (int i = 0; i < indices.Length; i++)
            indices[i] = (byte)random.Next(4);
        byte[] bytes = GifFrameData(indices);
        var lengths = new List<int>();
        int pos = 0;
        while (bytes[pos] != 0)
        {
            lengths.Add(bytes[pos]);
            pos += bytes[pos] + 1;
        }
        Assert.Equal(bytes.Length - 1, pos);
        Assert.True(lengths.Count > 1);
        Assert.All(lengths[..^1], l => Assert.Equal(255, l));
        Assert.InRange(lengths[^1], 1, 255);
    }

    private static byte[] GifFrameData(byte[] indices)
    {
        using var stream = new MemoryStream();
        var writer = new GifSubBlockWriter(stream);
        var encoder = new LzwEncoder(LzwOptions.Gif(2), writer);
        encoder.Encode(indices);
        encoder.Finish();
        writer.Complete();
        return stream.ToArray();
    }

    private sealed class CodeReader(byte[] stream, BitOrder order)
    {
        private int _bitPosition;

        public int Read(int width)
        {
            int code = 0;
            for (int i = 0; i < width; i++, _bitPosition++)
            {
                int bit =
                    order == BitOrder.Lsb
                        ? (stream[_bitPosition >> 3] >> (_bitPosition & 7)) & 1
                        : (stream[_bitPosition >> 3] >> (7 - (_bitPosition & 7))) & 1;
                code = order == BitOrder.Lsb ? code | (bit << i) : (code << 1) | bit;
            }
            return code;
        }
    }

    private static byte Literal(int k) => (byte)(k * 7 % 256);

    // The width code k (1-based after a Clear) is read at, in a stream of literals: every code after the first adds an
    // entry, and codes widen once the next free code plus the early change reaches 1 << width.
    private static int LiteralWidth(int k, int first, int earlyChange, int minimumCodeSize)
    {
        if (k == 1)
            return minimumCodeSize + 1;
        int next = Math.Min(first + k - 2, 4096);
        int width = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)(next + earlyChange));
        return Math.Min(12, Math.Max(minimumCodeSize + 1, width));
    }

    private static (LzwOptions, byte[], byte[]) Literals(LzwOptions options, int count, bool terminate)
    {
        int clear = 1 << options.MinimumCodeSize;
        int first = clear + 2;
        var codes = new List<(int Code, int Width)> { (clear, options.MinimumCodeSize + 1) };
        var expected = new byte[count];
        for (int k = 1; k <= count; k++)
        {
            codes.Add((Literal(k), LiteralWidth(k, first, options.EarlyChange, options.MinimumCodeSize)));
            expected[k - 1] = Literal(k);
        }
        if (terminate)
            codes.Add((clear + 1, LiteralWidth(count + 1, first, options.EarlyChange, options.MinimumCodeSize)));
        return (options, Pack(options.BitOrder, codes), expected);
    }

    private static byte[] Pack(BitOrder order, IReadOnlyList<(int Code, int Width)> codes)
    {
        var bytes = new List<byte>();
        ulong accumulator = 0;
        int bits = 0;
        foreach (var (code, width) in codes)
        {
            if (order == BitOrder.Lsb)
            {
                accumulator |= (ulong)code << bits;
                bits += width;
                while (bits >= 8)
                {
                    bytes.Add((byte)accumulator);
                    accumulator >>= 8;
                    bits -= 8;
                }
            }
            else
            {
                accumulator = (accumulator << width) | (uint)code;
                bits += width;
                while (bits >= 8)
                {
                    bits -= 8;
                    bytes.Add((byte)(accumulator >> bits));
                }
            }
        }
        if (bits > 0)
            bytes.Add(order == BitOrder.Lsb ? (byte)accumulator : (byte)(accumulator << (8 - bits)));
        return [.. bytes];
    }

    private static byte[] Bytes(params int[] values) => [.. values.Select(v => (byte)v)];

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(300)]
    public void A_full_output_leaves_the_rest_of_the_input_to_the_next_call(int room)
    {
        byte[] expected = new byte[5000];
        var random = new Random(5);
        for (int i = 0; i < expected.Length; i++)
            expected[i] = (byte)random.Next(3);
        var stream = new ArrayBufferWriter<byte>();
        var encoder = new LzwEncoder(LzwOptions.Gif(8), stream);
        encoder.Encode(expected);
        encoder.Finish();

        var decoder = new LzwDecoder(LzwOptions.Gif(8));
        ReadOnlySpan<byte> input = stream.WrittenSpan;
        var decoded = new List<byte>();
        byte[] output = new byte[room];
        LzwResult result;
        do
        {
            result = decoder.Decode(input, output);
            input = input[decoder.Consumed..];
            decoded.AddRange(output.AsSpan(0, result.Written));
        } while (result.Status == LzwStatus.OutputFull);

        Assert.Equal(LzwStatus.End, result.Status);
        Assert.Equal(expected, decoded.ToArray());
    }
}
