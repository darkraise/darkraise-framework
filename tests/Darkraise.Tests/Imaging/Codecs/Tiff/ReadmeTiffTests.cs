using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// A11: the README's TIFF sample is this test's code and runs.
public sealed class ReadmeTiffTests
{
    [Fact]
    public void Decoding_and_encoding_sample()
    {
        ReadmeResamplingColourTests.AssertTheReadmeShows("## TIFF", "tiff", "Codecs/Tiff/ReadmeTiffTests.cs");
        byte[] stored = [.. Enumerable.Range(0, 45).Select(i => (byte)(i * 5))];
        var file = new TiffTestFile();
        file.Add(file.Page(6, 4));
        file.Add(file.Page(3, 5, samples: 3, photometric: 2)).Strip(stored);
        byte[] tiff = file.Build();
        // README:tiff
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(tiff);
        ImageInfo info = registry.Identify(source);
        using var sink = new BufferSink();
        registry.Decode(source, new DecodeRequest { Frame = (info.FrameCount ?? 1) - 1 }, sink);
        using PixelBuffer lastPage = sink.TakeBuffer();

        using var output = new MemoryStream();
        var deflate = new TiffEncoderOptions { Compression = TiffCompression.Zip };
        registry.Encode("tiff", [new EncodeFrame(lastPage)], output, deflate);
        // README:end

        Assert.Equal(("tiff", 2), (info.FormatId, info.FrameCount));
        Assert.Equal((3, 5, PixelFormat.Rgb8), (lastPage.Width, lastPage.Height, lastPage.Format));
        using IByteSource encoded = ByteSource.FromMemory(output.ToArray());
        using var again = new BufferSink();
        registry.Decode(encoded, new DecodeRequest(), again);
        using PixelBuffer back = again.TakeBuffer();
        for (int y = 0; y < 5; y++)
        {
            Assert.Equal(stored.AsSpan(y * 9, 9).ToArray(), lastPage.GetRow(0, y)[..9].ToArray());
            Assert.Equal(lastPage.GetRow(0, y)[..9].ToArray(), back.GetRow(0, y)[..9].ToArray());
        }
    }
}
