using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

/// <summary>
/// Top-level GI image record. Carries the full header verbatim (including reserved fields)
/// so the writer can re-emit byte-identical files.
/// </summary>
public sealed record GiImage(
    int Version,
    int StartX,
    int StartY,
    int FinishX,
    int FinishY,
    BitMasks Masks,
    GiType Type,
    uint Reserved1,
    uint Reserved2,
    uint Reserved3,
    uint Reserved4,
    IReadOnlyList<GiLayer> Layers
)
{
    public int Width => FinishX - StartX;
    public int Height => FinishY - StartY;
}
