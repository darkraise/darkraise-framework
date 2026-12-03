using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Dct;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class JpegOutputStageTests
{
    // Coefficients for one block, in natural order, given its component, block row and block column.
    private delegate short[]? BlockSource(int component, int blockRow, int blockColumn);

    private static JpegHeaders Headers(int width, int height, params (int Id, int H, int V, int Q)[] components) =>
        JpegMarkerReader.ReadHeaders(
            new JpegInput(
                new JpegStreamBuilder()
                    .Soi()
                    .Dqt(0)
                    .Sof(0xC0, 8, width, height, components)
                    .Sos([.. components.Select(c => (c.Id, 0, 0))])
                    .Eoi()
                    .ToArray()
            ),
            DecodeLimits.Default,
            stopAtFirstSos: true,
            CancellationToken.None
        );

    // Fills every block in interleaved MCU order, as a single-scan decode does, and runs the output stage.
    private static RecordingSink Run(
        JpegHeaders headers,
        BlockSource source,
        RecordingSink? sink = null,
        CancellationToken ct = default
    )
    {
        JpegFrame frame = headers.Frame;
        sink ??= new RecordingSink();
        var stage = new JpegOutputStage(frame, JpegColorSpaceRules.Resolve(headers), JpegScalePlan.Full(frame), sink);
        JpegCoefficientStore store = null!;
        store = new JpegCoefficientStore(frame, headers.QuantTables, row => stage.EmitMcuRow(store, row, ct));
        for (int mcuRow = 0; mcuRow < frame.McuRows; mcuRow++)
        for (int mcuColumn = 0; mcuColumn < frame.McusPerLine; mcuColumn++)
            foreach (JpegComponent component in frame.Components)
                for (int y = 0; y < component.V; y++)
                for (int x = 0; x < component.H; x++)
                {
                    int blockRow = (mcuRow * component.V) + y,
                        blockColumn = (mcuColumn * component.H) + x;
                    Span<short> block = store.Block(component.Index, blockRow, blockColumn);
                    source(component.Index, blockRow, blockColumn)?.CopyTo(block);
                }
        store.Finish();
        return sink;
    }

    private static short[] Dc(int value)
    {
        var block = new short[64];
        block[0] = (short)value;
        return block;
    }

    // The 8x8 samples of a block with all-ones quantization, through the IDCT under test's kernel.
    private static byte[] Idct(short[] block)
    {
        var samples = new byte[64];
        short[] ones = [.. Enumerable.Repeat((short)1, 64)];
        JpegIdct.Islow8x8(block, ones, samples, 8);
        return samples;
    }

    [Fact]
    public void Gray_dc_block()
    {
        JpegHeaders headers = Headers(8, 8, (1, 1, 1, 0));

        RecordingSink sink = Run(headers, (_, _, _) => Dc(80));

        Assert.Equal([(0, 8)], sink.Bands);
        Assert.Equal(8, sink.Stride);
        Assert.Equal(Idct(Dc(80)), sink.Pixels);
        Assert.All(sink.Pixels, p => Assert.Equal(138, p));
    }

    [Fact]
    public void Ycc_444_to_rgb()
    {
        JpegHeaders headers = Headers(8, 8, (1, 1, 1, 0), (2, 1, 1, 0), (3, 1, 1, 0));
        Assert.Equal(JpegColorSpace.YCbCr, JpegColorSpaceRules.Resolve(headers));

        // DC d gives sample 128 + d / 8: Y 128, Cb 128, Cr 200.
        RecordingSink sink = Run(headers, (c, _, _) => Dc(c == 2 ? 576 : 0));

        var expected = new byte[3];
        JpegColor.YCbCrToRgb([128], [128], [200], expected, 1, RgbLayout.Rgb);
        Assert.Equal(8 * 3, sink.Stride);
        for (int i = 0; i < 64; i++)
            Assert.Equal(expected, sink.Pixels[(3 * i)..((3 * i) + 3)]);
    }

    [Fact]
    public void H2v2_fancy_uses_context_rows()
    {
        // 4:2:0, 32x32: two MCU rows, chroma 16x16 in 2x2 blocks. A vertical cosine makes chroma differ row by row, and
        // a different DC per chroma block row makes row 7 (first MCU row) differ from row 8 (second).
        JpegHeaders headers = Headers(32, 32, (1, 2, 2, 0), (2, 1, 1, 0), (3, 1, 1, 0));
        short[] Chroma(int component, int blockRow)
        {
            short[] block = Dc((component == 1 ? 80 : -120) + (blockRow * 200));
            block[8] = (short)(component == 1 ? 60 : -45);
            return block;
        }
        short[] luma = Dc(-40);
        luma[1] = 30;

        RecordingSink sink = Run(headers, (c, blockRow, _) => c == 0 ? luma : Chroma(c, blockRow));

        // The chroma planes and the luma rows, from the kernels.
        byte[][] cbRows = ChromaRows(Chroma(1, 0), Chroma(1, 1));
        byte[][] crRows = ChromaRows(Chroma(2, 0), Chroma(2, 1));
        byte[] lumaBlock = Idct(luma);
        byte[] LumaRow(int y) => [.. Enumerable.Range(0, 32).Select(x => lumaBlock[((y % 8) * 8) + (x % 8)])];
        byte[] Row(int y, int nearer, int further)
        {
            var cb = new byte[32];
            var cr = new byte[32];
            JpegResample.UpsampleH2V2Fancy(cbRows[nearer], cbRows[further], 16, cb);
            JpegResample.UpsampleH2V2Fancy(crRows[nearer], crRows[further], 16, cr);
            var rgb = new byte[96];
            JpegColor.YCbCrToRgb(LumaRow(y), cb, cr, rgb, 32, RgbLayout.Rgb);
            return rgb;
        }

        Assert.Equal([(0, 16), (16, 16)], sink.Bands);
        Assert.Equal(Row(15, 7, 8), sink.Row(15));
        Assert.Equal(Row(16, 8, 7), sink.Row(16));
        Assert.NotEqual(Row(15, 7, 7), sink.Row(15));
        Assert.NotEqual(Row(16, 8, 8), sink.Row(16));
        // The first and last rows repeat the edge sample row.
        Assert.Equal(Row(0, 0, 0), sink.Row(0));
        Assert.Equal(Row(31, 15, 15), sink.Row(31));
    }

    // The 16 sample rows of a chroma column of two blocks, each 16 samples wide (both block columns alike).
    private static byte[][] ChromaRows(short[] top, short[] bottom)
    {
        byte[] a = Idct(top),
            b = Idct(bottom);
        return
        [
            .. Enumerable
                .Range(0, 16)
                .Select(r =>
                {
                    byte[] block = r < 8 ? a : b;
                    return Enumerable.Range(0, 16).Select(x => block[((r % 8) * 8) + (x % 8)]).ToArray();
                }),
        ];
    }

    [Fact]
    public void Odd_size_cropped()
    {
        JpegHeaders headers = Headers(17, 9, (1, 2, 2, 0), (2, 1, 1, 0), (3, 1, 1, 0));

        RecordingSink sink = Run(headers, (_, _, _) => Dc(16));

        Assert.Equal([(0, 9)], sink.Bands);
        Assert.Equal(17 * 3, sink.Stride);
        Assert.Equal(9 * 17 * 3, sink.Pixels.Length);
    }

    [Fact]
    public void Bands_of_one_mcu_row()
    {
        JpegHeaders headers = Headers(16, 32, (1, 2, 2, 0), (2, 1, 1, 0), (3, 1, 1, 0));

        RecordingSink sink = Run(headers, (_, _, _) => null);

        Assert.Equal([(0, 16), (16, 16)], sink.Bands);
    }

    [Fact]
    public void Cancels_in_output_pass()
    {
        JpegHeaders headers = Headers(16, 32, (1, 2, 2, 0), (2, 1, 1, 0), (3, 1, 1, 0));
        using var cts = new CancellationTokenSource();
        var sink = new RecordingSink { OnWrite = cts.Cancel };
        var stages = new List<string>();
        JpegTestHooks.OnMcuRow = stages.Add;
        try
        {
            Assert.Throws<OperationCanceledException>(() => Run(headers, (_, _, _) => null, sink, cts.Token));
        }
        finally
        {
            JpegTestHooks.OnMcuRow = null;
        }

        Assert.Equal([(0, 16)], sink.Bands);
        Assert.Equal(["output"], stages);
    }

    private sealed class RecordingSink : IPixelSink
    {
        private readonly List<byte> _pixels = [];

        public List<(int Y, int Count)> Bands { get; } = [];
        public int Stride { get; private set; }
        public byte[] Pixels => [.. _pixels];
        public Action? OnWrite { get; init; }

        public byte[] Row(int y) => Pixels[(y * Stride)..((y + 1) * Stride)];

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Assert.Equal(0, plane);
            Assert.Equal(_pixels.Count, y * stride);
            Bands.Add((y, rowCount));
            Stride = stride;
            for (int r = 0; r < rowCount; r++)
                _pixels.AddRange(rows.Slice(r * stride, stride));
            OnWrite?.Invoke();
        }
    }
}
