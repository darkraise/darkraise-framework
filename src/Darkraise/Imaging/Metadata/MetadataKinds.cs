namespace Darkraise.Imaging.Metadata;

/// <summary>The metadata blocks a file can hold.</summary>
[Flags]
public enum MetadataKinds
{
    /// <summary>No block.</summary>
    None = 0,

    /// <summary>The EXIF block (TIFF-structured directories).</summary>
    Exif = 1,

    /// <summary>The XMP packet.</summary>
    Xmp = 2,

    /// <summary>The IPTC-IIM block.</summary>
    Iptc = 4,

    /// <summary>The ICC colour profile.</summary>
    Icc = 8,

    /// <summary>The embedded thumbnail.</summary>
    Thumbnail = 16,
}
