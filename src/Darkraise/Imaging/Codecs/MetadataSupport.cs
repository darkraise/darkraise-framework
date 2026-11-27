namespace Darkraise.Imaging.Codecs;

/// <summary>The metadata blocks a codec's container can hold; an encode drops the others.</summary>
[Flags]
public enum MetadataSupport
{
    /// <summary>No metadata block.</summary>
    None = 0,

    /// <summary>The ICC colour profile.</summary>
    IccProfile = 1,

    /// <summary>The EXIF block, as a TIFF structure starting at its byte-order mark.</summary>
    Exif = 2,

    /// <summary>The XMP packet, in UTF-8.</summary>
    Xmp = 4,

    /// <summary>The IPTC-IIM block.</summary>
    Iptc = 8,
}
