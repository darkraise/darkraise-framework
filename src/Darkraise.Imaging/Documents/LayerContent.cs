// Content carriers for the non-raster layer kinds. LiveFilterContent stays dormant — an opaque round-trip
// through the Stage 5 `.dfp` STJ layer until Stage 9 gives it a typed model.
using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

// doc 08 placed/smart objects, FR-DOC-12: the layer keeps its SOURCE pixels untouched plus an affine
// placement matrix mapping source-pixel space onto the canvas. Every transform composes into the matrix
// instead of resampling, so repeated transforms accumulate no resampling loss — scale to 10%, commit,
// scale back to 100%, commit, and the matrix is identity again with the original bytes still behind it.
// A null Source is an empty carrier: it renders nothing and has no bounds.
public sealed record PlacedContent : ITransformableContent
{
    public TileSurface? Source { get; init; }

    public Matrix3x2D Transform { get; init; } = Matrix3x2D.Identity;

    public static readonly PlacedContent Empty = new();

    // Free-Transform adapter (doc 07 §Transform adapter): the canvas-space affine lands AFTER the content's
    // existing placement, exactly as it does for text. The placement is an affine, so a projective/mesh map
    // cannot be represented and is rejected — the caller offers a rasterize.
    public bool TryApplyTransform(
        in TransformModel model,
        [NotNullWhen(true)] out ITransformableContent? transformed
    )
    {
        if (model is not AffineTransform affine)
        {
            transformed = null;
            return false;
        }
        transformed = this with { Transform = affine.Matrix * Transform };
        return true;
    }
}

public sealed record LiveFilterContent(string OpaquePayload) // doc 07 smart filters (Stage 9)
{
    public static readonly LiveFilterContent Empty = new(string.Empty);
}
