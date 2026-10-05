using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// The base layer's size, offset and format as Develop last left or recorded them (spec §3.1). A base
/// layer that no longer has this shape was changed by something Develop did not follow, and the next
/// entry re-captures (D114).
/// </summary>
public readonly record struct DevelopBaseShape(PointI Offset, SizeI Size, TileFormat Format)
{
    internal static DevelopBaseShape Of(RasterLayer layer) =>
        new(layer.Offset, layer.Surface.Size, layer.Surface.Format);
}
