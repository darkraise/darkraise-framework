namespace Darkraise.Imaging.Metadata;

/// <summary>The directories of an EXIF block an edit can name.</summary>
public enum ExifIfdKind
{
    /// <summary>IFD0, the primary image's directory.</summary>
    Ifd0,

    /// <summary>IFD1, the thumbnail's directory, named by IFD0's next pointer.</summary>
    Ifd1,

    /// <summary>The Exif directory, named by tag 0x8769 in IFD0.</summary>
    Exif,

    /// <summary>The GPS directory, named by tag 0x8825 in IFD0.</summary>
    Gps,

    /// <summary>The Interoperability directory, named by tag 0xA005 in the Exif directory.</summary>
    Interop,
}
