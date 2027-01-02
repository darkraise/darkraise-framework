using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

public enum LayerMutationKind
{
    Pixels,
    Transparency,
    Position,
    Structure,
}

public sealed class CommandContext
{
    private readonly RevisionChain _chain;
    private readonly DfpUnknownNodeSidecar? _unknownNodes;
    private readonly List<OperationWarning> _warnings = new();

    // Every revision built by With is either published (owned by the chain) or released in
    // Document.ExecuteAsync's finally — so a command that throws after With, or calls With more than
    // once, never leaks the addref'd tree of an unpublished revision.
    private readonly List<DocumentRevision> _created = new();

    // Every SurfaceWriter a command completes records its delta here; Document.FinalizeDeltas (run in
    // the command's cleanup-finally, after the publish decision) hands each freshly-written tile to its
    // adopting revision and releases the pre-images. A command may write more than one surface (depth
    // conversion converts every raster layer; a merge rasterizes a subtree), so this is a list.
    private readonly List<TileDeltaSet> _deltas = new();
    private RectI _dirty; // zero rect ⇒ IsEmpty true

    internal CommandContext(
        DocumentRevision rev,
        RevisionChain chain,
        TileStore store,
        EngineDiagnostics diag,
        Darkraise.Imaging.Color.ColorEngine color,
        ITextBackend? text,
        IProgress<OperationProgress>? progress,
        CancellationToken ct,
        bool isPreview = false,
        DfpUnknownNodeSidecar? unknownNodes = null
    )
    {
        Revision = rev;
        _chain = chain;
        Store = store;
        Diagnostics = diag;
        Color = color;
        Text = text;
        Progress = progress;
        Cancellation = ct;
        IsPreview = isPreview;
        _unknownNodes = unknownNodes;
    }

    public DocumentRevision Revision { get; }

    // True for one transient frame of a live gesture (Document.PreviewInteractiveAsync), false for the
    // commit that ends it. Almost every command ignores this: preview and commit are the same work and
    // the volatile publish is the only difference. It exists for the ones where the on-canvas preview
    // comes from somewhere else entirely -- Develop composites through its source pyramid, so a preview
    // frame need only publish the parameters, and re-rendering the base layer would be a
    // full-resolution render per frame that nothing ever displays.
    public bool IsPreview { get; }
    public EngineDiagnostics Diagnostics { get; }
    internal TileStore Store { get; }

    // The runtime's profile registry and transform cache. A command that converts colour must go
    // through this one rather than building its own, or it resolves against an empty registry and
    // silently falls back to sRGB for every embedded profile the document actually carries.
    internal Darkraise.Imaging.Color.ColorEngine Color { get; }
    internal ITextBackend? Text { get; }
    public IProgress<OperationProgress>? Progress { get; }
    public CancellationToken Cancellation { get; }
    internal RectI DirtyRegion => _dirty;
    internal IReadOnlyList<OperationWarning> Warnings => _warnings;
    internal IReadOnlyList<DocumentRevision> CreatedRevisions => _created;

    /// <summary>An id no layer of the document has, whoever chose the ids that are there.</summary>
    public LayerId NewLayerId()
    {
        LayerId id;
        do
        {
            id = _chain.NextLayerId();
        } while (Revision.FindLayer(id) is not null);
        return id;
    }

    public ulong NextContentVersion() => (ulong)_chain.NextContentVersion();

    /// <summary>The number for a selection mask this command makes active: the document's next, never reused.</summary>
    public ulong NextSelectionVersion() => _chain.NextSelectionVersion();

    public SurfaceWriter OpenWriter(TileSurface source) => new(source, Store);

    public void RecordDelta(TileDeltaSet delta) => _deltas.Add(delta);

    // Failure/cancel/no-op cleanup (run unconditionally in the command's finally): hand every
    // freshly-written tile to its adopting revision (drop the writer's transient Rent ref via
    // ReleaseAfters), then release the Before pre-images (Dispose). On the successful-publish path the
    // deltas are taken by TakeDeltasForHistory before the finally, so this loop is empty then — the
    // pre-images live on in the history entry's bundle instead of being disposed here.
    internal void FinalizeDeltas()
    {
        foreach (var delta in _deltas)
        {
            delta.ReleaseAfters();
            delta.Dispose();
        }
    }

