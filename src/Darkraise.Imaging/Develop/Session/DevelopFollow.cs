using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// How a geometry command keeps Develop following the source (spec §3.2): it composes its document map
/// into the geometry and records the base layer's new shape. A command that skips this leaves the
/// base reshaped behind Develop's back, and the next entry re-captures (D114).
/// </summary>
internal static class DevelopFollow
{
    /// <summary>For a command that moves the whole document by <paramref name="documentMap"/>. Null
    /// when the revision has no develop state, which <c>ctx.With</c> reads as "keep".</summary>
    internal static DevelopState? After(
        DocumentRevision before,
        Matrix3x2D documentMap,
        GroupLayer newRoot,
        bool claimMovedPixels = true
    )
    {
        if (before.Develop is not { } state)
            return null;
        // A state that already disagrees with its base layer must stay stale so entry re-captures;
        // composing onto it would stamp a fresh base shape over the mismatch (D114).
        if (
            state.BaseShape is not { } recorded
            || before.FindLayer(state.BaseLayerId) is not RasterLayer previous
            || DevelopBaseShape.Of(previous) != recorded
        )
            return null;
        var moved = Find(newRoot, state.BaseLayerId) as RasterLayer;
        var next = state with
        {
            Geometry = state.Geometry.Then(documentMap, state.Source.Pixels.Size),
            BaseShape = moved is not null ? DevelopBaseShape.Of(moved) : state.BaseShape,
        };
        // A geometric move of pixels Develop wrote is still Develop's output, so the next bake must not
        // warn that it discarded edits (BaseLayerEditsDiscarded). Pixels someone painted, and a canvas
        // fill, stay unclaimed.
        if (
            claimMovedPixels
            && moved is not null
            && before.FindLayer(state.BaseLayerId) is RasterLayer old
            && !ReferenceEquals(old.Surface, moved.Surface)
            && (
                ReferenceEquals(old.Surface, state.Source.Pixels)
                || ReferenceEquals(old.Surface, state.CommittedPixels)
            )
        )
            next = next with
            {
                CommittedPixels = moved.Surface,
                CommittedPixelsHash = DevelopPixelDigest.OfSurface(moved.Surface),
            };
        return next;
    }

    /// <summary>For a per-layer command: composes only when the base layer itself was rewritten, with
    /// the map <paramref name="mapOf"/> derives from its old and new nodes.</summary>
    internal static DevelopState? AfterBaseMoved(
        DocumentRevision before,
        GroupLayer newRoot,
        Func<RasterLayer, RasterLayer, Matrix3x2D> mapOf
    )
    {
        if (
            before.Develop is not { } state
            || before.FindLayer(state.BaseLayerId) is not RasterLayer old
            || Find(newRoot, state.BaseLayerId) is not RasterLayer moved
            || ReferenceEquals(old, moved)
        )
            return null;
        return After(before, mapOf(old, moved), newRoot);
    }

    private static LayerNode? Find(LayerNode node, LayerId id)
    {
        if (node.Id == id)
            return node;
        if (node is GroupLayer group)
            foreach (var child in group.Children)
                if (Find(child, id) is { } found)
                    return found;
        return null;
    }
}
