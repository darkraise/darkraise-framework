using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class WicDecodeToSinkTests
{
    [Fact]
    public void DecodeToSink_PassesSourceOrderRows_AndTheOrientation()
    {
        using var factory = new WicFactory();
        var size = new SizeI(40, 24);
        byte[] pixels = SyntheticImage.Bgra8(40, 24, seed: 7);
        byte[] jpeg = new WicEncoder(factory).EncodeWithOrientation(pixels, size, TileFormat.Bgra8, Wic.ContainerFormatJpeg, 6);

        var sink = new MemoryRasterSink();
        int frames = new WicDecoder(factory).DecodeToSink(jpeg, sink, CancellationToken.None, out _);

        Assert.Equal(1, frames);
        Assert.Equal(6, sink.ExifOrientation);
        Assert.Equal(size, sink.Size); // source order: the sink, not the decoder, transposes
        Assert.Equal(24, sink.RowsWritten);
    }
}
