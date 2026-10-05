using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tiles;

/// <summary>
/// Asks of a coverage mask the one question that lets a caller skip coverage weighting altogether:
/// is every pixel of <paramref name="region"/> covered at 255?
///
/// <para>
/// O(tiles), never O(pixels). Tiles are uniform-value-backed (<see cref="TileSurface.TryGetUniform"/>),
/// so a full-canvas selection answers this from one probe per tile with nothing materialised — which is
/// the entire point, since the caller's alternative is to allocate and weight a canvas-sized buffer.
/// </para>
///
/// <para>
/// Deliberately CONSERVATIVE in both directions that could be got wrong. A tile the region only partly
/// covers must be uniform across the whole tile to count, so a mask whose non-255 pixels all sit outside
/// the region is still refused — a missed optimisation, never a wrong copy. And a region reaching past
/// the mask's own surface is refused rather than treated as covered, because outside its surface a mask
/// reads as zero coverage, not as opaque.
/// </para>
/// </summary>
internal static class MaskCoverage
{
    internal static bool IsUniformlyOpaque(MaskSurface mask, RectI region)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (region.IsEmpty)
            return false;

        var size = mask.Size;
        if (
            region.X < 0
            || region.Y < 0
            || region.Right > size.Width
            || region.Bottom > size.Height
        )
            return false;

        const int T = TileFormat.TileSize;
        int firstX = region.X / T,
            firstY = region.Y / T;
        int lastX = (region.Right - 1) / T,
            lastY = (region.Bottom - 1) / T;

        for (int ty = firstY; ty <= lastY; ty++)
        for (int tx = firstX; tx <= lastX; tx++)
        {
            // (byte) rather than a comparison against 255ul: the Alpha8 uniform convention is the raw
            // coverage byte in the low bits, which is how MaskPixelReader.Load reads it back.
            if (
                !mask.Surface.TryGetUniform(new TileIndex(tx, ty), out ulong value)
                || (byte)value != 255
            )
                return false;
        }
        return true;
    }
}
