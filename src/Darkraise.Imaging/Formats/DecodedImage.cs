using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats;

public readonly record struct DecodedImage(
    TileSurface Surface,
    TileFormat Format,
    int ExifOrientation,
    byte[]? IccProfile = null
);
