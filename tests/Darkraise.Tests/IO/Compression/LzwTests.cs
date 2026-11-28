using Darkraise.IO.Bits;
using Darkraise.IO.Compression;
using Xunit;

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
}
