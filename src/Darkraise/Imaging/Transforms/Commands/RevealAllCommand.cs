using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Transforms.Commands;

// Reveal All (doc 08 §Crop tool: "a later RevealAllCommand ... re-expands the crop"): grows the canvas to
// the union of every layer's content bounds and the current canvas — it only ever grows, since the
// current canvas is always one operand of the union. Content already fully on-canvas (or a document with
// no content at all) is a no-op. Reuses CanvasReanchor.Apply with the union's top-left as the
// origin shift — the same non-destructive re-anchoring path Canvas Size uses.
public sealed class RevealAllCommand : DocumentCommand
{
    public override string DisplayName => "Reveal All";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var rev = ctx.Revision;
        var oldCanvas = rev.CanvasSize;
        var canvasRect = new RectI(0, 0, oldCanvas.Width, oldCanvas.Height);
        var union = RectI.Union(ContentBoundsOf(rev.Root, rev.Ppi, ctx.Text), canvasRect);

        if (union == canvasRect)
            return ctx.Revision; // every layer already fits on-canvas (or there is no content)

        var newSize = new SizeI(union.Width, union.Height);
        DocumentLimits.Validate(newSize); // throws before any mutation (D20 caps)

        return CanvasReanchor.Apply(ctx, newSize, -union.X, -union.Y, extensionColor: null);
    }

    private static RectI ContentBoundsOf(LayerNode node, double ppi, ITextBackend? text)
    {
        RectI union = default;
        bool any = false;
        Accumulate(node, ppi, text, ref union, ref any);
        return union;
    }

    // Mirrors TransformGeometry.AccumulateContentBounds's shape, but walks the whole tree instead of an
    // explicit target list and never throws on empty — RevealAll's no-op path needs a graceful "no
    // content" result (folds into the current canvas rect via RectI.Union), not EmptyTarget.
    private static void Accumulate(LayerNode node, double ppi, ITextBackend? text, ref RectI union, ref bool any)
    {
        switch (node)
        {
            case RasterLayer raster:
                var bounds = new RectI(raster.Offset.X, raster.Offset.Y, raster.Surface.Size.Width, raster.Surface.Size.Height);
                union = any ? RectI.Union(union, bounds) : bounds;
                any = true;
                break;
            case GroupLayer group:
                foreach (var child in group.Children)
                    Accumulate(child, ppi, text, ref union, ref any);
                break;
            default:
                if (TransformGeometry.ParametricInkBounds(node, ppi, text) is { } ink)
                {
                    int x = (int)Math.Floor(ink.X),
                        y = (int)Math.Floor(ink.Y);
                    var covering = new RectI(
                        x,
                        y,
                        (int)Math.Ceiling(ink.X + ink.Width) - x,
                        (int)Math.Ceiling(ink.Y + ink.Height) - y
                    );
                    union = any ? RectI.Union(union, covering) : covering;
                    any = true;
                }
                break;
        }
    }
}
