using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class FixtureRawDecoderTests
{
    [Fact]
    public void AStandIn_DecodesToTheSyntheticImageAndTheFixtureCamera()
    {
        var decoder = new FixtureRawDecoder();
        var sink = new MemoryRasterSink();

        var camera = decoder.DecodeCameraSpace(
            FixtureRawDecoder.StandIn("x"),
            sink,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(FixtureRawDecoder.PixelSize, sink.Size);
        Assert.Equal(TileFormat.Bgra16, sink.Format);
        Assert.Equal(ushort.MaxValue, sink.Pixel16At(599, 399)[3]);
        Assert.Equal("ILCE-6400", camera.Model);
        Assert.Equal(1, decoder.CameraSpaceDecodes);
    }

    [Fact]
    public void AnythingElse_IsARawDecodeFailure() =>
        Assert.Throws<RawDecodeException>(() =>
            new FixtureRawDecoder().ReadCameraColor([0x7F, 0x7F])
        );
}
