using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Win32UI.Imaging.Codecs;

/// <summary>
/// TIFF through the Windows Imaging Component. Encodes <see cref="PixelFormat.Bgra8"/> and <see cref="PixelFormat.Bgra16"/>
/// with <see cref="TiffEncoderOptions"/> or, given plain <see cref="EncoderOptions"/>, its defaults.
/// </summary>
public sealed class WicTiffCodec : WicCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public WicTiffCodec()
        : base(
            new ImageFormatInfo("tiff", "TIFF", ["image/tiff"], [".tif", ".tiff"]),
            MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc,
            [PixelFormat.Bgra8, PixelFormat.Bgra16]
        ) { }

    /// <inheritdoc />
    public override int SniffLength => 4;

    // WIC reads classic TIFF only, so a BigTIFF header is left to the registry's known-signature table.
    /// <inheritdoc />
    public override bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith("II*\0"u8) || header.StartsWith("MM\0*"u8);

    private protected override byte[] EncodeFrame(WicEncoder encoder, ReadOnlySpan<byte> pixels, PixelBuffer frame, EncoderOptions options)
    {
        TiffCompression compression = (options as TiffEncoderOptions ?? new TiffEncoderOptions()).Compression;
        ImageMetadata? metadata = options.Metadata;
        return encoder.EncodeWithBlocks(
            pixels,
            new SizeI(frame.Width, frame.Height),
            frame.Format == PixelFormat.Bgra16 ? TileFormat.Bgra16 : TileFormat.Bgra8,
            Wic.ContainerFormatTiff,
            frame.Orientation,
            null,
            null,
            compression,
            metadata?.Exif,
            metadata?.Xmp,
            metadata?.Iptc
        );
    }
}
