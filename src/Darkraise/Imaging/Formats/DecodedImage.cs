using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats;

/// <summary>A decoded surface with its tile format, the EXIF orientation that was baked into it and its ICC profile.</summary>
public readonly record struct DecodedImage(
    TileSurface Surface,
    TileFormat Format,
    int ExifOrientation,
    byte[]? IccProfile = null
);
