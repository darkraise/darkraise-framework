using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>Single numbers of a maker's directories, in the form a picture's description needs them.</summary>
internal static class VendorTiffValues
{
    /// <summary>The first value of an entry, or 0 when there is none to read.</summary>
    public static long Value(this VendorTiff tiff, TiffIfd directory, ushort tag) =>
        tiff.Values(directory, tag) is [var value, ..] ? (long)Math.Min(value, long.MaxValue) : 0;

    /// <summary>A width or height; one beyond 65,536, which no limit lets through, counts as that.</summary>
    /// <exception cref="MalformedFileException">The directory states none.</exception>
    public static int Side(this VendorTiff tiff, TiffIfd directory, ushort tag)
    {
        const long Beyond = 1 << 16;
        return tiff.Value(directory, tag) is > 0 and var side
            ? (int)Math.Min(side, Beyond)
            : throw new MalformedFileException($"The raw picture states no size in tag {tag}.");
    }

    /// <summary>The bits of a stored sample.</summary>
    /// <exception cref="UnsupportedFormatException">They are not 8-16.</exception>
    public static int Bits(this VendorTiff tiff, TiffIfd directory, ushort tag) =>
        tiff.Value(directory, tag) is >= 8 and <= 16 and var bits
            ? (int)bits
            : throw new UnsupportedFormatException("Raw samples of fewer than 8 or more than 16 bits are not supported.");
}
