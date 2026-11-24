using Darkraise.Imaging.Codecs;

namespace Darkraise.Win32UI.Imaging.Codecs;

/// <summary>JPEG decode through the Windows Imaging Component.</summary>
public sealed class WicJpegCodec : WicCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public WicJpegCodec()
        : base(
            new ImageFormatInfo("jpeg", "JPEG", ["image/jpeg"], [".jpg", ".jpeg"]),
            MetadataSupport.IccProfile | MetadataSupport.Exif | MetadataSupport.Xmp | MetadataSupport.Iptc
        ) { }

    /// <inheritdoc />
    public override int SniffLength => 3;

    /// <inheritdoc />
    public override bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);
}
