using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Compositing;

public interface ICompositeProvider
{
    // Level-0 composite of one tile into dst (straight BGRA at the revision depth). False ⇒ transparent.
    // A provider that honours ct throws OperationCanceledException from it; Compositor.CompositeTile's
    // catch releases the tile it rented, so nothing is cached.
    bool RenderBaseTile(DocumentRevision revision, TileIndex tile, Span<byte> dst, CancellationToken ct = default);

    /// <summary>
    /// Render a pyramid level DIRECTLY rather than letting the compositor derive it by downsampling
    /// level 0. False => the caller derives as before, which is what every provider but Develop does.
    /// <para>Develop needs this because a parameter change invalidates the whole composite: deriving
    /// level k would re-run the pipeline over every full-resolution pixel on every slider frame, which
    /// is the <c>recomposite.full</c> budget (250 ms) per frame against NFR-04's 30 fps.</para>
    /// </summary>
    bool TryRenderLevelTile(
        DocumentRevision revision,
        int level,
        TileIndex tile,
        Span<byte> dst,
        CancellationToken ct = default
    ) => false;
}
