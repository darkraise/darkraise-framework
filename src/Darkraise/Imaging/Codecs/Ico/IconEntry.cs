using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Ico;

/// <summary>One image of an icon or cursor file, as <see cref="IconDirectory.Read"/> lists it.</summary>
/// <param name="Width">
/// The decoded width in pixels, read from the image's bitmap header or PNG <c>IHDR</c>; for a dropped entry, the
/// width its directory entry states.
/// </param>
/// <param name="Height">
/// The decoded height in pixels, read from the image's bitmap header or PNG <c>IHDR</c>; for a dropped entry, the
/// height its directory entry states.
/// </param>
/// <param name="BitsPerPixel">
/// The stored bits per pixel: a bitmap's bit count, or a PNG's bit depth times its channel count. For a dropped
/// entry, the bit count an icon's directory entry states, and 0 in a cursor.
/// </param>
/// <param name="IsPng">Whether the image is stored as a PNG file instead of a bitmap.</param>
/// <param name="Hotspot">The cursor's hotspot as stored, which may lie outside the image; (0, 0) in an icon.</param>
/// <param name="Frame">
/// The index of the frame that decodes this image, 0 for the largest image, or -1 for an entry dropped as damaged.
/// </param>
public readonly record struct IconEntry(int Width, int Height, int BitsPerPixel, bool IsPng, PointI Hotspot, int Frame);
