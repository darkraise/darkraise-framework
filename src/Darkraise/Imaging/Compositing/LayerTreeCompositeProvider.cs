using System.Collections.Concurrent;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Compositing;

public sealed class LayerTreeCompositeProvider : ICompositeProvider
{
    private readonly ConcurrentDictionary<TileFormat, LayerCompositor> _byFormat = new();
    private readonly ITextBackend? _text;

    /// <summary>Creates a provider whose text layers are laid out by <paramref name="text"/>.</summary>
    public LayerTreeCompositeProvider(ITextBackend? text) => _text = text;

    private LayerCompositor For(TileFormat format) => _byFormat.GetOrAdd(format, f => new LayerCompositor(f, _text));

    public bool RenderBaseTile(DocumentRevision revision, TileIndex tile, Span<byte> dst, CancellationToken ct = default)
    {
        var compositor = For(revision.Format);
        return revision.TransformPreview is { } preview && preview.TouchesTile(0, tile)
            ? compositor.CompositePreviewTile(revision, preview, 0, tile, dst, ct)
            : compositor.CompositeRootTile(revision, tile, dst, ct);
    }

    /// <summary>
    /// A transform preview is drawn straight at the viewport's level, because deriving that level from level 0
    /// would recomposite the whole transformed area at full resolution on every frame. Only tiles that can
    /// show what the preview changes are drawn this way; every other tile is derived exactly as before, so no
    /// draft tile ever lands outside the region the preview dirties.
    /// </summary>
    public bool TryRenderLevelTile(
        DocumentRevision revision,
        int level,
        TileIndex tile,
        Span<byte> dst,
        CancellationToken ct = default
    )
    {
        if (revision.TransformPreview is not { } preview || !preview.TouchesTile(level, tile))
            return false;
        For(revision.Format).CompositePreviewTile(revision, preview, level, tile, dst, ct);
        return true;
    }
}
