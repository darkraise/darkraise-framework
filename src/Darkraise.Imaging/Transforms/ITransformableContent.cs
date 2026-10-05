using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Imaging.Transforms;

// Seam (doc 08 §Per-type transform application): the adapter a parametric content unit (doc 07 text /
// shape / placed) implements so a Free-Transform map lands on it WITHOUT rasterizing. Text composes an
// affine into its editable content transform and stays editable (FR-DOC-11); shapes bake an affine into
// their geometry; placed content composes into its exact matrix (FR-DOC-12, 10%→100% returns to identity).
// TextContent, ShapeContent and PlacedContent all implement this. A map a carrier cannot represent — a
// homography on any of the three — returns false, and the caller issues a typed rejection it turns into a
// rasterize prompt.
public interface ITransformableContent
{
    // Produce a copy of this content with `model` applied, returning the transformed content of the SAME
    // concrete type (so the owning layer can swap it back in). Returns false — leaving `transformed` null
    // — when the content cannot represent the requested map, e.g. a homography or warp on text that only
    // composes affines: the caller then falls back to offering a rasterize. Passing the full TransformModel
    // rather than a bare Matrix3x2D lets a content unit accept affines while rejecting projective/mesh maps.
    bool TryApplyTransform(
        in TransformModel model,
        [NotNullWhen(true)] out ITransformableContent? transformed
    );
}
