using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Verification;

public sealed class PixelBufferTests
{
    [Fact]
    public void Allocate_ComputesStride_AndRoundTripsSamples()
    {
        var buf = PixelBuffer.Allocate(4, 2, channels: 4, BitDepth.Eight);
        Assert.Equal(4 * 4, buf.Stride);
        buf.SetSample(3, 1, c: 2, value: 200);
        Assert.Equal(200, buf.SampleAt(3, 1, c: 2));
    }

    [Fact]
    public void SixteenBit_RoundTripsFullRange()
    {
        var buf = PixelBuffer.Allocate(2, 2, channels: 1, BitDepth.Sixteen);
        buf.SetSample(1, 1, c: 0, value: 65535);
        Assert.Equal(65535, buf.SampleAt(1, 1, c: 0));
        Assert.Equal(2 * 2, buf.Stride); // 2 samples/row * 1 channel * 2 bytes
    }
}
