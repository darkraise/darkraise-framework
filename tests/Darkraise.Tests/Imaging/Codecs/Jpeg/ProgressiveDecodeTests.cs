using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class ProgressiveDecodeTests
{
    private static readonly JpegHuffmanSpec Dc = JpegHuffmanSpec.DcLuminance;

    // Every symbol has a code, so the encoder can write any run/size and every EOB run.
    private static readonly JpegHuffmanSpec Ac = new(
        [0, 0, 0, 0, 0, 0, 0, 254, 2, 0, 0, 0, 0, 0, 0, 0],
        [.. Enumerable.Range(0, 256).Select(v => (byte)v)]
    );

    private static short[] Zigzag(params (int K, short Value)[] entries)
    {
        var block = new short[64];
        foreach (var (k, value) in entries)
            block[k] = value;
        return block;
    }

    // A grayscale progressive frame with the DC and AC tables in slot 0, up to its first scan header.
    private static JpegStreamBuilder Gray(int width, int height) =>
        new JpegStreamBuilder().Soi().Dqt(0).Sof(0xC2, 8, width, height, (1, 1, 1, 0)).Dht(0, 0, Dc).Dht(1, 0, Ac);

    private static JpegStreamBuilder Scan(JpegStreamBuilder builder, int ss, int se, int ah, int al, params short[][] blocks) =>
        builder.Sos([(1, 0, 0)], ss, se, ah, al).ProgressiveScan(ss == 0 ? (ah == 0 ? Dc : null) : Ac, ss, se, ah, al, 0, blocks);

    // Runs every scan of the file into an array-backed sink, reading the markers between scans as the decoder does.
    private static ArraySink DecodeScans(byte[] file)
    {
        var input = new JpegInput(file);
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(input, DecodeLimits.Default, stopAtFirstSos: false, default);
        var sink = new ArraySink();
        var state = new JpegDecodeState(file, headers, sink);
        JpegScan? scan = headers.FirstScan;
        while (scan is not null)
        {
            HuffmanScanDecoder.DecodeProgressiveScan(scan, state, default);
            input.Position = state.Position;
            scan = JpegMarkerReader.ReadNextScan(input, headers, new JpegWarnings(), default, out _);
        }
        return sink;
    }

    private static ImageInfo Decode(byte[] file, DecodeLimits? limits = null, CancellationToken ct = default) =>
        new JpegCodec().Decode(
            ByteSource.FromMemory(file),
            new DecodeRequest { Limits = limits ?? DecodeLimits.Default },
            new MemoryPixelSink(),
            ct
        );

    [Fact]
    public void Dc_first_and_refine()
    {
        // The DC first scan codes 6 >> 1 = 3; the refinement adds bit 0 of 7.
        JpegStreamBuilder builder = Scan(Gray(8, 8), 0, 0, 0, 1, Zigzag((0, 3)));
        byte[] first = builder.Eoi().ToArray();
        byte[] refined = Scan(Scan(Gray(8, 8), 0, 0, 0, 1, Zigzag((0, 3))), 0, 0, 1, 0, Zigzag((0, 7))).Eoi().ToArray();

        Assert.Equal(6, DecodeScans(first).Get(0, 0, 0)[0]);
        Assert.Equal(7, DecodeScans(refined).Get(0, 0, 0)[0]);
    }

    [Fact]
    public void Ac_first_with_eob_run()
    {
        JpegStreamBuilder builder = Scan(Gray(24, 8), 0, 0, 0, 0, Zigzag(), Zigzag(), Zigzag());
        // Block 0 codes coefficient 1 = 4 and ends its band; the EOB run then covers blocks 1 and 2.
        byte[] file = Scan(builder, 1, 63, 0, 0, Zigzag((1, 4)), Zigzag(), Zigzag()).Eoi().ToArray();

        ArraySink sink = DecodeScans(file);

        var expected = new short[64];
        expected[1] = 4;
        Assert.Equal(expected, sink.Get(0, 0, 0));
        Assert.Equal(new short[64], sink.Get(0, 0, 1));
        Assert.Equal(new short[64], sink.Get(0, 0, 2));
    }

    [Fact]
    public void Ac_refine_corrects_nonzero_history()
    {
        // The first AC scan (Al 1) leaves zigzag 2 at 2; the refinement (Ah 1, Al 0) raises it to 3 with a correction bit
        // and adds -1 at zigzag 5 (natural position 2).
        JpegStreamBuilder builder = Scan(Gray(8, 8), 0, 0, 0, 0, Zigzag());
        builder = Scan(builder, 1, 63, 0, 1, Zigzag((2, 2)));
        byte[] file = Scan(builder, 1, 63, 1, 0, Zigzag((2, 3), (5, -1))).Eoi().ToArray();

        short[] block = DecodeScans(file).Get(0, 0, 0);

        var expected = new short[64];
        expected[8] = 3;
        expected[2] = -1;
        Assert.Equal(expected, block);
    }

    [Fact]
    public void Coefficient_store_checked_first()
    {
        byte[] file = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC2, 8, 4096, 4096, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0))
            .Dht(0, 0, Dc)
            .Sos([(1, 0, 0), (2, 0, 0), (3, 0, 0)], 0, 0, 0, 0)
            .Eoi()
            .ToArray();
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            var ex = Assert.Throws<ImageLimitExceededException>(() =>
                Decode(file, new DecodeLimits { MaxDecompressedBytes = 60_000_000 })
            );

            Assert.Contains("coefficient store", ex.Message, StringComparison.Ordinal);
            Assert.Contains("100663296", ex.Message, StringComparison.Ordinal);
            Assert.True(largest <= 1 << 20, $"{largest} bytes were allocated before the store check");
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    public void Too_many_scans()
    {
        JpegStreamBuilder builder = Scan(Gray(8, 8), 0, 0, 0, 0, Zigzag());
        builder = Scan(builder, 1, 5, 0, 0, Zigzag());
        builder = Scan(builder, 6, 20, 0, 0, Zigzag());
        builder.Sos([(1, 0, 0)], 21, 63, 0, 0);
        int fourth = builder.LastOffset;
        byte[] file = builder.ProgressiveScan(Ac, 21, 63, 0, 0, 0, Zigzag()).Eoi().ToArray();

        var ex = Assert.Throws<ImageLimitExceededException>(() => Decode(file, new DecodeLimits { MaxScans = 3 }));

        Assert.StartsWith($"SOS at offset {fourth}:", ex.Message, StringComparison.Ordinal);
        Decode(file, new DecodeLimits { MaxScans = 4 });
    }

    [Theory]
    [InlineData(63, false)]
    [InlineData(64, true)]
    public void Visit_budget(int acScans, bool refused)
    {
        short[][] blocks = [Zigzag(), Zigzag(), Zigzag(), Zigzag()];
        JpegStreamBuilder builder = Scan(Gray(16, 16), 0, 0, 0, 0, blocks);
        int last = 0;
        for (int i = 0; i < acScans; i++)
        {
            int band = (i % 63) + 1;
            builder.Sos([(1, 0, 0)], band, band, 0, 0);
            last = builder.LastOffset;
            builder.ProgressiveScan(Ac, band, band, 0, 0, 0, blocks);
        }
        byte[] file = builder.Eoi().ToArray();

        if (!refused)
        {
            Assert.Equal(16, Decode(file).Width);
            return;
        }
        var ex = Assert.Throws<ImageLimitExceededException>(() => Decode(file));
        Assert.StartsWith($"SOS at offset {last}:", ex.Message, StringComparison.Ordinal);
        Assert.Contains("visit", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancels_per_mcu_row()
    {
        short[][] blocks = [.. Enumerable.Range(0, 16).Select(_ => Zigzag())];
        byte[] file = Scan(Scan(Gray(16, 64), 0, 0, 0, 0, blocks), 1, 63, 0, 0, blocks).Eoi().ToArray();
        using var cts = new CancellationTokenSource();
        var calls = new List<string>();
        JpegTestHooks.OnMcuRow = stage =>
        {
            calls.Add(stage);
            if (stage == "progressive")
                cts.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => Decode(file, ct: cts.Token));
        }
        finally
        {
            JpegTestHooks.OnMcuRow = null;
        }

        Assert.Equal(["progressive"], calls);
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
