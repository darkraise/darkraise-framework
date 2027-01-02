using System.Collections.Concurrent;
using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Documents;

public enum DocumentLifecycle
{
    Opened,
    Closed,
}

public sealed class DocumentLifecycleEventArgs(Document document, DocumentLifecycle change) : EventArgs
{
    public Document Document { get; } = document;
    public DocumentLifecycle Change { get; } = change;
}

public sealed partial class DocumentManager
{
    private readonly EngineRuntime _runtime;
    private readonly ConcurrentDictionary<DocumentId, Document> _docs = new();

    internal DocumentManager(EngineRuntime runtime)
    {
        _runtime = runtime;
        PlacedSources = new Formats.PlacedSourceLoader(this);
    }

    public Formats.PlacedSourceLoader PlacedSources { get; }

    public IReadOnlyList<Document> OpenDocuments
    {
        get
        {
            var snapshot = new List<Document>(_docs.Count);
            foreach (var doc in _docs.Values)
                snapshot.Add(doc);
            return snapshot;
        }
    }
    public event EventHandler<DocumentLifecycleEventArgs>? Changed;

    internal Document? Find(DocumentId id) => _docs.TryGetValue(id, out var doc) ? doc : null;

    public Task<Document> CreateAsync(
        SizeI size,
        double ppi,
        ColorDepth depth,
        ColorProfileId profile,
        BackgroundFill background,
        CancellationToken ct = default
    )
    {
        DocumentLimits.Validate(size);
        if (!double.IsFinite(ppi) || ppi <= 0)
            throw new ArgumentOutOfRangeException(nameof(ppi), ppi, "The pixels per inch must be a positive number.");
        var format = ColorMapping.ToTileFormat(depth);
        ulong fill = ColorMapping.ResolveFill(background, format);
        var content = TileSurface.CreateUniform(size, format, fill, _runtime.Store);
        // Revision-0 is a single background raster under the root. LayerId(1) is fixed here because
        // the RevisionChain (owner of NextLayerId) does not exist until Document is constructed; the
        // chain seeds its allocator from this tree so the next allocated id is 2.
        var background0 = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            content,
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(background0));
        var rev0 = DocumentRevision.CreateInitial(new RevisionId(0), size, ppi, depth, profile, root);
        var doc = new Document(_runtime, DocumentId.New(), rev0);
        _docs[doc.Id] = doc;
        Changed?.Invoke(this, new DocumentLifecycleEventArgs(doc, DocumentLifecycle.Opened));
        return Task.FromResult(doc);
    }

    /// <summary>
    /// Creates a document whose revision-0 background adopts <paramref name="content"/> instead of a
    /// uniform fill (FR-INT-03). Tile ownership follows the same handoff as the open path: the revision
    /// constructor AddRefs every adopted tile, so whoever produced <paramref name="content"/> still owns
    /// its own transient reference and must release it exactly once after this returns — for a clipboard
    /// decode that is ClipboardDecodeResult.Dispose.
    /// </summary>
    public Task<Document> CreateFromSurfaceAsync(
        TileSurface content,
        double ppi,
        ColorDepth depth,
        ColorProfileId profile,
        CancellationToken ct = default
    ) => CreateFromSurfaceAsync(content, ppi, depth, profile, slices: null, ct);

    /// <summary>
    /// Creates a document from <paramref name="content"/>, as
    /// <see cref="CreateFromSurfaceAsync(TileSurface, double, ColorDepth, ColorProfileId, CancellationToken)"/> does, which has
    /// <paramref name="slices"/> from the start, with no history entry.
    /// </summary>
    /// <param name="content">The background; the caller keeps its own reference and releases it after this returns.</param>
    /// <param name="ppi">The document's pixels per inch.</param>
    /// <param name="depth">The document's colour depth, which <paramref name="content"/> has too.</param>
    /// <param name="profile">The document's colour profile.</param>
    /// <param name="slices">The document's slices; null for none.</param>
    /// <param name="ct">Cancels the creation.</param>
    /// <returns>The new document, open in this manager.</returns>
    public async Task<Document> CreateFromSurfaceAsync(
        TileSurface content,
        double ppi,
        ColorDepth depth,
        ColorProfileId profile,
        ImmutableArray<Slice>? slices,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(content);
        ct.ThrowIfCancellationRequested();
        var size = content.Size;
        DocumentLimits.Validate(size);
        // Buffer handles are indices into one runtime's pool, and the public TileSurface.CreateUniform
        // overload leaves Store null outright. Either surface adopts without complaint and only fails at
        // the first render — as a null reference, or as another document's pixels.
        if (!ReferenceEquals(content.Store, _runtime.Store))
            throw new ArgumentException("Surface was not created by this engine runtime's tile store.", nameof(content));
        // A mismatch would leave DocumentRevision.Format (derived from depth) disagreeing with every
        // tile in the tree, which reads as wrong pixels rather than as a failure.
        if (content.Format != ColorMapping.ToTileFormat(depth))
            throw new ArgumentException($"Surface format {content.Format.Depth} does not match depth {depth}.", nameof(depth));
        // Revision-0 is a single background raster under the root. LayerId(1) is fixed here because
        // the RevisionChain (owner of NextLayerId) does not exist until Document is constructed; the
        // chain seeds its allocator from this tree so the next allocated id is 2.
        var background0 = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            content,
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(background0));
        var rev0 = DocumentRevision.CreateInitial(new RevisionId(0), size, ppi, depth, profile, root);
        Document? doc = null;
        try
        {
            rev0 = DocumentRevision.ReplaceSlices(rev0, slices);
            doc = new Document(_runtime, DocumentId.New(), rev0);
            _docs[doc.Id] = doc;
            Changed?.Invoke(this, new DocumentLifecycleEventArgs(doc, DocumentLifecycle.Opened));
            return doc;
        }
        catch
        {
            // The revision constructor has AddRef'd every adopted tile, and the caller's own release
            // drops only its transient reference — so without this rollback a throw here pins the whole
            // image forever. CreateAsync needs no such guard: its content comes from
            // TileSurface.CreateUniform, which holds no buffer refs at all, while a caller-supplied
            // surface is buffer-backed.
            await RollbackRegistrationAsync(doc, rev0).ConfigureAwait(false);
            throw;
        }
    }

    // Undoes the registration window every open path shares — construct the Document, add it to the
    // map, raise Opened — after a throw inside it. Changed is public and its subscribers are app code,
    // so that throw is reachable from outside the engine.
    //
    // A bare revision.Release() is correct ONLY while no Document exists. Once one does, the revision
    // carries two references — the publishing one and HistoryLog's index -1 anchor (taken by TryRetain
    // in its constructor) — so a single release drops 2 to 1, ReleaseSurfaces never runs, and the leak
    // is byte-for-byte identical to no rollback at all. Un-registering is equally non-optional: a
    // half-open document left in the map hands engine teardown a revision this method already released.
    private async Task RollbackRegistrationAsync(Document? doc, DocumentRevision revision)
    {
        if (doc is null)
        {
            revision.Release();
            return;
        }
        // Deliberately not CloseAsync(doc.Id): that raises Closed, which would re-enter the very
        // subscriber whose throw brought us here.
        _docs.TryRemove(doc.Id, out _);
        await doc.CloseAsync().ConfigureAwait(false);
    }

    // doc 11 §Recovery-on-relaunch flow (Task 20): materializes a Document from a recovery store's
    // loaded revision, exactly the same registration shape as AdoptAsync (doc 10's open path). Forced
    // dirty regardless of the loaded revision's own history-less shape: the state was never actually
    // saved anywhere, so it must prompt for save exactly like a document edited since its last save. The
    // sidecar the snapshot carried rides along as AdoptAsync's does, so a later save re-emits it.
    internal async Task<Document> AdoptRecoveredAsync(
        DocumentRevision revision,
        Formats.Dfp.DfpUnknownNodeSidecar? unknownNodes = null
    )
    {
        Document? doc = null;
        try
        {
            doc = new Document(_runtime, DocumentId.New(), revision, unknownNodes, recoveredDirty: true);
            _docs[doc.Id] = doc;
            Changed?.Invoke(this, new DocumentLifecycleEventArgs(doc, DocumentLifecycle.Opened));
            return doc;
        }
        catch
        {
            await RollbackRegistrationAsync(doc, revision).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Closes a document. Work that was not saved is given up with it: the document's autosaved recovery data is
    /// deleted, and a later start does not offer it. A document still open when the engine is disposed keeps its
    /// recovery data. A document opened by <see cref="RecoveryManager.RecoverAsync"/> gives up the data it came from too.
    /// </summary>
    /// <param name="id">The document; one that is not open is ignored.</param>
    public Task CloseAsync(DocumentId id) => CloseAsync(id, discardRecovery: true);

    private async Task CloseAsync(DocumentId id, bool discardRecovery)
    {
        if (_docs.TryRemove(id, out var doc))
        {
            // Drain any in-flight recovery snapshot before the revision teardown below: its Pin() must
            // resolve against a still-live revision, not one this teardown has already zeroed.
            _runtime.Recovery.PrepareForClose(id, discardRecovery);
            await doc.CloseAsync().ConfigureAwait(false);
            Changed?.Invoke(this, new DocumentLifecycleEventArgs(doc, DocumentLifecycle.Closed));
        }
    }

    internal async Task CloseAllAsync()
    {
        // A document without unsaved work leaves nothing to offer, also when the save's own mark is still queued.
        foreach (var (id, doc) in _docs)
            await CloseAsync(id, discardRecovery: !doc.History.IsDirty).ConfigureAwait(false);
    }
}
