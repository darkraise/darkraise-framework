namespace Darkraise.Imaging.Codecs;

internal enum MetadataBlock
{
    Exif,
    Xmp,
    IccProfile,
    Iptc,
}

// The largest metadata block of each kind a format's encoder writes, in bytes, or null where it sets no limit. JPEG's
// follow from its 65,533-byte marker payloads: APP1 after "Exif\0\0", XMP as Adobe's specification caps it, 255
// ICC_PROFILE chunks of 65,519 bytes, and one APP13 resource with its header and even padding.
internal static class MetadataBlockLimits
{
    public static long? For(string formatId, MetadataBlock block) =>
        formatId switch
        {
            "jpeg" => block switch
            {
                MetadataBlock.Exif => 65_527,
                MetadataBlock.Xmp => 65_502,
                MetadataBlock.IccProfile => 16_707_345,
                MetadataBlock.Iptc => 65_506,
                _ => throw new ArgumentOutOfRangeException(nameof(block), block, "Unknown metadata block."),
            },
            _ => null,
        };
}
