using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs;

/// <summary>What a codec tells an <see cref="IPixelSink"/> before the first row; final once given.</summary>
/// <param name="Size">The stored image size, before orientation.</param>
/// <param name="Format">The format of the rows that follow.</param>
/// <param name="Orientation">The EXIF orientation, 1-8.</param>
/// <param name="IccProfile">The ICC profile, or null.</param>
/// <param name="Extent">The rectangle, in stored coordinates, the codec will deliver.</param>
public sealed record ImageHeader(SizeI Size, PixelFormat Format, int Orientation, byte[]? IccProfile, RectI Extent);
