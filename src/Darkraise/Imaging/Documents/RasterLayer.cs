using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

public sealed class RasterLayer : LayerNode
{
    public RasterLayer(in LayerCommon c, TileSurface surface, PointI offset)
        : base(c) => (Surface, Offset) = (surface, offset);

    public TileSurface Surface { get; }
    public PointI Offset { get; } // pixels may extend beyond canvas (FR-DOC-02)

    internal override LayerNode WithCommon(in LayerCommon c) => new RasterLayer(c, Surface, Offset);

    internal RasterLayer WithSurface(TileSurface s, PointI off) => new(Common, s, off);

    internal override void AddRefSurfaces()
    {
        base.AddRefSurfaces();
        Surface.AddRefAll();
    }

    internal override void ReleaseSurfaces()
    {
        base.ReleaseSurfaces();
        Surface.ReleaseAll();
    }
}
