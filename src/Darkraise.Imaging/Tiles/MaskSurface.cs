using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tiles;

public sealed class MaskSurface
{
    public TileSurface Surface { get; }
    public SizeI Size => Surface.Size;

    private MaskSurface(TileSurface surface) => Surface = surface;

    public static MaskSurface CreateUniform(SizeI size, byte coverage) =>
        new(TileSurface.CreateUniform(size, TileFormat.Alpha8, coverage));

    public static MaskSurface FromSurface(TileSurface surface)
    {
        if (surface.Format != TileFormat.Alpha8)
            throw new ArgumentException(
                $"MaskSurface requires Alpha8; got {surface.Format}.",
                nameof(surface)
            );
        return new MaskSurface(surface);
    }
}
