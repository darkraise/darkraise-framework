using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class FixtureRawDecoderTests
{
    [Fact]
    public void AStandIn_DecodesToTheSyntheticImageAndTheFixtureCamera()
    {
        var decoder = new FixtureRawDecoder();
        using var sink = new BufferSink();

        var camera = decoder.DecodeCameraSpace(FixtureRawDecoder.StandIn("x"), sink, TestContext.Current.CancellationToken);
        using PixelBuffer pixels = sink.TakeBuffer();

        Assert.Equal(FixtureRawDecoder.PixelSize, new SizeI(pixels.Width, pixels.Height));
        Assert.Equal(PixelFormat.Bgra16, pixels.Format);
        Assert.Equal(ushort.MaxValue, MemoryMarshal.Cast<byte, ushort>(pixels.GetRow(0, 399))[(599 * 4) + 3]);
        Assert.Equal("ILCE-6400", camera.Model);
        Assert.Equal(1, decoder.CameraSpaceDecodes);
    }

    [Fact]
    public void AnythingElse_IsARawDecodeFailure() =>
        Assert.Throws<RawDecodeException>(() => new FixtureRawDecoder().ReadCameraColor([0x7F, 0x7F]));
}
