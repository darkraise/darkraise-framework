using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class RecoveryTests
{
    private const string Truncated = "jpeg.truncated";
    private const string CorruptData = "jpeg.corrupt-data";

    private static readonly JpegHuffmanSpec Dc = JpegHuffmanSpec.DcLuminance;
    private static readonly JpegHuffmanSpec Ac = JpegHuffmanSpec.AcLuminance;

    // Every symbol has a code, so the progressive encoder can write any run/size and every EOB run.
    private static readonly JpegHuffmanSpec AllSymbols = new(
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

    private static short[][] Blocks(int count) =>
        [.. Enumerable.Range(0, count).Select(i => Zigzag((0, (short)((i * 7) - 20)), (1, (short)(5 - i)), (5, 3), (20, -2)))];

    // A 16x32 baseline grayscale file: 2 by 4 blocks, restarting every two blocks when asked.
    private static (byte[] File, int SosOffset, int DataOffset) Baseline(int restartEvery)
    {
        var builder = new JpegStreamBuilder().Soi().Dqt(0).Sof(0xC0, 8, 16, 32, (1, 1, 1, 0)).Dht(0, 0, Dc).Dht(1, 0, Ac);
        if (restartEvery > 0)
            builder.Dri(restartEvery);
        int sos = builder.Length;
        builder.Sos([(1, 0, 0)]);
        int data = builder.Length;
        return (builder.HuffmanBlocks(Dc, Ac, restartEvery, Blocks(8)).Eoi().ToArray(), sos, data);
    }

    private static (ImageInfo Info, PixelSink Sink) Decode(byte[] file)
    {
        var sink = new PixelSink();
        ImageInfo info = new JpegCodec().Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default);
        return (info, sink);
    }

    private static string[] Codes(ImageInfo info) => [.. info.Warnings.Select(w => w.Code)];

    [Fact]
    public void Truncated_entropy_data()
    {
        (byte[] file, _, int data) = Baseline(restartEvery: 2);
        byte[] cut = file[..(data + ((file.Length - 2 - data) / 2))];

        (ImageInfo info, PixelSink sink) = Decode(cut);

        Assert.Equal(32, sink.Rows);
        Assert.Equal([Truncated], Codes(info));
    }

    [Fact]
    public void Truncated_progressive()
    {
        short[][] blocks = Blocks(4);
        var builder = new JpegStreamBuilder().Soi().Dqt(0).Sof(0xC2, 8, 16, 16, (1, 1, 1, 0)).Dht(0, 0, Dc).Dht(1, 0, AllSymbols);
        builder.Sos([(1, 0, 0)], 0, 0, 0, 0).ProgressiveScan(Dc, 0, 0, 0, 0, 0, blocks);
        builder.Sos([(1, 0, 0)], 1, 5, 0, 0).ProgressiveScan(AllSymbols, 1, 5, 0, 0, 0, blocks);
        builder.Sos([(1, 0, 0)], 6, 63, 0, 0);
        int third = builder.Length;
        byte[] file = builder.ProgressiveScan(AllSymbols, 6, 63, 0, 0, 0, blocks).Eoi().ToArray();
        Assert.True(file.Length - 2 - third > 2);

        (ImageInfo info, PixelSink sink) = Decode(file[..(third + 1)]);

        Assert.Equal(16, sink.Rows);
        Assert.Equal([Truncated], Codes(info));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    [InlineData(-1)]
    public void Cut_in_or_before_first_sos_header(int fromSos)
    {
        (byte[] file, int sos, _) = Baseline(restartEvery: 2);

        Assert.Throws<MalformedFileException>(() => Decode(file[..(sos + fromSos)]));
    }

    [Fact]
    public void Cut_right_after_sos_header()
    {
        (byte[] file, _, int data) = Baseline(restartEvery: 2);

        (ImageInfo info, PixelSink sink) = Decode(file[..data]);

        Assert.Equal(32, sink.Rows);
        Assert.Equal([Truncated], Codes(info));
    }

    // jdmarker.c reads FF D9 past the end, so a segment cut after the first scan parses those bytes: a cut early in a
    // DHT makes a table libjpeg refuses, a cut among its values defines one that is never used before the EOI read next.
    [Theory]
    [InlineData(2, true)]
    [InlineData(10, true)]
    [InlineData(30, false)]
    public void Cut_inside_a_later_segment(int intoDht, bool refused)
    {
        short[][] blocks = Blocks(4);
        var builder = new JpegStreamBuilder().Soi().Dqt(0).Sof(0xC2, 8, 16, 16, (1, 1, 1, 0)).Dht(0, 0, Dc);
        builder.Sos([(1, 0, 0)], 0, 0, 0, 0).ProgressiveScan(Dc, 0, 0, 0, 0, 0, blocks);
        int dht = builder.Length;
        byte[] file = builder
            .Dht(1, 0, AllSymbols)
            .Sos([(1, 0, 0)], 1, 63, 0, 0)
            .ProgressiveScan(AllSymbols, 1, 63, 0, 0, 0, blocks)
            .Eoi()
            .ToArray();
        byte[] cut = file[..(dht + intoDht)];

        if (refused)
        {
            var error = Assert.Throws<MalformedFileException>(() => Decode(cut));
            Assert.StartsWith($"DHT at offset {dht}:", error.Message);
            return;
        }
        (ImageInfo info, PixelSink sink) = Decode(cut);
        Assert.Equal(16, sink.Rows);
        Assert.Equal([Truncated], Codes(info));
    }

    [Theory]
    [InlineData("bad-restart")]
    [InlineData("garbage-before-marker")]
    [InlineData("flip-huffman")]
    [InlineData("flip-arith")]
    public void Corrupt_kinds(string kind)
    {
        (byte[] clean, _, int data) = Baseline(restartEvery: 2);
        byte[] file;
        switch (kind)
        {
            case "bad-restart":
                file = [.. clean];
                file[IndexOfMarker(file, data, 0xD0) + 1] = 0xD3;
                break;
            case "garbage-before-marker":
                file = [.. clean[..^2], 0x00, 0x11, 0x22, 0xFF, 0xD9];
                break;
            case "flip-huffman":
                // One-code tables: every block is DC '0' then EOB '0', so a 1 bit in place of a DC code is a code no
                // symbol has.
                var builder = new JpegStreamBuilder().Soi().Dqt(0).Sof(0xC0, 8, 16, 32, (1, 1, 1, 0)).Dht(0, 0).Dht(1, 0);
                builder.Sos([(1, 0, 0)]);
                int at = builder.Length;
                var one = new JpegHuffmanSpec([1, .. new byte[15]], [0]);
                file = builder.HuffmanBlocks(one, one, [.. Enumerable.Range(0, 8).Select(_ => new short[64])]).Eoi().ToArray();
                file[at] ^= 0x80;
                break;
            default:
                file = CommitCase("synthetic-arith-seq-rst1-flip-arith");
                break;
        }

        (ImageInfo info, PixelSink sink) = Decode(file);

        Assert.Equal([CorruptData], Codes(info));
        Assert.Equal(sink.Header!.Size.Height, sink.Rows);
        if (kind is "bad-restart" or "garbage-before-marker")
            Assert.Equal(Decode(clean).Sink.Pixels, sink.Pixels);
    }

    [Fact]
    public void Remaining_mcus_skipped_after_end()
    {
        // Eight blocks in one row, restart interval 4, but the first interval holds only two blocks before RST0.
        short[][] blocks = Blocks(8);
        byte[] file = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC0, 8, 64, 8, (1, 1, 1, 0))
            .Dht(0, 0, Dc)
            .Dht(1, 0, Ac)
            .Dri(4)
            .Sos([(1, 0, 0)])
            .HuffmanBlocks(Dc, Ac, blocks[0], blocks[1])
            .Raw(0xFF, 0xD0)
            .HuffmanBlocks(Dc, Ac, blocks[4], blocks[5], blocks[6], blocks[7])
            .Eoi()
            .ToArray();

        (ArraySink sink, JpegDecodeState state) = DecodeScan(file);

        // Zero bits would decode to AC coefficients of -1 with the standard tables (code 00 is run 0, size 1).
        Assert.All(sink.Block(0, 0, 3).ToArray(), c => Assert.Equal(0, c));
        Assert.Equal(blocks[0][0], sink.Block(0, 0, 0)[0]);
        Assert.Equal(blocks[4][0], sink.Block(0, 0, 4)[0]);
        Assert.Equal(blocks[4][0] + blocks[5][0], sink.Block(0, 0, 5)[0]);
        Assert.Equal([CorruptData], state.Warnings.All.Select(w => w.Code));
    }

    [Fact]
    public void Missing_restart_marker_leaves_its_interval_empty()
    {
        // RST0 is gone: the next marker is RST1, one ahead, so libjpeg leaves it unread and the second interval reads as
        // empty (its first MCU from zero bits, the rest zero) before the third resumes after RST1.
        short[][] blocks = Blocks(6);
        byte[] file = new JpegStreamBuilder()
            .Soi()
            .Dqt(0)
            .Sof(0xC0, 8, 48, 8, (1, 1, 1, 0))
            .Dht(0, 0, Dc)
            .Dht(1, 0, Ac)
            .Dri(2)
            .Sos([(1, 0, 0)])
            .HuffmanBlocks(Dc, Ac, blocks[0], blocks[1])
            .HuffmanBlocks(Dc, Ac, blocks[2], blocks[3])
            .Raw(0xFF, 0xD1)
            .HuffmanBlocks(Dc, Ac, blocks[4], blocks[5])
            .Eoi()
            .ToArray();

        (ArraySink sink, JpegDecodeState state) = DecodeScan(file);

        Assert.Equal(blocks[1][1], sink.Block(0, 0, 1)[1]);
        Assert.Equal(-1, sink.Block(0, 0, 2)[1]);
        Assert.All(sink.Block(0, 0, 3).ToArray(), c => Assert.Equal(0, c));
        Assert.Equal(blocks[4][0], sink.Block(0, 0, 4)[0]);
        Assert.Equal(blocks[5][20], sink.Block(0, 0, 5)[HuffmanScanDecoder.NaturalOrder[20]]);
        Assert.Equal([CorruptData], state.Warnings.All.Select(w => w.Code));
    }

    private static (ArraySink Sink, JpegDecodeState State) DecodeScan(byte[] file)
    {
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(new JpegInput(file), DecodeLimits.Default, false, default);
        var sink = new ArraySink();
        var state = new JpegDecodeState(file, headers, sink);
        HuffmanScanDecoder.DecodeScan(headers.FirstScan, state, default);
        return (sink, state);
    }

    private static int IndexOfMarker(byte[] file, int from, byte marker)
    {
        for (int i = from; i < file.Length - 1; i++)
            if (file[i] == 0xFF && file[i + 1] == marker)
                return i;
        throw new InvalidOperationException($"no marker 0x{marker:X2}");
    }

    private static byte[] CommitCase(string id)
    {
        byte[] file = File.ReadAllBytes(VerificationAssets.Path($"conformance/jpeg/cases/{id}.jpg"));
        Assert.SkipWhen(
            file.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8),
            "the conformance/jpeg LFS objects are not fetched"
        );
        return file;
    }

    private sealed class PixelSink : IPixelSink
    {
        public ImageHeader? Header { get; private set; }
        public List<byte> Pixels { get; } = [];
        public int Rows { get; private set; }

        public void Begin(ImageHeader header) => Header = header;

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Assert.Equal(Rows, y);
            int rowBytes = Header!.Format.MinStride(0, Header.Extent.Width);
            for (int r = 0; r < rowCount; r++)
                Pixels.AddRange(rows.Slice(r * stride, rowBytes));
            Rows += rowCount;
        }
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
    }
}
