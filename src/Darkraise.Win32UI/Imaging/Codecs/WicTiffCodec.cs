using Darkraise.Imaging.Codecs;

namespace Darkraise.Win32UI.Imaging.Codecs;

/// <summary>TIFF decode through the Windows Imaging Component.</summary>
public sealed class WicTiffCodec : WicCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public WicTiffCodec()
        : base(
            new ImageFormatInfo("tiff", "TIFF", ["image/tiff"], [".tif", ".tiff"]),
            MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc
        ) { }

    /// <inheritdoc />
    public override int SniffLength => 4;

    // WIC reads classic TIFF only, so a BigTIFF header is left to the registry's known-signature table.
    /// <inheritdoc />
    public override bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith("II*\0"u8) || header.StartsWith("MM\0*"u8);
}
