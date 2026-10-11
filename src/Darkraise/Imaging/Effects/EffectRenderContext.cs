using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Effects;

// The per-tile inputs a layer-effect pass reads (doc 07 §Public API sketch). The compositor extracts the
// layer's masked alpha as a Q16 coverage field over a work region — the composited tile inflated on every
// side by `Outset` (= MeasureOutset) so offset shadows and blur halos beyond the content are covered — and
// passes the tile's own compositing accumulator `Unit` (T×T straight RGBA float) for the passes to blend
// into. The tile window sits at [Outset, Outset + T) within the work region.
internal readonly struct EffectRenderContext(
    int[] cover,
    int width,
    int height,
    int outset,
    float[] unit,
    LayerEffectStack effects,
    double scale
)
{
    // Masked content alpha over the work region, row-major (Width × Height), Q16 (0..65535).
    public int[] Cover { get; } = cover;
    public int Width { get; } = width;
    public int Height { get; } = height;

    // Inset of the composited tile within the work region on each side (= MeasureOutset).
    public int Outset { get; } = outset;

    // The layer's own compositing unit (T×T straight RGBA float); passes blend under/over the content here.
    public float[] Unit { get; } = unit;
    public LayerEffectStack Effects { get; } = effects;
    public double Scale { get; } = scale;
}
