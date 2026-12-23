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
internal readonly record struct RawPreview(RawPreviewKind Kind, long Offset, long Length, int Width, int Height);
