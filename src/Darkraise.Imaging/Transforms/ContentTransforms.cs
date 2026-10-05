using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;

namespace Darkraise.Imaging.Transforms;

// Shared T6-adapter routing for every command that transforms a layer subtree (doc 08 §Per-type transform
// application). A parametric content carrier — text, shape and placed, all via the ITransformableContent
// adapter — transforms WITHOUT rasterizing: the affine (or perspective) composes into the content's own
// transform and the layer stays parametric and re-editable (FR-DOC-11, FR-DOC-12). Returns null when the
// node has no adapter (a raster or group, which every caller handles directly) or when the content cannot
// represent the map (e.g. a projective map on text or placed content). The caller then keeps its existing
// pass-through or issues a typed rasterize rejection. One home for the node-rebuild switch that Free
// Transform (X8 PerTypeTransform), Move/nudge (X7), Canvas Rotate-Flip (X5), and Image Size (X3) share.
internal static class ContentTransforms
{
    internal static LayerNode? TryApply(LayerNode node, in Matrix3x2D matrix, CommandContext ctx) =>
        TryApply(node, TransformModel.Affine(matrix), ctx);

    internal static LayerNode? TryApply(LayerNode node, in TransformModel model, CommandContext ctx)
    {
        if (ContentAdapter(node) is not { } adapter)
            return null;
        if (!adapter.TryApplyTransform(model, out var transformed))
            return null;
        object content = transformed;
        var common = node.Common with { ContentVersion = ctx.NextContentVersion() };
        return node switch
        {
            TextLayer => new TextLayer(common, (Text.TextContent)content),
            ShapeLayer => new ShapeLayer(common, (Vector.ShapeContent)content),
            LinkedLayer l => new LinkedLayer(common, (PlacedContent)content, l.LinkPath),
            PlacedLayer => new PlacedLayer(common, (PlacedContent)content),
            _ => null,
        };
    }

    // True when the node carries content implementing the T6 adapter (text, shape and placed all do).
    internal static ITransformableContent? ContentAdapter(LayerNode node) =>
        ContentObject(node) as ITransformableContent;

    private static object? ContentObject(LayerNode node) =>
        node switch
        {
            TextLayer t => t.Content,
            ShapeLayer s => s.Content,
            PlacedLayer p => p.Content,
            _ => null,
        };
}
