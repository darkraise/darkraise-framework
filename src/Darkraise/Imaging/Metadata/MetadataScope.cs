namespace Darkraise.Imaging.Metadata;

/// <summary>
/// Which metadata <see cref="MetadataFilter.Apply"/> keeps. Under every scope an EXIF block that parses loses IFD1 and its
/// thumbnail; one kept as stored under <see cref="All"/> (it does not parse, or is incomplete) keeps them.
/// </summary>
public enum MetadataScope
{
    /// <summary>Every block.</summary>
    All,

    /// <summary>
    /// Every block without the GPS directory, the maker note, any XMP property whose local name starts with <c>GPS</c>
    /// or <c>Gps</c>, and the location properties in IPTC and XMP.
    /// </summary>
    NoLocation,

    /// <summary>Only the creators, the copyright, the credit, the creator's contact details and the XMP rights properties.</summary>
    RightsOnly,

    /// <summary>No EXIF, XMP or IPTC.</summary>
    None,
}
