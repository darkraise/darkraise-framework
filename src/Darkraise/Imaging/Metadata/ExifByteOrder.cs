namespace Darkraise.Imaging.Metadata;

/// <summary>The byte order of a TIFF-structured block.</summary>
public enum ExifByteOrder
{
    /// <summary>Little-endian, header <c>II</c>.</summary>
    LittleEndian,

    /// <summary>Big-endian, header <c>MM</c>.</summary>
    BigEndian,
}
