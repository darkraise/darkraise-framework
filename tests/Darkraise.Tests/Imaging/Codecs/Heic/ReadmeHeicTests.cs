using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// A9 and D16: the README's HEIC samples are these tests' code and run.
public sealed class ReadmeHeicTests
{
    [Fact]
    public void Decoding_sample()
    {
        ReadmeResamplingColourTests.AssertTheReadmeShows("## HEIC", "heic", "Codecs/Heic/ReadmeHeicTests.cs");
        byte[] heic = HeicCorpus.File(HeicCorpus.Row("alpha-depth"));
        // README:heic
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(heic);
        using var sink = new BufferSink();
        ImageInfo info = registry.Decode(source, new DecodeRequest(), sink);
        using PixelBuffer image = sink.TakeBuffer();

        var codec = new HeicCodec();
        var auxiliary = codec.GetAuxiliaryImages(source, DecodeLimits.Default, CancellationToken.None);
        HeicAuxiliaryImage depth = auxiliary.First(a => a.Kind == HeicAuxiliaryKind.Depth);
        using var depthSink = new BufferSink();
        codec.DecodeAuxiliary(source, depth.Index, new DecodeRequest(), depthSink, CancellationToken.None);
        using PixelBuffer depthMap = depthSink.TakeBuffer();
        // README:end

        Assert.Equal("heic", info.FormatId);
        Assert.Equal((info.Width, info.Height, PixelFormat.Rgba8), (image.Width, image.Height, image.Format));
        Assert.Equal((depth.Width, depth.Height), (depthMap.Width, depthMap.Height));
        Assert.Equal(PixelFormat.Gray8, depthMap.Format);
    }

    [Fact]
    public void Encoding_sample()
    {
        ReadmeResamplingColourTests.AssertTheReadmeShows("### HEIC encoding", "heic-encode", "Codecs/Heic/ReadmeHeicTests.cs");
        using PixelBuffer image = PixelBuffer.Allocate(40, 24, PixelFormat.Rgb8);
        byte[] exif = PngQa.ExifWithOrientation(1);
        // README:heic-encode
        using var heic = new MemoryStream();
        var options = new HeicEncoderOptions
        {
            Quality = 60,
            Metadata = new ImageMetadata { Exif = exif },
        };
        CodecRegistry.CreateDefault().Encode("heic", [new EncodeFrame(image)], heic, options);
        // README:end

        ImageInfo info = CodecRegistry.CreateDefault().Identify(ByteSource.FromMemory(heic.ToArray()));
        Assert.Equal(("heic", 40, 24), (info.FormatId, info.Width, info.Height));
        Assert.Equal(exif, info.Exif);
    }
}
