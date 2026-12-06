using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// WebPCodec.Encode's entry: the checks of spec §5 Errors, made before a byte is written, and the dispatch to the
// encode paths, each naming the task that ports it until it lands.
public sealed class WebPEncodeEntryTests
{
    private const long MaxDelayMs = 16_777_215;

    [Theory]
    [InlineData("an empty sequence")]
    [InlineData("a second frame of another size")]
    [InlineData("a second frame of another format")]
    [InlineData("a Gray8 frame")]
    [InlineData("a side of 16,384")]
    [InlineData("a delay of -1 ms")]
    [InlineData("a delay of 16,777,216 ms")]
    public void Refusals_write_nothing(string refusal)
    {
        List<EncodeFrame> frames = refusal switch
        {
            "an empty sequence" => [],
            "a second frame of another size" => [Frame(4, 4), Frame(5, 4)],
            "a second frame of another format" => [Frame(4, 4), Frame(4, 4, PixelFormat.Bgra8)],
            "a Gray8 frame" => [Frame(4, 4, PixelFormat.Gray8)],
            "a side of 16,384" => [Frame(16_384, 1)],
            "a delay of -1 ms" => [Frame(4, 4, delayMs: -1)],
            "a delay of 16,777,216 ms" => [Frame(4, 4, delayMs: MaxDelayMs + 1)],
            _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, null),
        };
        try
        {
            using var output = new MemoryStream();
            Assert.Throws<ArgumentException>(() =>
                new WebPCodec().Encode(frames, output, new WebPEncoderOptions(), CancellationToken.None)
            );
            Assert.Equal(0, output.Length);
        }
        finally
        {
            Dispose(frames);
        }
    }

    [Fact]
    public void Bounds_are_accepted()
    {
        List<EncodeFrame> frames = [Frame(16_383, 1, delayMs: MaxDelayMs)];
        try
        {
            using var output = new MemoryStream();
            var thrown = Assert.Throws<NotSupportedException>(() =>
                new WebPCodec().Encode(frames, output, new WebPEncoderOptions(), CancellationToken.None)
            );
            Assert.Equal("WebP lossy encode lands in Task 25", thrown.Message);
            Assert.Equal(0, output.Length);
        }
        finally
        {
            Dispose(frames);
        }
    }

    [Fact]
    public void Capabilities_and_formats()
    {
        var codec = new WebPCodec();

        Assert.Equal(CodecCapabilities.Encode, codec.Capabilities & CodecCapabilities.Encode);
        Assert.Equal(CodecCapabilities.MultiFrameEncode, codec.Capabilities & CodecCapabilities.MultiFrameEncode);
        Assert.Equal([PixelFormat.Bgra8, PixelFormat.Rgba8], codec.EncodeFormats);

        List<EncodeFrame> frames = [Frame(4, 4, fill: 10), Frame(4, 4, fill: 20)];
        try
        {
            using var output = new MemoryStream();
            var thrown = Assert.Throws<NotSupportedException>(() =>
                codec.Encode(frames, output, new WebPEncoderOptions(), CancellationToken.None)
            );
            Assert.Equal("WebP animation encode lands in Task 28", thrown.Message);
        }
        finally
        {
            Dispose(frames);
        }
    }

    // Two or more frames, then metadata, then lossless, then lossy with alpha below 255, then lossy.
    [Theory]
    [InlineData("metadata", false, 255, true, "WebP metadata encode lands in Task 27")]
    [InlineData("lossless", true, 255, false, "WebP lossless encode lands in Task 23")]
    [InlineData("lossless translucent", true, 128, false, "WebP lossless encode lands in Task 23")]
    [InlineData("lossy translucent", false, 254, false, "WebP alpha encode lands in Task 26")]
    [InlineData("lossy opaque", false, 255, false, "WebP lossy encode lands in Task 25")]
    public void Dispatch_names_the_unported_path(string path, bool lossless, int alpha, bool metadata, string message)
    {
        List<EncodeFrame> frames = [Frame(3, 2, PixelFormat.Bgra8, lastAlpha: (byte)alpha)];
        var options = new WebPEncoderOptions { Lossless = lossless, Metadata = metadata ? new ImageMetadata(Xmp: [0x3c]) : null };
        try
        {
            using var output = new MemoryStream();
            var thrown = Assert.Throws<NotSupportedException>(() =>
                new WebPCodec().Encode(frames, output, options, CancellationToken.None)
            );
            Assert.Equal(message, thrown.Message);
            _ = path;
        }
        finally
        {
            Dispose(frames);
        }
    }

    // A frame of one grey level, opaque except its last pixel's alpha.
    private static EncodeFrame Frame(
        int width,
        int height,
        PixelFormat? format = null,
        long delayMs = 100,
        byte fill = 50,
        byte lastAlpha = 255
    )
    {
        var buffer = EnginePixelBuffer.Allocate(width, height, format ?? PixelFormat.Rgba8);
        int channels = buffer.Format == PixelFormat.Gray8 ? 1 : 4;
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y)[..(width * channels)];
            row.Fill(fill);
            if (channels == 4)
                for (int x = 3; x < row.Length; x += 4)
                    row[x] = 255;
        }

        if (channels == 4)
            buffer.GetRow(0, height - 1)[(width * 4) - 1] = lastAlpha;
        return new EncodeFrame(buffer, TimeSpan.FromMilliseconds(delayMs));
    }

    private static void Dispose(List<EncodeFrame> frames)
    {
        foreach (EncodeFrame frame in frames)
            frame.Buffer.Dispose();
    }
}
