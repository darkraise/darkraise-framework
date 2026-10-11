using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

public abstract record MaskInitialContent
{
    public sealed record RevealAll : MaskInitialContent;

    public sealed record HideAll : MaskInitialContent;

    public sealed record FromSelection : MaskInitialContent; // doc 04 wires in Stage 4

    public sealed record FromSurface(MaskSurface Surface) : MaskInitialContent;
}
