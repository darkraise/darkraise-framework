using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// WebPCodec.Encode's entry: the checks of spec §5 Errors, made before a byte is written, and the capabilities.
public sealed class WebPEncodeEntryTests
{
    private const long MaxDelayMs = 16_777_215;

    [Theory]
    [InlineData("an empty sequence")]
    [InlineData("a second frame of another size")]
    [InlineData("a second frame of another format")]
    [InlineData("a Gray8 frame")]
    [InlineData("a side of 16,384")]
    [InlineData("a height of 16,384")]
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
            "a height of 16,384" => [Frame(1, 16_384)],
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
            new WebPCodec().Encode(frames, output, new WebPEncoderOptions(), CancellationToken.None);
            WebPListing listing = WebPTestReader.List(output.ToArray());
            Assert.Equal((16_383, 1, "VP8 "), (listing.CanvasWidth, listing.CanvasHeight, listing.Chunks.Single().FourCc));
        }
        finally
        {
            Dispose(frames);
        }
    }

    [Fact]
    public void A_height_of_16_383_is_accepted()
    {
        List<EncodeFrame> frames = [Frame(1, 16_383)];
        try
        {
            using var output = new MemoryStream();
            new WebPCodec().Encode(frames, output, new WebPEncoderOptions(), CancellationToken.None);
            WebPListing listing = WebPTestReader.List(output.ToArray());
            Assert.Equal((1, 16_383), (listing.CanvasWidth, listing.CanvasHeight));
        }
        finally
        {
            Dispose(frames);
        }
    }

    // The start times are summed in an int that wraps past 2^31 ms, as libwebp's are; WebPAnimEncoderAdd takes each
    // duration as the unsigned difference, so 130 frames at the largest delay keep it.
    [Fact]
    public void Delays_summing_past_int_max_are_kept()
    {
        List<EncodeFrame> frames =
        [
            .. Enumerable.Range(0, 130).Select(k => Frame(1, 1, delayMs: MaxDelayMs, fill: (byte)(k % 2 * 100))),
        ];
        try
        {
            using var output = new MemoryStream();
            new WebPCodec().Encode(frames, output, new WebPEncoderOptions { Lossless = true }, CancellationToken.None);
            using var file = Darkraise.IO.ByteSource.FromMemory(output.ToArray());
            ImageInfo info = new WebPCodec().Identify(file, DecodeLimits.Default, CancellationToken.None);
            Assert.Equal(130, info.FrameCount);
            Assert.All(info.Animation!.FrameDelays, d => Assert.Equal(MaxDelayMs, (long)d.TotalMilliseconds));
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
            codec.Encode(frames, output, new WebPEncoderOptions { Lossless = true }, CancellationToken.None);
            WebPListing listing = WebPTestReader.List(output.ToArray());
            Assert.Equal(0, listing.LoopCount);
            Assert.Equal(2, listing.Frames.Count);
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
