using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// A9 and D16: the README's HEIC sample is this test's code and runs.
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
}
