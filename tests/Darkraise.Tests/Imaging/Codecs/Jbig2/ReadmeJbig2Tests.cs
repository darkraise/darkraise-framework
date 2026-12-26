using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// The README's JBIG2 sample is this test's code and runs.
public sealed class ReadmeJbig2Tests
{
    [Fact]
    public void Decoding_sample()
    {
        ReadmeResamplingColourTests.AssertTheReadmeShows("## JBIG2", "jbig2", "Codecs/Jbig2/ReadmeJbig2Tests.cs");
        byte[] jbig2 = Jbig2TestStream.Case("suite-annex-h.jb2");
        // README:jbig2
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(jbig2);
        int pages = registry.Identify(source).FrameCount ?? 1;
        using PixelBuffer lastPage = registry.DecodeToBuffer(source, pages - 1);
        // README:end

        Assert.Equal(3, pages);
        Assert.Equal((37, 8), (lastPage.Width, lastPage.Height));
    }
}
