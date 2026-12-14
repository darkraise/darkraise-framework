namespace Darkraise.Imaging.Metadata;

/// <summary>An EXIF <c>RATIONAL</c> value as stored: an unsigned numerator over an unsigned denominator.</summary>
/// <param name="Numerator">The numerator.</param>
/// <param name="Denominator">The denominator; zero when the file stores it so.</param>
public readonly record struct ExifRational(uint Numerator, uint Denominator);
