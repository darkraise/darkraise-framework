namespace Darkraise.Imaging.Metadata;

internal readonly record struct MwgExifSlot(ExifIfdKind Ifd, ushort Tag);

internal readonly record struct MwgIptcSlot(byte Record, byte Number);

internal readonly record struct MwgXmpSlot(string Namespace, string Path);

// Where one typed property lives in each block. Slot order is meaningful: a date is date, sub-seconds, offset (EXIF)
// and date, time (IPTC); a location is sublocation, city, state, country; GPS is latitude ref, latitude, longitude ref,
// longitude, altitude ref, altitude (EXIF) and latitude, longitude, altitude, altitude ref (XMP).
internal sealed record MwgSlot(
    string Property,
    IReadOnlyList<MwgExifSlot> Exif,
    IReadOnlyList<MwgIptcSlot> Iptc,
    IReadOnlyList<MwgXmpSlot> Xmp
)
{
    public MetadataKinds Kinds =>
        (Exif.Count > 0 ? MetadataKinds.Exif : 0)
        | (Iptc.Count > 0 ? MetadataKinds.Iptc : 0)
        | (Xmp.Count > 0 ? MetadataKinds.Xmp : 0);
}

// Spec §5's table: for each typed property its EXIF, IPTC-IIM and XMP slots.
internal static class MwgSlots
{
    public const string Dc = "http://purl.org/dc/elements/1.1/";
    public const string XmpBasic = "http://ns.adobe.com/xap/1.0/";
    public const string Photoshop = "http://ns.adobe.com/photoshop/1.0/";
    public const string IptcCore = "http://iptc.org/std/Iptc4xmpCore/1.0/xmlns/";
    public const string Exif = "http://ns.adobe.com/exif/1.0/";
    public const string ExifEx = "http://cipa.jp/exif/1.0/";
    public const string Tiff = "http://ns.adobe.com/tiff/1.0/";
    public const string Aux = "http://ns.adobe.com/exif/1.0/aux/";

    public static readonly MwgSlot Description = new(
        nameof(MetadataProperties.Description),
        [new(ExifIfdKind.Ifd0, ExifTags.ImageDescription)],
        [new(2, 120)],
        [new(Dc, "description")]
    );

    public static readonly MwgSlot Title = new(nameof(MetadataProperties.Title), [], [new(2, 5)], [new(Dc, "title")]);

    public static readonly MwgSlot Creators = new(
        nameof(MetadataProperties.Creators),
        [new(ExifIfdKind.Ifd0, ExifTags.Artist)],
        [new(2, 80)],
        [new(Dc, "creator")]
    );

    public static readonly MwgSlot Copyright = new(
        nameof(MetadataProperties.Copyright),
        [new(ExifIfdKind.Ifd0, ExifTags.Copyright)],
        [new(2, 116)],
        [new(Dc, "rights")]
    );

    public static readonly MwgSlot Keywords = new(nameof(MetadataProperties.Keywords), [], [new(2, 25)], [new(Dc, "subject")]);

    public static readonly MwgSlot CaptureDate = new(
        nameof(MetadataProperties.CaptureDate),
        [
            new(ExifIfdKind.Exif, ExifTags.DateTimeOriginal),
            new(ExifIfdKind.Exif, ExifTags.SubSecTimeOriginal),
            new(ExifIfdKind.Exif, ExifTags.OffsetTimeOriginal),
        ],
        [new(2, 55), new(2, 60)],
        [new(Photoshop, "DateCreated")]
    );

    public static readonly MwgSlot CreateDate = new(
        nameof(MetadataProperties.CreateDate),
        [
            new(ExifIfdKind.Exif, ExifTags.DateTimeDigitized),
            new(ExifIfdKind.Exif, ExifTags.SubSecTimeDigitized),
            new(ExifIfdKind.Exif, ExifTags.OffsetTimeDigitized),
        ],
        [new(2, 62), new(2, 63)],
        [new(XmpBasic, "CreateDate")]
    );

