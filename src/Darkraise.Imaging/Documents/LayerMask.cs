using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

public sealed class LayerMask(
    MaskSurface surface,
    byte defaultValue,
    PointI offset,
    bool enabled,
    bool linkedToLayer
)
{
    public MaskSurface Surface { get; } = surface;
    public byte DefaultValue { get; } = defaultValue; // unpainted area: 255 reveal / 0 hide
    public PointI Offset { get; } = offset;
    public bool Enabled { get; } = enabled;
    public bool LinkedToLayer { get; } = linkedToLayer;

    internal LayerMask With(
        MaskSurface? surface = null,
        byte? defaultValue = null,
        PointI? offset = null,
        bool? enabled = null,
        bool? linked = null
    ) =>
        new(
            surface ?? Surface,
            defaultValue ?? DefaultValue,
            offset ?? Offset,
            enabled ?? Enabled,
            linked ?? LinkedToLayer
        );
}
