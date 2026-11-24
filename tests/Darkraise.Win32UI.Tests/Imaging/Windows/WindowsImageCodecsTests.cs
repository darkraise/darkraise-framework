using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Windows;

public sealed class WindowsImageCodecsTests
{
    private static readonly SizeI Size = new(40, 24);

    [Fact]
    public void Formats_AreJpegTiffGif_ForDecode_AndJpegTiff_ForEncode()
    {
        using var codecs = new WindowsImageCodecs();
        Assert.True(codecs.DecodeFormats.SetEquals([FileFormat.Jpeg, FileFormat.Tiff, FileFormat.Gif]));
        Assert.True(codecs.EncodeFormats.SetEquals([FileFormat.Jpeg, FileFormat.Tiff]));
    }

    [Fact]
    public void EncodeJpeg_IsByteIdentical_ToWicEncoder()
    {
        using var codecs = new WindowsImageCodecs();
        using var factory = new WicFactory();
        byte[] pixels = SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 11);

        byte[] viaBackend = codecs.EncodeJpeg(pixels, Size, 85, ChromaSubsampling.Y420, MetadataCarry.None);
        byte[] direct = new WicEncoder(factory).EncodeJpeg(pixels, Size, 85, ChromaSubsampling.Y420);

        Assert.Equal(direct, viaBackend);
    }

    [Fact]
    public void Decode_Jpeg_ReportsOneFrame_AndWritesEveryRow()
    {
        using var codecs = new WindowsImageCodecs();
        byte[] jpeg = codecs.EncodeJpeg(
            SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3),
            Size,
            90,
            ChromaSubsampling.Y444,
            MetadataCarry.None
        );
        var sink = new MemoryRasterSink();

        var result = codecs.Decode(jpeg, FileFormat.Jpeg, sink, CancellationToken.None);

        Assert.Equal(1, result.FrameCount);
        Assert.Equal(Size, sink.Size);
        Assert.Equal(Size.Height, sink.RowsWritten);
        Assert.True(result.MetadataCarrier.IsEmpty); // no EXIF or XMP in a freshly encoded JPEG
    }

    [Fact]
    public void Decode_Png_IsRefused()
    {
        using var codecs = new WindowsImageCodecs();
        Assert.Throws<CodecUnavailableException>(() =>
            codecs.Decode([], FileFormat.Png, new MemoryRasterSink(), CancellationToken.None)
        );
    }

    [Fact]
    public void AfterDispose_EveryCall_IsRefused()
    {
        var codecs = new WindowsImageCodecs();
        byte[] pixels = SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3);
        byte[] jpeg = codecs.EncodeJpeg(pixels, Size, 90, ChromaSubsampling.Y444, MetadataCarry.None);
        codecs.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
            codecs.Decode(jpeg, FileFormat.Jpeg, new MemoryRasterSink(), CancellationToken.None)
        );
        Assert.Throws<ObjectDisposedException>(() =>
            codecs.EncodeJpeg(pixels, Size, 90, ChromaSubsampling.Y444, MetadataCarry.None)
        );
        Assert.Throws<ObjectDisposedException>(() =>
            codecs.EncodeTiff(pixels, Size, TileFormat.Bgra8, TiffCompression.None, MetadataCarry.None)
        );
        Assert.Throws<ObjectDisposedException>(() => codecs.IsHeifDecoderInstalled());
    }

    [Fact]
    public void Dispose_Twice_DoesNotThrow()
    {
        var codecs = new WindowsImageCodecs();
        _ = codecs.EncodeJpeg(
            SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3),
            Size,
            90,
            ChromaSubsampling.Y444,
            MetadataCarry.None
        );

        codecs.Dispose();
        codecs.Dispose();
    }

    [Fact]
    public void Decode_AJpegCarryingExif_ReturnsItsBlocksAndACarrier()
    {
        using var codecs = new WindowsImageCodecs();
        using var factory = new WicFactory();
        byte[] jpeg = new WicEncoder(factory).EncodeWithExifTags(
            SyntheticImage.Bgra8(Size.Width, Size.Height, seed: 3),
            Size,
            TileFormat.Bgra8,
            Wic.ContainerFormatJpeg,
            [(274, 1), (0x0213, 2)]
        );

        var result = codecs.Decode(jpeg, FileFormat.Jpeg, new MemoryRasterSink(), CancellationToken.None);

        Assert.NotNull(result.Blocks.Exif);
        Assert.False(result.MetadataCarrier.IsEmpty);
    }
}
