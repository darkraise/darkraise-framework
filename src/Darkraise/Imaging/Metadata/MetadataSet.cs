using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Metadata;

/// <summary>The metadata blocks of one file or one block set, parsed, with what a lenient read dropped.</summary>
public sealed class MetadataSet
{
    private readonly ImageMetadata _stored;

    internal MetadataSet(
        string? containerId,
        ExifData? exif,
        XmpPacket? xmp,
        IptcData? iptc,
        IccBlock? icc,
        IReadOnlyList<EmbeddedThumbnail> thumbnails,
        IReadOnlyList<MetadataWarning> warnings,
        ImageMetadata stored,
        MetadataProperties properties
    )
    {
        Properties = properties;
        ContainerId = containerId;
        Exif = exif;
        Xmp = xmp;
        Iptc = iptc;
        Icc = icc;
        Thumbnails = thumbnails;
        Warnings = warnings;
        _stored = stored;
    }

    /// <summary>
    /// The container the blocks came from (<c>jpeg</c>, <c>png</c>, <c>webp</c>, <c>gif</c>, <c>tiff</c>,
    /// <c>heif</c>, <c>avif</c>, <c>jxl</c>, <c>cr3</c>, <c>raf</c>), or null for <see cref="MetadataReader.Parse"/>.
    /// </summary>
    public string? ContainerId { get; }

    /// <summary>The EXIF block, or null when the file has none or it did not parse.</summary>
    public ExifData? Exif { get; }

    /// <summary>The XMP packet, or null when the file has none or it did not parse.</summary>
    public XmpPacket? Xmp { get; }

    /// <summary>The IPTC-IIM block, or null when the file has none or it did not parse.</summary>
    public IptcData? Iptc { get; }

    /// <summary>The ICC profile, or null when the file has none or it could not be assembled.</summary>
    public IccBlock? Icc { get; }

    /// <summary>The embedded thumbnails and previews the file carries, in file order.</summary>
    public IReadOnlyList<EmbeddedThumbnail> Thumbnails { get; }

    /// <summary>The typed properties, reconciled across EXIF, IPTC and XMP by the Metadata Working Group rules.</summary>
    public MetadataProperties Properties { get; }

    /// <summary>The blocks a lenient read dropped or doubted, in the order they were met.</summary>
    public IReadOnlyList<MetadataWarning> Warnings { get; }

    /// <summary>
    /// The raw blocks as the container stores them, a block that did not parse included: the EXIF block from its
    /// byte-order mark, the XMP packet (a JPEG's extended XMP joined into one packet), the bare IPTC-IIM of resource
    /// 0x0404 and the ICC profile.
    /// </summary>
    /// <returns>A new block set; its arrays are copies.</returns>
    public ImageMetadata ToBlocks() =>
        new(
            (byte[]?)_stored.IccProfile?.Clone(),
            (byte[]?)_stored.Exif?.Clone(),
            (byte[]?)_stored.Xmp?.Clone(),
            (byte[]?)_stored.Iptc?.Clone()
        );
}
