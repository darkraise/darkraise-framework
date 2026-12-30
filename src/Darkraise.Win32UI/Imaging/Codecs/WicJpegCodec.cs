using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Win32UI.Imaging.Codecs;

/// <summary>
/// JPEG through the Windows Imaging Component. Encodes <see cref="PixelFormat.Bgra8"/>, dropping alpha, with
/// <see cref="JpegEncoderOptions"/> or, given plain <see cref="EncoderOptions"/>, its defaults.
/// </summary>
public sealed class WicJpegCodec : WicCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public WicJpegCodec()
        : base(
            new ImageFormatInfo("jpeg", "JPEG", ["image/jpeg"], [".jpg", ".jpeg"]),
            MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc,
            [PixelFormat.Bgra8]
        ) { }

    /// <inheritdoc />
    public override int SniffLength => 3;

    /// <inheritdoc />
    public override bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);

    private protected override byte[] EncodeFrame(
        WicEncoder encoder,
        ReadOnlySpan<byte> pixels,
        PixelBuffer frame,
        EncoderOptions options
    )
    {
        var jpeg = options as JpegEncoderOptions ?? new JpegEncoderOptions();
        ImageMetadata? metadata = options.Metadata;
        return encoder.EncodeWithBlocks(
            pixels,
            new SizeI(frame.Width, frame.Height),
            TileFormat.Bgra8,
            Wic.ContainerFormatJpeg,
            frame.Orientation,
            Math.Clamp(jpeg.Quality / 100f, 0.01f, 1.0f),
            jpeg.Subsampling,
            null,
            metadata?.Exif is not null,
            metadata?.Exif,
            metadata?.Xmp,
            metadata?.Iptc
        );
    }
}