    public static readonly MwgSlot ModifyDate = new(
        nameof(MetadataProperties.ModifyDate),
        [
            new(ExifIfdKind.Ifd0, ExifTags.DateTime),
            new(ExifIfdKind.Exif, ExifTags.SubSecTime),
            new(ExifIfdKind.Exif, ExifTags.OffsetTime),
        ],
        [],
        [new(XmpBasic, "ModifyDate")]
    );

    public static readonly MwgSlot Location = new(
        nameof(MetadataProperties.Location),
        [],
        [new(2, 92), new(2, 90), new(2, 95), new(2, 101)],
        [new(IptcCore, "Location"), new(Photoshop, "City"), new(Photoshop, "State"), new(Photoshop, "Country")]
    );

    public static readonly MwgSlot Gps = new(
        nameof(MetadataProperties.Gps),
        [
            new(ExifIfdKind.Gps, ExifTags.GpsLatitudeRef),
            new(ExifIfdKind.Gps, ExifTags.GpsLatitude),
            new(ExifIfdKind.Gps, ExifTags.GpsLongitudeRef),
            new(ExifIfdKind.Gps, ExifTags.GpsLongitude),
            new(ExifIfdKind.Gps, ExifTags.GpsAltitudeRef),
            new(ExifIfdKind.Gps, ExifTags.GpsAltitude),
        ],
        [],
        [new(Exif, "GPSLatitude"), new(Exif, "GPSLongitude"), new(Exif, "GPSAltitude"), new(Exif, "GPSAltitudeRef")]
    );

    public static readonly MwgSlot Orientation = new(
        nameof(MetadataProperties.Orientation),
        [new(ExifIfdKind.Ifd0, ExifTags.Orientation)],
        [],
        [new(Tiff, "Orientation")]
    );

    public static readonly MwgSlot Rating = new(nameof(MetadataProperties.Rating), [], [], [new(XmpBasic, "Rating")]);

    // Read only: no typed edit writes the camera facts.
    public static readonly MwgSlot Camera = new(
        nameof(MetadataProperties.Camera),
        [
            new(ExifIfdKind.Ifd0, ExifTags.Make),
            new(ExifIfdKind.Ifd0, ExifTags.Model),
            new(ExifIfdKind.Exif, ExifTags.LensModel),
            new(ExifIfdKind.Exif, ExifTags.BodySerialNumber),
            new(ExifIfdKind.Exif, ExifTags.ExposureTime),
            new(ExifIfdKind.Exif, ExifTags.FNumber),
            new(ExifIfdKind.Exif, ExifTags.PhotographicSensitivity),
            new(ExifIfdKind.Exif, ExifTags.FocalLength),
            new(ExifIfdKind.Ifd0, ExifTags.Software),
            new(ExifIfdKind.Exif, ExifTags.PixelXDimension),
            new(ExifIfdKind.Exif, ExifTags.PixelYDimension),
        ],
        [],
        [
            new(Tiff, "Make"),
            new(Tiff, "Model"),
            new(ExifEx, "LensModel"),
            new(ExifEx, "BodySerialNumber"),
            new(Exif, "ExposureTime"),
            new(Exif, "FNumber"),
            new(ExifEx, "PhotographicSensitivity"),
            new(Exif, "FocalLength"),
            new(Tiff, "Software"),
            new(Exif, "PixelXDimension"),
            new(Exif, "PixelYDimension"),
            new(Aux, "Lens"),
            new(Aux, "SerialNumber"),
            new(Exif, "ISOSpeedRatings"),
        ]
    );

    public static IReadOnlyList<MwgSlot> All { get; } =
    [
        Description,
        Title,
        Creators,
        Copyright,
        Keywords,
        CaptureDate,
        CreateDate,
        ModifyDate,
        Location,
        Gps,
        Orientation,
        Rating,
        Camera,
    ];
}
