using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

public sealed class PngTests
{
    [Fact]
    public void Encode_Decode_RoundTrips8BitRgba()
    {
        var src = PixelBuffer.Allocate(3, 2, channels: 4, BitDepth.Eight);
        src.SetSample(2, 1, 0, 10);
        src.SetSample(2, 1, 1, 20);
        src.SetSample(2, 1, 2, 30);
        src.SetSample(2, 1, 3, 200);
        var path = Path.Combine(Path.GetTempPath(), $"png8_{Guid.NewGuid():N}.png");
        Png.Encode(src, path);
        var back = Png.Decode(path);
        File.Delete(path);
        Assert.Equal(
            (3, 2, 4, BitDepth.Eight),
            (back.Width, back.Height, back.Channels, back.Depth)
        );
        int[] expected = [10, 20, 30, 200];
        int[] actual =
        [
            back.SampleAt(2, 1, 0),
            back.SampleAt(2, 1, 1),
            back.SampleAt(2, 1, 2),
            back.SampleAt(2, 1, 3),
        ];
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Encode_Decode_RoundTrips16BitFullRange()
    {
        var src = PixelBuffer.Allocate(2, 1, channels: 4, BitDepth.Sixteen);
        src.SetSample(1, 0, 0, 65535);
        src.SetSample(1, 0, 1, 40000);
        var path = Path.Combine(Path.GetTempPath(), $"png16_{Guid.NewGuid():N}.png");
        Png.Encode(src, path);
        var back = Png.Decode(path);
        File.Delete(path);
        Assert.Equal(BitDepth.Sixteen, back.Depth);
        Assert.Equal(65535, back.SampleAt(1, 0, 0));
        Assert.Equal(40000, back.SampleAt(1, 0, 1));
    }
}
