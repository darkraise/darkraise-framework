using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class HuffmanScanDecoderTests
{
    private static readonly JpegHuffmanSpec Dc = JpegHuffmanSpec.DcLuminance;
    private static readonly JpegHuffmanSpec Ac = JpegHuffmanSpec.AcLuminance;

    // A grayscale baseline frame of the given size with the standard luminance tables, up to its scan header.
    private static JpegStreamBuilder Gray(int width, int height, JpegHuffmanSpec? dc = null) =>
        new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC0, 8, width, height, (1, 1, 1, 0))
            .Dht(0, 0, dc ?? Dc)
            .Dht(1, 0, Ac)
            .Sos([(1, 0, 0)]);

    private static short[] Zigzag(params (int K, short Value)[] entries)
    {
        var block = new short[64];
        foreach (var (k, value) in entries)
            block[k] = value;
        return block;
    }

    private static (ArraySink Sink, JpegDecodeState State) Decode(byte[] file, CancellationToken ct = default)
    {
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(new JpegInput(file), DecodeLimits.Default, stopAtFirstSos: true, ct);
        var sink = new ArraySink();
        var state = new JpegDecodeState(file, headers, sink);
        HuffmanScanDecoder.DecodeScan(headers.FirstScan, state, ct);
        return (sink, state);
    }

    [Fact]
    public void Decodes_dc_and_ac()
    {
        byte[] file = Gray(8, 8).HuffmanBlocks(Dc, Ac, Zigzag((0, 5), (1, -3), (63, 1))).Eoi().ToArray();

        short[] block = Decode(file).Sink.Get(0, 0, 0);

        var expected = new short[64];
        expected[0] = 5;
        expected[1] = -3;
        expected[63] = 1;
        Assert.Equal(expected, block);
    }

    [Fact]
    public void Dc_prediction_across_blocks()
    {
        byte[] file = Gray(24, 8).HuffmanBlocks(Dc, Ac, Zigzag((0, 5)), Zigzag((0, -2)), Zigzag((0, 0))).Eoi().ToArray();

        ArraySink sink = Decode(file).Sink;

        Assert.Equal([5, 3, 3], new[] { sink.Get(0, 0, 0)[0], sink.Get(0, 0, 1)[0], sink.Get(0, 0, 2)[0] });
    }

    [Fact]
    public void Restart_resets_prediction()
    {
        byte[] file = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC0, 8, 16, 8, (1, 1, 1, 0))
            .Dht(0, 0, Dc)
            .Dht(1, 0, Ac)
            .Dri(1)
            .Sos([(1, 0, 0)])
            .HuffmanBlocks(Dc, Ac, 1, Zigzag((0, 5)), Zigzag((0, 5)))
            .Eoi()
            .ToArray();
        (ArraySink sink, JpegDecodeState state) = Decode(file);

        Assert.Equal([5, 5], new[] { sink.Get(0, 0, 0)[0], sink.Get(0, 0, 1)[0] });
        Assert.Equal(file.Length - 2, state.Position);
        Assert.Equal(1, state.NextRestart);
    }

    [Theory]
    [InlineData("zeros")]
    [InlineData("fill")]
    [InlineData("stuffed-pairs")]
    public void Cancels_while_searching_for_a_restart_marker(string payload)
    {
        byte[] skipped = new byte[200_000];
        if (payload == "fill")
            skipped.AsSpan().Fill(0xFF);
        else if (payload == "stuffed-pairs")
            for (int i = 0; i < skipped.Length; i += 2)
                skipped[i] = 0xFF;
        JpegStreamBuilder builder = Gray(8, 8).HuffmanBlocks(Dc, Ac, Zigzag((0, 5)));
        int from = builder.Length;
        byte[] file = builder.Raw(skipped).Eoi().ToArray();
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(
            new JpegInput(file),
            DecodeLimits.Default,
            stopAtFirstSos: true,
            CancellationToken.None
        );
        var state = new JpegDecodeState(file, headers, new ArraySink());

        Assert.Equal(0xD9, HuffmanScanDecoder.NextMarker(state, from, CancellationToken.None).Marker);
        Assert.Throws<OperationCanceledException>(() =>
            HuffmanScanDecoder.NextMarker(state, from, new CancellationToken(canceled: true))
        );
    }

    [Theory]
    [InlineData(0x01)]
    [InlineData(0xD6)]
    public void Cancels_while_resyncing_past_a_run_of_unexpected_markers(int marker)
    {
        // RST0 is expected; 0x01 is an invalid marker and RST6 one of the two restarts before it, both passed over.
        byte[] run = new byte[200_000];
        for (int i = 0; i < run.Length; i += 2)
        {
            run[i] = 0xFF;
            run[i + 1] = (byte)marker;
        }
        JpegStreamBuilder builder = Gray(8, 8).HuffmanBlocks(Dc, Ac, Zigzag((0, 5)));
        int from = builder.Length;
        byte[] file = builder.Raw(run).Eoi().ToArray();
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(
            new JpegInput(file),
            DecodeLimits.Default,
            stopAtFirstSos: true,
            CancellationToken.None
        );
        var state = new JpegDecodeState(file, headers, new ArraySink());

        Assert.Equal(file.Length - 2, HuffmanScanDecoder.ReadRestartMarker(state, from, CancellationToken.None, out _));
        state.NextRestart = 0;
        Assert.Throws<OperationCanceledException>(() =>
            HuffmanScanDecoder.ReadRestartMarker(state, from, new CancellationToken(canceled: true), out _)
        );
    }

    [Fact]
    public void Long_codes_take_the_slow_path()
    {
        // One code of each length 1..16; symbol 1 gets the 16-bit code 1111111111111110.
        var longCodes = new JpegHuffmanSpec(
            [.. Enumerable.Repeat((byte)1, 16)],
            [0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 1]
        );
        Assert.Equal((0xFFFE, 16), longCodes.Codes[1]);
        byte[] file = Gray(16, 8, longCodes).HuffmanBlocks(longCodes, Ac, Zigzag((0, 1)), Zigzag((0, 1))).Eoi().ToArray();

        ArraySink sink = Decode(file).Sink;

        Assert.Equal(1, sink.Get(0, 0, 0)[0]);
        Assert.Equal(2, sink.Get(0, 0, 1)[0]);
    }

    [Fact]
    public void Unassigned_code_yields_zero()
    {
        // Sixteen ones match no DC code; jpeg_huff_decode reads a 17th bit before giving up and returns 0. A 0 is put
        // there, so a decoder that stopped at 16 bits would read the AC data shifted by one bit.
        byte[] file = Gray(16, 8)
            .Entropy(writer =>
            {
                writer.Write(0xFFFF, 16);
                writer.Write(0, 1);
                Write(writer, Ac, 0x00);
                Write(writer, Dc, 3);
                writer.Write(5, 3);
                Write(writer, Ac, 0x00);
            })
            .Eoi()
            .ToArray();

        ArraySink sink = Decode(file).Sink;

        Assert.Equal(new short[64], sink.Get(0, 0, 0));
        Assert.Equal(5, sink.Get(0, 0, 1)[0]);
        Assert.Equal(new short[63], sink.Get(0, 0, 1)[1..]);
    }

    [Fact]
    public void Byte_stuffing()
    {
        // DC category 11 (code 111111110) then 11 ones: the first entropy byte is FF, written as FF 00.
        var builder = Gray(8, 8);
        int data = builder.Length;
        byte[] file = builder
            .Entropy(writer =>
            {
                Write(writer, Dc, 11);
                writer.Write(0x7FF, 11);
                Write(writer, Ac, 0x00);
            })
            .Eoi()
            .ToArray();
        Assert.Equal([0xFF, 0x00], file[data..(data + 2)]);

        short[] block = Decode(file).Sink.Get(0, 0, 0);

        Assert.Equal(2047, block[0]);
        Assert.Equal(new short[63], block[1..]);
    }

    [Fact]
    public void Cancels_per_mcu_row()
    {
        byte[] file = Gray(16, 64).HuffmanBlocks(Dc, Ac, [.. Enumerable.Range(0, 16).Select(_ => new short[64])]).Eoi().ToArray();
        using var cts = new CancellationTokenSource();
        var calls = new List<string>();
        JpegTestHooks.OnMcuRow = stage =>
        {
            calls.Add(stage);
            cts.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => Decode(file, cts.Token));
        }
        finally
        {
            JpegTestHooks.OnMcuRow = null;
        }

        Assert.Equal(["sequential"], calls);
    }

    private static void Write(Darkraise.IO.Bits.MsbBitWriter writer, JpegHuffmanSpec table, int symbol)
    {
        (int code, int length) = table.Codes[symbol];
        writer.Write((uint)code, length);
    }

    private sealed class ArraySink : IJpegCoefficientSink
    {
        private readonly Dictionary<(int, int, int), short[]> _blocks = [];

        public Span<short> Block(int component, int blockRow, int blockColumn)
        {
            if (!_blocks.TryGetValue((component, blockRow, blockColumn), out short[]? block))
                _blocks[(component, blockRow, blockColumn)] = block = new short[64];
            return block;
        }

        public short[] Get(int component, int blockRow, int blockColumn) => _blocks[(component, blockRow, blockColumn)];
    }
}
