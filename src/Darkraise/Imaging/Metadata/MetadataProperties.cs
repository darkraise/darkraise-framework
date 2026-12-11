namespace Darkraise.Imaging.Metadata;

/// <summary>
/// One reconciled value per property, read by the Metadata Working Group rules: EXIF wins for a property it holds;
/// between IPTC and XMP, XMP wins for a property it holds unless the Photoshop IPTC digest shows the IPTC changed
/// since XMP was written, and IPTC supplies what XMP lacks.
/// </summary>
public sealed class MetadataProperties
{
    internal static MetadataProperties Empty { get; } = new();

    /// <summary>The description or caption (<c>ImageDescription</c>, IPTC 2:120, <c>dc:description</c>).</summary>
    public string? Description { get; internal init; }

    /// <summary>The title (IPTC 2:05, <c>dc:title</c>).</summary>
    public string? Title { get; internal init; }

    /// <summary>
    /// The creators in order (<c>Artist</c> split at <c>"; "</c> as the MWG list form, IPTC 2:80, <c>dc:creator</c>);
    /// empty when none is recorded.
    /// </summary>
    public IReadOnlyList<string> Creators { get; internal init; } = [];

    /// <summary>The copyright notice (<c>Copyright</c>, IPTC 2:116, <c>dc:rights</c>).</summary>
    public string? Copyright { get; internal init; }

    /// <summary>The keywords in order (IPTC 2:25, <c>dc:subject</c>); empty when none is recorded.</summary>
    public IReadOnlyList<string> Keywords { get; internal init; } = [];

    /// <summary>When the photo was taken (<c>DateTimeOriginal</c>, IPTC 2:55 and 2:60, <c>photoshop:DateCreated</c>).</summary>
    public MetadataDateTime? CaptureDate { get; internal init; }

    /// <summary>When the image was digitized (<c>DateTimeDigitized</c>, IPTC 2:62 and 2:63, <c>xmp:CreateDate</c>).</summary>
    public MetadataDateTime? CreateDate { get; internal init; }

    /// <summary>When the image was last modified (<c>DateTime</c>, <c>xmp:ModifyDate</c>).</summary>
    public MetadataDateTime? ModifyDate { get; internal init; }

    /// <summary>The location the image shows, or null when no field of it is recorded.</summary>
    public MetadataLocation? Location { get; internal init; }

    /// <summary>The GPS position (the GPS IFD, else <c>exif:GPSLatitude</c> and its siblings), or null.</summary>
    public GpsPosition? Gps { get; internal init; }

    /// <summary>
    /// The transform from the stored image to the displayed one, as an EXIF orientation 1-8, 1 when none is recorded.
    /// HEIF and AVIF take it from the primary item's <c>irot</c> and <c>imir</c>, which their decoders apply, and
    /// JPEG XL from its codestream header; an EXIF <c>Orientation</c> that disagrees there is a warning.
    /// </summary>
    public int Orientation { get; internal init; } = 1;

    /// <summary>The rating (<c>xmp:Rating</c>), or null.</summary>
    public int? Rating { get; internal init; }

    /// <summary>The camera and exposure facts, or null when none is recorded.</summary>
    public CameraInfo? Camera { get; internal init; }
}
