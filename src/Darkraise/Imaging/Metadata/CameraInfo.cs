namespace Darkraise.Imaging.Metadata;

/// <summary>The camera and exposure facts of an image, each from EXIF or else from its XMP equivalent.</summary>
/// <param name="Make">The camera maker (<c>Make</c>, <c>tiff:Make</c>).</param>
/// <param name="Model">The camera model (<c>Model</c>, <c>tiff:Model</c>).</param>
/// <param name="LensModel">The lens (<c>LensModel</c>, <c>exifEX:LensModel</c>, <c>aux:Lens</c>).</param>
/// <param name="BodySerialNumber">
/// The camera body's serial number (<c>BodySerialNumber</c>, <c>exifEX:BodySerialNumber</c>, <c>aux:SerialNumber</c>).
/// </param>
/// <param name="ExposureTime">The exposure time in seconds (<c>ExposureTime</c>, <c>exif:ExposureTime</c>).</param>
/// <param name="FNumber">The f-number (<c>FNumber</c>, <c>exif:FNumber</c>).</param>
/// <param name="Iso">
/// The ISO sensitivity (<c>PhotographicSensitivity</c>, <c>exifEX:PhotographicSensitivity</c>,
/// <c>exif:ISOSpeedRatings</c>).
/// </param>
/// <param name="FocalLength">The focal length in millimetres (<c>FocalLength</c>, <c>exif:FocalLength</c>).</param>
/// <param name="Software">The software that wrote the image (<c>Software</c>, <c>tiff:Software</c>).</param>
/// <param name="PixelWidth">The image width EXIF records (<c>PixelXDimension</c>, <c>exif:PixelXDimension</c>).</param>
/// <param name="PixelHeight">The image height EXIF records (<c>PixelYDimension</c>, <c>exif:PixelYDimension</c>).</param>
public sealed record CameraInfo(
    string? Make,
    string? Model,
    string? LensModel,
    string? BodySerialNumber,
    ExifRational? ExposureTime,
    ExifRational? FNumber,
    int? Iso,
    ExifRational? FocalLength,
    string? Software,
    int? PixelWidth,
    int? PixelHeight
);
