using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs;

// What every codec of the default registry does with a request when it is called directly.
public sealed class DecodeRequestContractTests
{
    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Decoders() =>
        [
            .. Registry
                .Codecs.Where(codec => codec.Capabilities.HasFlag(CodecCapabilities.Decode))
                .Select(codec => codec.Format.Id),
        ];

    // JBIG2 has no encoder here to make a file with; its region tests are in Jbig2CodecTests.
    public static TheoryData<string> Encoders() =>
        [
            .. Registry
                .Codecs.Where(codec => codec.Capabilities.HasFlag(CodecCapabilities.Decode | CodecCapabilities.Encode))
                .Select(codec => codec.Format.Id),
        ];

    [Theory]
    [MemberData(nameof(Decoders))]
    public void A_region_beside_a_target_size_is_refused(string id)
    {
        IImageCodec codec = Codec(id);
        var request = new DecodeRequest { Region = new RectI(0, 0, 8, 8), TargetSize = new SizeI(8, 8) };
        using var source = ByteSource.FromMemory(new byte[64]);
        using var sink = new BufferSink();

        Assert.Throws<ArgumentException>(() => codec.Decode(source, request, sink, Ct));
        Assert.Throws<ArgumentException>(() => codec.DecodeFrames(source, request, new OneFrame(sink), Ct));
    }

    [Theory]
    [MemberData(nameof(Encoders))]
    public void DecodeFrames_delivers_the_region_alone(string id)
    {
        IImageCodec codec = Codec(id);
        byte[] file = Encode(codec);
        var region = new RectI(3, 5, 8, 6);
        using var source = ByteSource.FromMemory(file);
        using var whole = new BufferSink();
        codec.Decode(source, new DecodeRequest(), whole, Ct);
        using PixelBuffer full = whole.TakeBuffer();

        var cropped = new RecordingSink();
        codec.DecodeFrames(source, new DecodeRequest { Region = region }, new OneFrame(cropped), Ct);

        ImageHeader header = cropped.Header!;
        Assert.Equal((new SizeI(16, 16), region, full.Format), (header.Size, header.Extent, header.Format));
        int pixelBytes = full.Format.BytesPerPixel(0);
        for (int y = 0; y < region.Height; y++)
        {
            Assert.Equal(
                full.GetRow(0, region.Y + y).Slice(region.X * pixelBytes, region.Width * pixelBytes).ToArray(),
                cropped.Rows[y]
            );
        }
        Assert.Equal(region.Height, cropped.Rows.Count);
    }

    private static IImageCodec Codec(string id) => Registry.Codecs.First(codec => codec.Format.Id == id);

    private static byte[] Encode(IImageCodec codec)
    {
        PixelFormat format = codec.EncodeFormats.Contains(PixelFormat.Rgba8) ? PixelFormat.Rgba8 : codec.EncodeFormats[0];
        using PixelBuffer image = PixelBuffer.Allocate(16, 16, format);
        for (int y = 0; y < 16; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int i = 0; i < row.Length; i++)
                row[i] = (byte)(format.AlphaMode != AlphaMode.None && i % 4 == 3 ? 255 : (y * 13) + i);
        }
        using var output = new MemoryStream();
        codec.Encode([new EncodeFrame(image)], output, new EncoderOptions(), Ct);
        return output.ToArray();
    }

    private sealed class OneFrame(IPixelSink pixels) : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => index == 0 ? pixels : null;
    }

    private sealed class RecordingSink : IPixelSink
    {
        private int _rowBytes;

        public ImageHeader? Header { get; private set; }

        public SortedDictionary<int, byte[]> Rows { get; } = [];

        public void Begin(ImageHeader header)
        {
            Header = header;
            _rowBytes = header.Extent.Width * header.Format.BytesPerPixel(0);
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            for (int row = 0; row < rowCount; row++)
                Rows.Add(y + row, rows.Slice(row * stride, _rowBytes).ToArray());
        }
    }
}