    // Successful-publish path, called after the publish decision and before the finally: perform the
    // writer→revision After handoff (ReleaseAfters, as always) but hand the sets — with their live
    // Before pre-images — to the caller for the history bundle instead of disposing them. Clearing the
    // list leaves the finally's FinalizeDeltas an empty no-op, so the once-guards stay airtight
    // (ReleaseAfters runs exactly once here; Dispose never runs on the success path).
    internal TileDeltaSet[] TakeDeltasForHistory()
    {
        var taken = _deltas.ToArray();
        foreach (var delta in taken)
            delta.ReleaseAfters();
        _deltas.Clear();
        return taken;
    }

    public void MarkDirty(RectI region) => _dirty = _dirty.IsEmpty ? region : RectI.Union(_dirty, region);

    public void MarkWholeCanvas() => MarkDirty(new RectI(0, 0, Revision.CanvasSize.Width, Revision.CanvasSize.Height));

    public void AddWarning(OperationWarning w) => _warnings.Add(w);

    public LayerNode RequireLayer(LayerId id) =>
        Revision.FindLayer(id)
        ?? throw new InvalidLayerOperationException(LayerOperationError.UnknownLayer, $"No layer {id.Value}");

    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Part of the CommandContext instance API (callers write ctx.EnsureUnlocked); " + "not a static utility."
    )]
    public void EnsureUnlocked(LayerNode node, LayerMutationKind kind)
    {
        var need = kind switch
        {
            LayerMutationKind.Pixels => LayerLocks.Pixels,
            LayerMutationKind.Transparency => LayerLocks.Transparency,
            LayerMutationKind.Position => LayerLocks.Position,
            _ => LayerLocks.None,
        };
        if (need != LayerLocks.None && (node.Locks & need) != 0)
            throw new LayerLockedException(node.Locks, $"Layer {node.Name} is locked for {kind}");
    }

    /// <summary>Builds the next revision from <see cref="Revision"/> and what a command changes of it.</summary>
    /// <exception cref="DocumentLimitException">
    /// The document could not be saved with the change, or its file not be opened again. A preview is not checked: the command
    /// that ends its gesture is.
    /// </exception>
    public DocumentRevision With(
        GroupLayer? root = null,
        ColorDepth? depth = null,
        DocumentColorType? colorType = null,
        ColorProfileId? profile = null,
        ImmutableArray<Guide>? guides = null,
        ImmutableArray<AlphaChannel>? channels = null,
        DocumentSelection? selection = null,
        double? ppi = null,
        SizeI? canvasSize = null,
        Develop.DevelopState? develop = null,
        ImmutableArray<Slice>? slices = null
    )
    {
        if (!IsPreview)
            DfpDocumentSerializer.CheckChange(
                Revision,
                root ?? Revision.Root,
                channels ?? Revision.AlphaChannels,
                guides ?? Revision.Guides,
                canvasSize ?? Revision.CanvasSize,
                ppi ?? Revision.Ppi,
                _unknownNodes
            );
        var rev = new DocumentRevision(
            _chain.NextId(),
            canvasSize ?? Revision.CanvasSize,
            ppi ?? Revision.Ppi,
            depth ?? Revision.Depth,
            colorType ?? Revision.ColorType,
            profile ?? Revision.Profile,
            root ?? Revision.Root,
            channels ?? Revision.AlphaChannels,
            guides ?? Revision.Guides,
            Revision.Metadata,
            selection ?? Revision.Selection,
            develop ?? Revision.Develop,
            (long)NextContentVersion(),
            slices: slices ?? Revision.Slices
        );
        _created.Add(rev);
        return rev;
    }

    internal DocumentRevision WithTransformPreview(Transforms.TransformPreview preview)
    {
        var rev = Revision.WithTransformPreview(preview, _chain.NextId(), (long)NextContentVersion());
        _created.Add(rev);
        return rev;
    }
}
