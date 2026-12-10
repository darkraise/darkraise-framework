namespace Darkraise.Imaging.Metadata;

/// <summary>What a <see cref="MetadataWarning"/> is about.</summary>
public enum MetadataWarningKind
{
    /// <summary>The EXIF block.</summary>
    Exif,

    /// <summary>The XMP packet.</summary>
    Xmp,

    /// <summary>The IPTC-IIM block.</summary>
    Iptc,

    /// <summary>The ICC colour profile.</summary>
    Icc,

    /// <summary>The embedded thumbnail.</summary>
    Thumbnail,

    /// <summary>The container's own structure: the blocks after the failure were not read.</summary>
    Container,

    /// <summary>The EXIF orientation disagrees with the container's own orientation, which wins.</summary>
    Orientation,
}
