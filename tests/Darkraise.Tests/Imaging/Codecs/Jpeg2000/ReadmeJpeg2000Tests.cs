using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

// The README's JPEG 2000 sample is this test's code and runs.
public sealed class ReadmeJpeg2000Tests
{
    [Fact]
    public void Encoding_and_thumbnail_sample()
    {
        ReadmeResamplingColourTests.AssertTheReadmeShows("## JPEG 2000", "jpeg2000", "Codecs/Jpeg2000/ReadmeJpeg2000Tests.cs");
        using PixelBuffer picture = Jpeg2000EncodeTests.Picture(400, 300, PixelFormat.Rgb8);
        // README:jpeg2000
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var output = new MemoryStream();
        var tenToOne = new Jpeg2000EncoderOptions { CompressionRatios = [40, 10] };
        registry.Encode("jpeg2000", [new EncodeFrame(picture)], output, tenToOne);

        using IByteSource source = ByteSource.FromMemory(output.ToArray());
        using var sink = new BufferSink();
        registry.Decode(source, new DecodeRequest { TargetSize = new SizeI(100, 75) }, sink);
        using PixelBuffer thumbnail = sink.TakeBuffer();
        // README:end

        Assert.InRange(output.Length, 400 * 300 * 3 / 11, 400 * 300 * 3 / 10);
        Assert.Equal((100, 75, PixelFormat.Rgb8), (thumbnail.Width, thumbnail.Height, thumbnail.Format));
    }
}
