using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class ScaledDecodeTests
{
    private static readonly JpegHuffmanSpec Dc = JpegHuffmanSpec.DcLuminance;
    private static readonly JpegHuffmanSpec Ac = JpegHuffmanSpec.AcLuminance;

    // 100x60 at 4:2:0: 7 by 4 MCUs of four luma and two chroma blocks, every coefficient 0.
    private static readonly byte[] File = new JpegStreamBuilder()
        .Soi()
        .Dqt(0)
        .Sof(0xC0, 8, 100, 60, (1, 2, 2, 0), (2, 1, 1, 0), (3, 1, 1, 0))
        .Dht(0, 0, Dc)
        .Dht(1, 0, Ac)
        .Sos([(1, 0, 0), (2, 0, 0), (3, 0, 0)])
        .HuffmanBlocks(Dc, Ac, [.. Enumerable.Range(0, 7 * 4 * 6).Select(_ => new short[64])])
        .Eoi()
        .ToArray();

    [Theory]
    [InlineData(13, 8, 13, 8)]
    [InlineData(14, 8, 25, 15)]
    [InlineData(50, 30, 50, 30)]
    [InlineData(51, 30, 100, 60)]
    [InlineData(50, 31, 100, 60)]
    [InlineData(0, 0, 100, 60)]
    public void Picks_largest_denominator(int targetWidth, int targetHeight, int width, int height)
    {
        var request = new DecodeRequest { TargetSize = targetWidth == 0 ? null : new SizeI(targetWidth, targetHeight) };
        var sink = new CountingSink();

        ImageInfo info = new JpegCodec().Decode(ByteSource.FromMemory(File), request, sink, default);

        Assert.Equal(new SizeI(width, height), sink.Header!.Size);
        Assert.Equal(new RectI(0, 0, width, height), sink.Header.Extent);
        Assert.Equal(height, sink.Rows);
        Assert.Equal(width * 3, sink.RowBytes);
        Assert.Equal((100, 60), (info.Width, info.Height));
    }

    [Fact]
    public void Region_and_TargetSize_throw()
    {
        var request = new DecodeRequest { Region = new RectI(0, 0, 8, 8), TargetSize = new SizeI(8, 8) };

        Assert.Throws<ArgumentException>(() =>
            new JpegCodec().Decode(ByteSource.FromMemory(File), request, new CountingSink(), default)
        );
    }

    [Fact]
    public void Chroma_idct_size_follows_jdmaster()
    {
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(
            new JpegInput(File),
            DecodeLimits.Default,
            stopAtFirstSos: true,
            CancellationToken.None
        );
        JpegFrame frame = headers.Frame;

        var stage = new JpegOutputStage(
            frame,
            JpegColorSpaceRules.Resolve(headers),
            JpegScalePlan.For(frame, new SizeI(50, 30)),
            new CountingSink()
        );

        // Chroma at the 8x8 IDCT is already at the output size, where the 4x4 IDCT would leave it for H2V2 upsampling.
        Assert.Equal([4, 8, 8], stage.ComponentIdctSizes);
        Assert.Equal(
            [JpegOutputStage.Upsampling.None, JpegOutputStage.Upsampling.None, JpegOutputStage.Upsampling.None],
            stage.ComponentUpsampling
        );
    }

    [Fact]
    public void Eighth_scale_has_no_fancy_upsampling()
    {
        // jdsample.c: do_fancy is off when min_DCT_scaled_size is 1, and jdmaster.c leaves every IDCT size at 1 here.
        JpegHeaders headers = JpegMarkerReader.ReadHeaders(
            new JpegInput(File),
            DecodeLimits.Default,
            stopAtFirstSos: true,
            CancellationToken.None
        );
        JpegFrame frame = headers.Frame;

        var stage = new JpegOutputStage(
            frame,
            JpegColorSpaceRules.Resolve(headers),
            JpegScalePlan.For(frame, new SizeI(13, 8)),
            new CountingSink()
        );

        Assert.Equal([1, 2, 2], stage.ComponentIdctSizes);
        Assert.Equal(
            [JpegOutputStage.Upsampling.None, JpegOutputStage.Upsampling.None, JpegOutputStage.Upsampling.None],
            stage.ComponentUpsampling
        );
    }

    private sealed class CountingSink : IPixelSink
    {
        public ImageHeader? Header { get; private set; }
        public int Rows { get; private set; }
        public int RowBytes { get; private set; }

        public void Begin(ImageHeader header) => Header = header;

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Assert.Equal(Rows, y);
            Rows += rowCount;
            RowBytes = stride;
        }
    }
}
