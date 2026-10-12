using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats;

/// <summary>
/// Where a decoder writes pixels (D-IM12). A decoder never sees the engine's tile store: it calls
/// <see cref="Begin"/> once, then hands rows over top-down from row 0 with no gaps, as straight-alpha
/// BGRA in the format it declared.
/// </summary>
public interface IRasterSink
{
    /// <summary>Declares the image. <paramref name="format"/> is <c>Bgra8</c> or <c>Bgra16</c>. Rows arrive in
    /// source order; <paramref name="exifOrientation"/> (1-8; any other value is treated as 1, upright)
    /// says how the engine must turn them upright.</summary>
    void Begin(SizeI size, TileFormat format, int exifOrientation = 1);

    /// <summary>Writes rows [y, y + rowCount). Each row starts at a multiple of
    /// <paramref name="stride"/>, which is at least the image width times the bytes per pixel.</summary>
    void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride);
}
