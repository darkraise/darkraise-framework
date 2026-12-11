using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class DefaultDecodeFramesTests
{
    private static readonly byte[] Rows = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

    [Fact]
    public void StillCodec_DeliversFrameZeroWithZeroDelay()
    {
        var codec = new FakeCodec(CodecCapabilities.Decode);
        var sink = new RecordingFrameSink(accept: true);

        var info = ((IImageCodec)codec).DecodeFrames(Source(), new DecodeRequest(), sink, CancellationToken.None);

        Assert.Equal([(0, TimeSpan.Zero)], sink.Begun);
        Assert.Equal(Rows, sink.Pixels.Written);
        Assert.Equal(1, codec.Decodes);
        Assert.Equal(FakeCodec.DecodeInfo, info);
    }

    [Fact]
    public void StillCodec_SinkDeclinesFrameZero_ReturnsIdentify()
    {
        var codec = new FakeCodec(CodecCapabilities.Decode);
        var sink = new RecordingFrameSink(accept: false);

        var info = ((IImageCodec)codec).DecodeFrames(Source(), new DecodeRequest(), sink, CancellationToken.None);

        Assert.Equal([(0, TimeSpan.Zero)], sink.Begun);
        Assert.Equal(0, codec.Decodes);
        Assert.Equal(FakeCodec.IdentifyInfo, info);
    }

    [Fact]
    public void MultiFrameCodecWithoutOverride_Throws()
    {
        var codec = new FakeCodec(CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode);
        var sink = new RecordingFrameSink(accept: true);

        Assert.Throws<NotSupportedException>(() =>
            ((IImageCodec)codec).DecodeFrames(Source(), new DecodeRequest(), sink, CancellationToken.None)
        );
        Assert.Empty(sink.Begun);
        Assert.Equal(0, codec.Decodes);
    }

    private static IByteSource Source() => ByteSource.FromMemory(new byte[] { 0 });

    private sealed class RecordingPixelSink : IPixelSink
    {
        public List<byte> Written { get; } = [];

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            for (int r = 0; r < rowCount; r++)
                Written.AddRange(rows.Slice(r * stride, 8).ToArray());
        }
    }

    private sealed class RecordingFrameSink(bool accept) : IFrameSink
    {
        public List<(int Index, TimeSpan Delay)> Begun { get; } = [];
        public RecordingPixelSink Pixels { get; } = new();

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Begun.Add((index, delay));
            return accept ? Pixels : null;
        }
    }

    private sealed class FakeCodec(CodecCapabilities capabilities) : IImageCodec
    {
        public static readonly ImageInfo IdentifyInfo = Info(warnings: []);
        public static readonly ImageInfo DecodeInfo = Info(warnings: [new DecodeWarning("fake.recovered", "recovered")]);

        public int Decodes { get; private set; }

        public ImageFormatInfo Format { get; } = new("fake", "Fake", ["image/x-fake"], [".fake"]);
        public CodecCapabilities Capabilities => capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => [];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 1;

        public bool Sniff(ReadOnlySpan<byte> header) => true;

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) => IdentifyInfo;

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            Decodes++;
            var size = new SizeI(2, 2);
            sink.Begin(new ImageHeader(size, PixelFormat.Rgba8, 1, null, new RectI(0, 0, 2, 2)));
            sink.WriteRows(0, 0, 2, Rows, 8);
            return DecodeInfo;
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        private static ImageInfo Info(IReadOnlyList<DecodeWarning> warnings) =>
            new()
            {
                FormatId = "fake",
                Width = 2,
                Height = 2,
                PixelFormat = PixelFormat.Rgba8,
                BitsPerSample = 8,
                FrameCount = 5,
                Warnings = warnings,
            };
    }
}
