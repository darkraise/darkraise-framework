using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>How an embedded preview is stored.</summary>
internal enum RawPreviewKind
{
    /// <summary>One complete JPEG stream.</summary>
    Jpeg,

    /// <summary>One bare or boxed JPEG XL file.</summary>
    JpegXl,

    /// <summary>Uncompressed interleaved 8-bit RGB rows without a gap, in one strip or in strips that follow each other.</summary>
    Rgb8,
}

/// <summary>A picture the camera or a converter stored beside the raw samples; nothing of it has been read.</summary>
/// <param name="Kind">How it is stored.</param>
/// <param name="Offset">Its first byte in the file.</param>
/// <param name="Length">Its bytes, inside the file.</param>
/// <param name="Width">Its width as the file declares it, or 0 when the file does not.</param>
/// <param name="Height">Its height as the file declares it, or 0 when the file does not.</param>
/// <param name="Orientation">The EXIF orientation the raw file declares, 1-8, whatever a stream says of itself.</param>
/// <param name="Profile">
/// The colour space the raw file names for it, or null: a colour preview is then sRGB and a grey one gamma 2.2, as far as the
/// file says.
/// </param>
/// <param name="HasLostStart">Whether the camera has overwritten the stream's first byte, which is 0xFF in every JPEG.</param>
internal readonly record struct RawPreview(
    RawPreviewKind Kind,
    long Offset,
    long Length,
    int Width,
    int Height,
    int Orientation,
    ColorProfile? Profile = null,
    bool HasLostStart = false
);
