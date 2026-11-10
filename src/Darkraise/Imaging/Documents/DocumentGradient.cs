using Darkraise.Imaging.Ops.Paint;

namespace Darkraise.Imaging.Documents;

// The gradient drag's entry point (FR-TOOL-06). Kept in its own partial so the feature adds no lines to
// Document.cs, exactly as DocumentShape.cs does for shapes. Thin: the session pins the baseline in its
// own constructor.
public sealed partial class Document
{
    /// <param name="spec">
    /// <b><c>Darkraise.Imaging.Ops.Paint.GradientSpec</c>, fully qualified on purpose.</b> Inside this
    /// namespace the bare name <c>GradientSpec</c> resolves to the fill-layer type in
    /// <c>Darkraise.Imaging.Documents</c>, which carries no alpha track and no dither flag — and it would
    /// compile.
    /// </param>
    /// <param name="target">The raster layer the gradient fills.</param>
    /// <param name="shape">The gradient geometry.</param>
    /// <param name="reverse">Whether the stops run from end to start.</param>
    /// <param name="dither">Whether the 8-bit quantize applies the hash dither.</param>
    /// <param name="opacity">The fill opacity, 0 to 1.</param>
    public IGradientSession BeginGradient(
        LayerId target,
        Ops.Paint.GradientSpec spec,
        GradientShape shape,
        bool reverse,
        bool dither,
        float opacity
    ) => BeginGradient(target, spec, shape, reverse, dither, opacity, PaintTargetKind.LayerPixels);

    /// <summary>The gradient drag over <paramref name="targetKind"/>: the layer's pixels, or its mask in grey (D138).</summary>
    public IGradientSession BeginGradient(
        LayerId target,
        Ops.Paint.GradientSpec spec,
        GradientShape shape,
        bool reverse,
        bool dither,
        float opacity,
        PaintTargetKind targetKind
    )
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new GradientSession(this, target, spec, shape, reverse, dither, opacity, targetKind);
    }
}
