using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Rendering;

namespace Darkraise.Imaging.Text;

// Free-Transform adapter math for text (doc 07 §Transform adapter, FR-DOC-11). An affine composes into the
// content's editable Transform so the layer stays parametric and re-editable — re-rasterization from the
// updated matrix keeps glyphs crisp (D25). A projective/mesh map cannot be represented by an affine content
// transform, so it is rejected and the caller offers a rasterize instead.
internal static class TextTransformable
{
    internal static bool TryCompose(
        TextContent content,
        in TransformModel model,
        [NotNullWhen(true)] out ITransformableContent? transformed
    )
    {
        if (model is not AffineTransform affine)
        {
            transformed = null; // homography/warp: only affines compose into editable text
            return false;
        }
        // The applied canvas-space affine lands after the content's existing map (M · existing): the content
        // was already positioned by its own transform, and M additionally maps it in canvas space.
        transformed = content with
        {
            Transform = affine.Matrix * content.Transform,
        };
        return true;
    }
}
