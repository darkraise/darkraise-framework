namespace Darkraise.Imaging.Codecs;

/// <summary>The metadata blocks an encode writes, where the codec's <see cref="MetadataSupport"/> allows.</summary>
/// <param name="IccProfile">The ICC profile, or null.</param>
/// <param name="Exif">The EXIF block, starting at its byte-order mark, or null.</param>
/// <param name="Xmp">The XMP packet, or null.</param>
/// <param name="Iptc">The IPTC-IIM block, or null.</param>
public sealed record ImageMetadata(byte[]? IccProfile = null, byte[]? Exif = null, byte[]? Xmp = null, byte[]? Iptc = null);
