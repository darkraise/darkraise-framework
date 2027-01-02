using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Scheduling;

namespace Darkraise.Imaging.Documents;

public readonly record struct DocumentId(Guid Value)
{
    public static DocumentId New() => new(Guid.NewGuid());
}

public sealed class DocumentChangedEventArgs(DocumentRevision revision, RectI dirtyRegion) : EventArgs
{
    public DocumentRevision Revision { get; } = revision;
    public RectI DirtyRegion { get; } = dirtyRegion;
}

public sealed partial class Document : IDisposable
{
    private readonly EngineRuntime _runtime;
    private readonly RevisionChain _revisions;
    private readonly SemaphoreSlim _writeGate = new(1, 1); // enforces single-writer per document
    private readonly Lock _lazyGate = new(); // guards the lazy Compositor/RenderDirector inits

    // Interactive scrub state (doc 00 §Two-tier operation model). Single-slot: one gesture at a time,
    // driven from the single UI thread. _interactiveActive is the CAS gate; _interactiveBaseline is the
    // pinned session baseline (an extra reference taken by Revisions.Pin in BeginInteractive) that
    // commit and cancel republish, then release exactly once via _interactivePinReleased.
    private DocumentRevision? _interactiveBaseline;
    private int _interactivePinReleased; // Interlocked exactly-once guard for the baseline pin
    private int _interactiveActive; // 0 = idle, 1 = a scrub session is live

    // A gesture's commit republishes its baseline, overwriting anything published while it was live;
    // content-aware fill reads this to refuse rather than be overwritten.
    internal bool IsInteractiveSessionLive => Volatile.Read(ref _interactiveActive) == 1;

    public const string ReadOnlyFailureCode = "read-only";

    private string? _readOnlyReason;

    /// <summary>
    /// Non-null makes the document read-only: commands fail with <see cref="ReadOnlyFailureCode"/> and this
    /// reason, and gestures cannot begin. Set by the host, before or after load. Undo and redo stay allowed.
    /// </summary>
    public string? ReadOnlyReason
    {
        get => Volatile.Read(ref _readOnlyReason);
        set => Volatile.Write(ref _readOnlyReason, value);
    }

    private void ThrowIfReadOnly()
    {
        if (ReadOnlyReason is { } reason)
            throw new DocumentReadOnlyException(reason);
    }

    // Serialises the failed-commit revival, which runs with NO write gate held, against CloseAsync,
    // which runs inside it. Held only across a handful of field writes and never across an await, so
    // nothing waits behind it for long.
    private readonly Lock _interactiveStateGate = new();

    // Set by CloseAsync, holding both _interactiveStateGate and the write gate, so either is enough to
    // read it. Past it there is no revision left to pin and no compositor left to install onto, so a
    // revival must stand down rather than resurrect either.
    private bool _closed;

    // The only way into the write gate. A caller that was already waiting when the document closed gets
    // the gate once the close is through with it, and has to learn that here: the revision it would
    // write on is gone.
    private async Task EnterWriteGateAsync(CancellationToken ct)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        if (!_closed)
            return;
        _writeGate.Release();
        throw new ObjectDisposedException(nameof(Document), "The document is closed.");
    }

    // Test seam: stalls the failed-commit revival at the exact close race point — before the pin it
    // takes with no write gate held — so a test can interleave a document close there deterministically.
    // Null in production. Mirrors RecoveryManager.BeforePinForTests, which exists for the same race one
    // path over.
    internal Action? BeforeRearmPinForTests;

    // Test seam: runs between the stamp read and the pin in PinForComposite, so a test can publish and
    // invalidate in exactly the gap a stamp read after the pin would leave open. Null in production.
    internal Action? BetweenStampAndPinForTests;

    /// <summary>
    /// Installs a develop source the document did not capture for itself, publishing it onto the current
    /// revision. Used by the raw open (DocumentManager.OpenRawAsync), where the pristine pixels arrive
    /// from the decoder rather than from a layer this document already had -- the document is in develop
    /// state from the instant it exists, because a raw file is not a picture until it has been developed.
    /// </summary>
    internal void SeedDevelopSource(DevelopSource source)
    {
        var revision = _revisions.Current;
        var state = (revision.Develop ?? BuildDevelopState(revision)) with
        {
            Source = source,
            CameraProfiles = _runtime.CameraProfiles,
        };
        PublishDevelop(revision, state);
    }

    /// <summary>Installs a develop source directly, for tests that need a source shape the production
    /// capture path cannot produce for them. Delegates so the refcount dance lives in one place.</summary>
    internal void SeedDevelopSourceForTests(DevelopSource source) => SeedDevelopSource(source);

    /// <summary>The bottom raster layer's surface, so a test can reuse it as a develop source.</summary>
    internal Darkraise.Imaging.Tiles.TileSurface BaseRasterForTests() =>
        _revisions.Current.Root.Children[0] is RasterLayer raster
            ? raster.Surface
            : throw new InvalidOperationException("The bottom layer is not a raster layer.");

    // The footprint the PREVIOUS interactive preview marked. The composite cache is keyed on (level,
    // tile) with no revision in it, and every preview rebuilds from the shared baseline — so revision N
    // differs from N−1 across exactly region(N−1) ∪ region(N), and invalidating only region(N) leaves
    // N−1's pixels cached in the band it vacated. Carrying ONE step is exactly sufficient; accumulating
    // the whole gesture would creep back toward the whole canvas on a long drag, which is the cost this
    // version exists to remove. Touched only on the writer lane, so it needs no interlock.
    private RectI _previewDirty;

    internal Document(
        EngineRuntime runtime,
        DocumentId id,
        DocumentRevision revision0,
        Formats.Dfp.DfpUnknownNodeSidecar? unknownNodes = null,
        bool recoveredDirty = false,
        string? sourceFingerprint = null
    )
    {
        _runtime = runtime;
        _layerTree = new(_runtime.Text);
        Id = id;
        _revisions = new RevisionChain(revision0, HighestUnknownNodeId(unknownNodes));
        History = new HistoryLog(this, recoveredDirty); // pins revision0 as the index -1 anchor
        if (runtime.UndoSteps is { } steps)
            History.Capacity = steps;
        UnknownNodes = unknownNodes;
        SourceFingerprint = sourceFingerprint;
    }

    // A preserved unknown node is absent from the live tree, so RevisionChain's own highest-id scan cannot
    // see it — yet its id is taken: the sidecar splices the node back at save. Seeding the layer-id
    // allocator above these ids too is what stops a later edit from minting a colliding id (doc 10
    // §Versioning).
    private static uint HighestUnknownNodeId(Formats.Dfp.DfpUnknownNodeSidecar? sidecar)
    {
        uint max = 0;
        if (sidecar is not null)
            foreach (var entry in sidecar.Entries)
                max = Math.Max(max, entry.Node.Id);
        return max;
    }

    public DocumentId Id { get; }
    public DocumentRevision CurrentRevision => _revisions.Current;
    public HistoryLog History { get; }
    public event EventHandler<DocumentChangedEventArgs>? Changed;

    internal RevisionChain Revisions => _revisions;
    internal EngineRuntime Runtime => _runtime;

    private Compositing.Compositor? _compositor;

    // One instance for the document's lifetime rather than one per install: it caches a LayerCompositor
    // (and that one's compiled adjustments) per tile format, which a fresh provider on every Develop
    // exit would throw away.
    private readonly Compositing.LayerTreeCompositeProvider _layerTree;

    internal Compositing.Compositor Compositor
    {
        get
        {
            if (_compositor is not null)
                return _compositor;
            // Double-checked lock: a concurrent first-composite must not double-register the
            // "composite-cache" eviction handler (a duplicate Compositor leaks it).
            lock (_lazyGate)
                return _compositor ??= new Compositing.Compositor(_layerTree, _runtime.Store);
        }
    }

    private Compositing.CompositeSampler? _composite;
    public Compositing.CompositeSampler Composite
    {
        get
        {
            if (_composite is not null)
                return _composite;
            lock (_lazyGate)
                return _composite ??= new Compositing.CompositeSampler(Compositor, _runtime.Text);
        }
    }

    /// <summary>
    /// Pins the current revision for compositing through this document's shared cache, reading the cache
    /// stamp first. Every caller that composites a document revision through <see cref="Composite"/> or
    /// the compositor behind it takes its revision here.
    /// </summary>
    public CompositePin PinForComposite()
    {
        int stamp = Compositor.TakeStamp();
        BetweenStampAndPinForTests?.Invoke();
        // Pin's TryRetain is an interlocked operation, and that is what orders the stamp read above before
        // the pin's confirming read of Current; a lock exit alone would not. Keep it a real Pin.
        var revision = _revisions.Pin();
        return new CompositePin(revision, stamp);
    }

    private LayerThumbnailRenderer? _thumbnails;
    public ILayerThumbnailRenderer Thumbnails
    {
        get
        {
            if (_thumbnails is not null)
                return _thumbnails;
            lock (_lazyGate)
                return _thumbnails ??= new LayerThumbnailRenderer(this);
        }
    }

    private Viewports.RenderDirector? _director;

    // Marching-ants outline cache (doc 04 §Delivery). Keyed on the Active mask's reference identity —
    // NOT Version alone: Version restarts at 1 on a fresh selection lineage after a deselect, so two
    // unrelated masks can share a Version and a Version-only key would serve stale ants across the
    // deselect. Bounded and cleared wholesale on overflow; entries are immutable and cheap to rebuild.
    private readonly Lock _outlineGate = new();
    private readonly Dictionary<OutlineCacheKey, Selections.SelectionOutline> _outlineCache = new();
    private const int OutlineCacheCap = 16;

    private readonly record struct OutlineCacheKey(
        Darkraise.Imaging.Tiles.MaskSurface Mask,
        ulong Version,
        RectI Viewport,
        int Level
    );

    public Viewports.ViewportView CreateViewport(in Viewports.ViewportSpec spec)
    {
        var compositor = Compositor; // resolve (and cache) before taking _lazyGate for the director
        var vp = new Viewports.ViewportView(spec, _runtime.Memory);
        lock (_lazyGate)
            _director ??= new Viewports.RenderDirector(this, _runtime.Workers, compositor, _runtime.Diagnostics);
        _director.Register(vp);
        return vp;
    }

    // Extraction runs off the UI thread on the render job that calls this (RenderDirector). The
    // revision is pinned for the render's lifetime, so the mask stays alive across the read. No ants
    // are emitted in Quick Mask mode or with no active selection (doc 04): the lease then carries null.
    internal Selections.SelectionOutline? GetSelectionOutline(DocumentRevision revision, RectI viewportDocRect, int level)
    {
        // S7 hook: while a transform-selection gesture is live, its transformed-polyline preview
        // supersedes the cached extraction entirely (the gesture touches no mask pixels until commit, so
        // there is nothing new to extract — only new geometry to show).
        if (Volatile.Read(ref _activeTransformSelection) is { } activeTransform)
            return activeTransform.PreviewOutline;

        var sel = revision.Selection;
        if (sel.QuickMask is not null || !sel.Active.IsActive)
            return null;

        var key = new OutlineCacheKey(sel.Active.Mask, sel.Active.Version, viewportDocRect, level);
        lock (_outlineGate)
            if (_outlineCache.TryGetValue(key, out var cached))
                return cached;

        // Extract outside the lock so concurrent viewport publishes do not serialize on it. Two racing
        // misses may both extract, but the result is deterministic and immutable, so last-writer-wins
        // is harmless.
        var outline = Selections.SelectionOutlineExtractor.Extract(revision, viewportDocRect, level);
        lock (_outlineGate)
        {
            if (_outlineCache.Count >= OutlineCacheCap)
                _outlineCache.Clear();
            _outlineCache[key] = outline;
        }
        return outline;
    }

    public IInteractiveSession BeginInteractive(InteractiveDescriptor descriptor, IInteractiveHandler handler)
    {
        ThrowIfReadOnly();
        return new InteractiveSession(this, descriptor, handler);
    }

    // FR-TOOL-01/02: a brush/pencil/eraser stroke over the dab mailbox. Target and lock validation run
    // here, before the session pins the baseline, so a locked or non-raster target throws with no
    // mutation (doc 05 §Error handling).
    public IInteractiveSession BeginBrushStroke(Ops.Paint.BrushStrokeDescriptor descriptor)
    {
        ThrowIfReadOnly();
        ArgumentNullException.ThrowIfNull(descriptor);
        // A stroke's pixels are not visible through the develop composite, and a clone stroke's source
        // compositor renders the layer tree rather than the develop pipeline.
        if (Volatile.Read(ref _developComposite) == 1)
            throw new NotSupportedException("Painting is not available while the document is in Develop.");
        // One pin, handed to both the handler and the session: two separate reads of the current revision
        // could land on different revisions if anything published in between.
        var baseline = _revisions.Pin();
        Compositing.Compositor? cloneCompositor = null;
        try
        {
            var sampler = Composite;
            if (descriptor.Tool is Ops.Paint.BrushToolKind.CloneStamp or Ops.Paint.BrushToolKind.HealingBrush)
            {
                // The shared cache holds this stroke's own previews once they render, and its hit path
                // does not check revisions, so a clone or a heal reading through it could sample the
                // stroke's in-flight pixels. This compositor only ever composites the pinned baseline.
                cloneCompositor = new Compositing.Compositor(
                    new Compositing.LayerTreeCompositeProvider(_runtime.Text),
                    _runtime.Store
                );
                sampler = new Compositing.CompositeSampler(cloneCompositor, _runtime.Text);
            }
            var handler = Ops.Paint.BrushStrokeHandler.Create(baseline, sampler, descriptor, cloneCompositor);
            return new InteractiveSession(this, descriptor.ToInteractiveDescriptor(), handler, baseline);
        }
        catch
        {
            cloneCompositor?.Dispose();
            baseline.Release();
            throw;
        }
    }

    public InteractiveSession<TValue> BeginInteractive<TValue>(IInteractiveDescriptor<TValue> descriptor)
    {
        ThrowIfReadOnly();
        ArgumentNullException.ThrowIfNull(descriptor);
        // One gesture at a time: a second scrub would overwrite the single-slot baseline pin and leak
        // or free it. The single-UI-thread contract makes this CAS the guard rather than a full lock.
        if (Interlocked.CompareExchange(ref _interactiveActive, 1, 0) != 0)
            throw new InvalidOperationException("an interactive session is already active");
        // Pin the baseline BEFORE handing it to the handler: the first PublishVolatile(preview) drops
        // the baseline's publishing reference, so without this pin its tree would be freed and the
        // commit/cancel republish would resurrect a released revision (use-after-free).
        var baseline = _revisions.Pin();
        _interactiveBaseline = baseline;
        Volatile.Write(ref _interactivePinReleased, 0);
        try
        {
            return new InteractiveSession<TValue>(this, descriptor.CreateHandler(baseline));
        }
        catch
        {
            // CreateHandler validated the target and threw (e.g. it is not an adjustment layer): undo
            // the pin and the active flag so the document is immediately reusable.
            ReleaseInteractivePin();
            _interactiveBaseline = null;
            Volatile.Write(ref _interactiveActive, 0);
            throw;
        }
    }

    // Develop-mode composite state (doc 15 §3.4). One provider per develop SOURCE: entries sharing a
    // source share the provider (and its warm pyramid); a source change builds a new one. All are
    // disposed with the document.
    private DevelopCompositeProvider? _developProvider;
    private List<DevelopCompositeProvider>? _retiredDevelopProviders; // superseded sources, freed at close
    private int _developComposite; // 1 while the document composites through the develop pipeline

    internal bool IsDevelopComposite => Volatile.Read(ref _developComposite) == 1;

    /// <summary>True when the most recent <see cref="BeginDevelopAsync"/> found a develop state its base
    /// layer had outgrown (D114) and captured a fresh one, so the shell can say the earlier settings and
    /// the raw link are gone. Reset by every entry.</summary>
    public bool LastDevelopEntryRecaptured { get; private set; }

    /// <summary>
    /// Whether the bottom layer holds pixels Develop did not put there: neither the capture it develops from nor
    /// what its last commit wrote — the test a commit applies before it replaces them, asked before a session opens
    /// so the person can choose. False for a document that has never been developed.
    /// </summary>
    public bool BaseLayerChangedSinceDevelop
    {
        get
        {
            var revision = _revisions.Current;
            if (revision.Develop is not { } state || revision.FindLayer(state.BaseLayerId) is not RasterLayer baseLayer)
                return false;
            var pixels = baseLayer.Surface;
            return !ReferenceEquals(pixels, state.Source.Pixels) && !ReferenceEquals(pixels, state.CommittedPixels);
        }
    }

    /// <summary>
    /// Enters Develop (spec §3.4): the document composites from its develop pipeline instead of its
    /// layer tree until the returned session commits, cancels, or is disposed. The first entry captures
    /// the bottom-most layer's pixels as the pristine <see cref="EmbeddedSource"/> and seeds
    /// <see cref="DocumentRevision.Develop"/> with default parameters — which composite byte-for-byte
    /// as the source, so entering Develop changes nothing until a slider moves.
    /// </summary>
    /// <exception cref="DevelopSourceUnavailableException">
    /// The bottom layer is not a raster layer, so there are no pristine pixels to develop from.
    /// </exception>
    public Task<InteractiveSession<DevelopSessionValue>> BeginDevelopAsync(CancellationToken ct = default) =>
        BeginDevelopCoreAsync(fromCurrent: false, ct);

    /// <summary>
    /// Enters Develop from the bottom layer as it is now: a fresh capture with default settings, the earlier
    /// settings and any raw link dropped, the outcome a reshaped layer gets — chosen here by the person, so
    /// <see cref="LastDevelopEntryRecaptured"/> stays false.
    /// </summary>
    public Task<InteractiveSession<DevelopSessionValue>> BeginDevelopFromCurrentAsync(CancellationToken ct = default) =>
        BeginDevelopCoreAsync(fromCurrent: true, ct);

    private async Task<InteractiveSession<DevelopSessionValue>> BeginDevelopCoreAsync(bool fromCurrent, CancellationToken ct)
    {
        // The same write gate every other writer takes, taken the same way. The seed below PUBLISHES,
        // and an unguarded publish races a command's own Publish and CloseAsync's drain — whose comment
        // says the gate is held precisely "so releasing the current revision cannot race a command's
        // Publish (double-free)". Asynchronous and cancellable rather than a blocking Wait(), because
        // this is a UI-thread action behind a menu command and the gate is held for a whole command's
        // worker execution: a blocking acquisition would freeze the shell for that long. A closed
        // document refuses the gate, so entry on one fails loudly, exactly as ExecuteAsync does, rather than seeding into a torn-down chain and installing onto a disposed compositor.
        await EnterWriteGateAsync(ct).ConfigureAwait(false);
        try
        {
            var revision = _revisions.Current;
            var state = revision.Develop;
            bool recapture = state is not null && (fromCurrent || NeedsRecapture(revision, state));
            if (state is null || recapture)
            {
                state = BuildDevelopState(revision);
                PublishDevelop(revision, state);
            }
            LastDevelopEntryRecaptured = recapture && !fromCurrent;
            var source = state.Source;
            var sourceSize = source.Pixels.Size;
            if (sourceSize.Width <= 0 || sourceSize.Height <= 0)
                throw new DevelopSourceUnavailableException("This document's develop source has no pixels to develop from.");
            var session = BeginInteractive(new DevelopScrubDescriptor());
            try
            {
                InstallDevelopComposite(source.Pixels, revision.Profile, (source as Develop.RawFileSource)?.Camera);
            }
            catch
            {
                // Unwind exactly as BeginInteractive's own catch does. Left alone, a throw from the
                // install strands the baseline pin and leaves _interactiveActive at 1, wedging every
                // future gesture on this document. Not session.DisposeAsync(): that rolls back through
                // the writer lane, which needs the write gate this method is still holding.
                ReleaseInteractivePin();
                _interactiveBaseline = null;
                Volatile.Write(ref _interactiveActive, 0);
                throw;
            }
            return session;
        }
        finally
        {
            _writeGate.Release();
        }
    }

    // Builds the develop state a revision would open with. PUBLISHES NOTHING -- v0.20 shipped a version
    // of this that published internally while its caller published again, so one seeding produced two
    // revisions and the first was released to zero while the second was still being built from it.
    private DevelopState BuildDevelopState(DocumentRevision revision)
    {
        var baseLayer = RequireRasterBase(revision);
        return new DevelopState(
            new EmbeddedSource(baseLayer.Surface),
            DevelopParameters.Defaults,
            baseLayer.Id,
            DevelopState.CurrentSchemaVersion
        )
        {
            CameraProfiles = _runtime.CameraProfiles,
            BaseShape = DevelopBaseShape.Of(baseLayer),
            Geometry = new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(baseLayer.Offset.X, baseLayer.Offset.Y)),
        };
    }

    // D114: a base layer whose shape Develop did not record was reshaped by something it cannot follow
    // -- Image Size, a depth change, a free transform -- and the old source no longer describes it.
    internal static bool NeedsRecapture(DocumentRevision revision, DevelopState state) =>
        revision.FindLayer(state.BaseLayerId) is not RasterLayer baseLayer
        || state.BaseShape is not { } shape
        || DevelopBaseShape.Of(baseLayer) != shape
        || state.Source.Pixels.Format != revision.Format;

    // A volatile publish, not a command: entering Develop is not an undoable edit, and default
    // parameters composite byte-for-byte as the source. BeginDevelopAsync holds the write gate across
    // this, so it serialises against every command's Publish the same way a preview does.
    private void PublishDevelop(DocumentRevision revision, DevelopState state)
    {
        var seeded = revision.WithDevelop(state);
        _revisions.PublishVolatile(seeded);
        seeded.Release(); // PublishVolatile took the chain's OWN reference via TryRetain
    }

    // Spec §3.7: refuse rather than guess or silently rasterise. Runs before anything is published or
    // installed, so a refused entry leaves the document exactly as it was.
    private static RasterLayer RequireRasterBase(DocumentRevision revision)
    {
        var children = revision.Root.Children;
        if (children.IsDefaultOrEmpty)
            throw new DevelopSourceUnavailableException(
                "Develop needs a raster layer at the bottom of the document; this document has none."
            );
        if (children[0] is not RasterLayer raster)
            throw new DevelopSourceUnavailableException(
                $"Develop needs a raster layer at the bottom of the document; \"{children[0].Name}\" is not one."
            );
        return raster;
    }

    private void InstallDevelopComposite(
        Darkraise.Imaging.Tiles.TileSurface source,
        ColorProfileId profile,
        Formats.Raw.RawCameraColor? camera
    )
    {
        DevelopCompositeProvider provider;
        lock (_lazyGate)
        {
            // The provider is keyed on the surface it was built over. Reusing one built from different
            // pixels would composite the wrong image with no diagnostic at all, and the develop source
            // genuinely can differ between entries — a re-develop after the base layer changed, and
            // v0.20's raw sources.
            if (_developProvider is { } stale && !ReferenceEquals(stale.Source, source))
            {
                // Retired, not disposed: a render that started while it was installed may still be
                // reading its pyramid, and disposal drops those tiles. The close path disposes it.
                (_retiredDevelopProviders ??= []).Add(stale);
                _developProvider = null;
            }
            provider = _developProvider ??= new DevelopCompositeProvider(
                source,
                _runtime.Store,
                _runtime.Color.TryGetProfile(profile, out var resolved) ? resolved.RgbToXyz : Matrix3.SRgbToXyz,
                camera
            );
        }
        Compositor.SetProvider(provider);
        Volatile.Write(ref _developComposite, 1);
    }

    // The gesture's end is Develop's end: the layer tree composites again. The provider is kept rather
    // than disposed here, so a render still in flight against it cannot read a dropped tile; the
    // document's close disposes it.
    private void EndDevelopComposite()
    {
        if (Interlocked.Exchange(ref _developComposite, 0) == 1)
            Compositor.SetProvider(_layerTree);
    }

    public Task<CommandResult> ExecuteAsync(
        DocumentCommand command,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default
    ) => ExecuteCoreAsync(command, null, progress, ct);

    // doc 11 §Step grouping / Session entries: the shared chokepoint every IInteractiveSession commit
    // path (the dab-mailbox InteractiveSession, ShapeSessionBase, TextEditSession, and — via
    // CommitInteractiveAsync below — MoveSession/TransformSession/TransformSelectionSession) routes
    // through to force Kind=Session instead of the public overload's Raster/Structural heuristic. Not
    // part of the public surface: ordinary discrete commands never pass a HistoryEntryKind.
    internal Task<CommandResult> ExecuteAsync(
        DocumentCommand command,
        HistoryEntryKind forcedKind,
        CancellationToken ct = default
    ) => ExecuteCoreAsync(command, forcedKind, null, ct);

    /// <summary>
    /// Bakes <paramref name="parameters"/> and <paramref name="crop"/> into a revision that is never published: the
    /// revision Edit in Editor would publish for the same value, for an export or a copy taken from inside Develop. The
    /// document, its history, and a live Develop session's baseline and preview are left exactly as they were. The caller
    /// owns the result and disposes it once the pixels are read. The crop is resolved with crop mode off.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    /// <exception cref="DevelopSourceUnavailableException">The document has never entered Develop.</exception>
    public async Task<DetachedRevision> RenderDevelopedAsync(
        DevelopParameters parameters,
        DevelopCrop? crop,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var command = new CommitDevelopCommand(new DevelopSessionValue(parameters, crop));
        await EnterWriteGateAsync(ct).ConfigureAwait(false);
        try
        {
            // Inside a session the current revision is the preview, whose develop state and canvas are the preview's
            // own; a commit replays its command against the pinned baseline, so the bake reads that baseline too.
            var source =
                IsDevelopComposite && _interactiveBaseline is { } baseline && baseline.TryRetain() ? baseline : _revisions.Pin();
            var tcs = new TaskCompletionSource<DocumentRevision>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                // No token on the enqueue: WorkerPool skips a cancelled entry without running it, and this job is the
                // only thing that releases the source pin and completes the task.
                _runtime.Workers.Enqueue(
                    EngineJob.FromAction(
                        JobLane.Refine,
                        _ => BakeDetached(command, source, tcs, ct),
                        ex =>
                        {
                            source.Release();
                            tcs.TrySetException(ex);
                        }
                    ),
                    CancellationToken.None
                );
            }
            catch
            {
                source.Release();
                throw;
            }
            return new DetachedRevision(await tcs.Task.ConfigureAwait(false));
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private void BakeDetached(
        DocumentCommand command,
        DocumentRevision source,
        TaskCompletionSource<DocumentRevision> tcs,
        CancellationToken ct
    )
    {
        CommandContext? ctx = null;
        DocumentRevision? kept = null;
        Exception? failure = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            ctx = new CommandContext(
                source,
                _revisions,
                _runtime.Store,
                _runtime.Diagnostics,
                _runtime.Color,
                _runtime.Text,
                null,
                ct,
                unknownNodes: UnknownNodes
            );
            var next = command.Apply(ctx);
            // A command answering its own input holds no reference of its own to hand over; take one.
            if (ReferenceEquals(next, source) && !next.TryRetain())
                throw new InvalidOperationException("the develop source was released during the bake");
            kept = next;
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            try
            {
                // ExecuteCoreAsync's cleanup with nothing published: every created revision but the kept one goes, and
                // FinalizeDeltas leaves the kept revision the sole owner of the tiles the bake wrote.
                if (ctx is not null)
                {
                    foreach (var rev in ctx.CreatedRevisions)
                        if (!ReferenceEquals(rev, kept))
                            rev.Release();
                    ctx.FinalizeDeltas();
                }
                source.Release();
            }
            finally
            {
                if (failure is OperationCanceledException)
                    tcs.TrySetCanceled(ct);
                else if (failure is not null)
                    tcs.TrySetException(failure);
                else
                    tcs.TrySetResult(kept!);
            }
        }
    }

    private async Task<CommandResult> ExecuteCoreAsync(
        DocumentCommand command,
        HistoryEntryKind? forcedKind,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        if (ReadOnlyReason is { } reason)
            return CommandResult.Fail(new CommandFailure(ReadOnlyFailureCode, reason));
        await EnterWriteGateAsync(ct).ConfigureAwait(false);
        try
        {
            var current = _revisions.Current;
            var ctx = new CommandContext(
                current,
                _revisions,
                _runtime.Store,
                _runtime.Diagnostics,
                _runtime.Color,
                _runtime.Text,
                progress,
                ct,
                unknownNodes: UnknownNodes
            );
            var tcs = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Discrete commands run on the Refine lane so they never jump ahead of interactive dab
            // rendering; per-document serialization is the write gate above (doc 01 §Engine hosting).
            _runtime.Workers.Enqueue(
                EngineJob.FromAction(
                    JobLane.Refine,
                    _ =>
                    {
                        DocumentRevision? published = null;
                        CommandResult? okResult = null;
                        CommandResult? failResult = null;
                        Exception? unexpected = null;
                        var cancelled = false;
                        try
                        {
                            ct.ThrowIfCancellationRequested();
                            var next = command.Apply(ctx);
                            if (ReferenceEquals(next, ctx.Revision))
                            {
                                // A command returning its own input revision unchanged is a
                                // documented no-op (doc 02 §Depth conversion). It must NOT be
                                // published: previous == next would make RevisionChain.Publish's
                                // previous.Release() drop the live revision's own publishing
                                // reference, freeing its tree out from under the document. Nothing
                                // was added to ctx.CreatedRevisions on this path, so the finally
                                // below has nothing to release either. A no-op cannot strand a
                                // preview carry: the commit replays the last preview's own command
                                // from the same baseline, so a no-op commit implies a no-op last
                                // preview, which already cleared it.
                                okResult = CommandResult.Ok(ctx.Warnings);
                            }
                            else
                            {
                                // Assign before Publish: the Exchange itself never throws, but the
                                // subsequent previous.Release() can — if that happens after next is
                                // already _current, this command's finally must still know next was
                                // published so it releases the abandoned revisions, not next itself
                                // (releasing next here would double-free the surfaces _current now
                                // points at).
                                published = next;
                                _revisions.Publish(next);
                                // Ends the gesture's carry, so a preview footprint can never leak into
                                // a later command, and repaints it: the committed command need not be the
                                // one the last preview ran (Free Transform previews a dirty-rect-only
                                // command and commits a resampling one). History keeps the command's own
                                // region instead — undo returns to the pre-gesture revision, which differs
                                // from this one by exactly that much.
                                var repaint = RectI.Union(TakePreviewCarry(), ctx.DirtyRegion);
                                // Only invalidate an already-materialized compositor: the Compositor
                                // property lazily creates one, and invalidating a never-created cache is
                                // wasted allocation (a viewport that has never composited holds nothing).
                                _compositor?.Invalidate(TileMath.TilesCovering(repaint));
                                try
                                {
                                    Changed?.Invoke(this, new DocumentChangedEventArgs(next, repaint));
                                }
                                catch
                                {
                                    // engine-thread event handlers must not break the command (doc 00)
                                }
                                // Record the undo step at commit — after the publish decision, before
                                // the gate releases. TakeDeltasForHistory does the After handoff and
                                // moves the Before pre-images into the entry's bundle, so the finally's
                                // FinalizeDeltas is an empty no-op here (see CommandContext).
                                RecordHistory(command, next, ctx, forcedKind);
                                okResult = CommandResult.Ok(ctx.Warnings);
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            cancelled = true;
                        }
                        catch (ImagingException ex)
                        {
                            failResult = CommandResult.Fail(
                                new CommandFailure(
                                    ex switch
                                    {
                                        InvalidLayerOperationException i => i.Reason.ToString(),
                                        Ops.Paint.Inpainting.InpaintException p => p.Reason.ToString(),
                                        _ => ex.GetType().Name,
                                    },
                                    ex.Message
                                )
                            );
                        }
                        catch (Exception ex)
                        {
                            // unexpected bug surfaces on await, never hangs the gate
                            unexpected = ex;
                        }
                        finally
                        {
                            // Cleanup must happen-before the awaiter observes completion: with
                            // RunContinuationsAsynchronously, completing the TCS first would let the
                            // awaiting caller race this cleanup (e.g. assert RefCount == 0 before the
                            // release below runs). So release + dispose first, complete the TCS last —
                            // and unconditionally, even if cleanup itself throws, so the caller never
                            // hangs.
                            try
                            {
                                // Release every revision the command built except the one that was
                                // published (the chain owns that reference). On failure published is
                                // null, so all created revisions are released — no leaked addref'd
                                // trees.
                                foreach (var rev in ctx.CreatedRevisions)
                                    if (!ReferenceEquals(rev, published))
                                        rev.Release();
                                // Ownership handoff (C1): drop each written tile's writer-Rent
                                // transient ref so the adopting revision is sole owner (published) or
                                // the tile frees outright (failed) — then release the delta pre-images.
                                // Pre-images stay alive via the prior revision; Stage 5 hands them to
                                // history instead of disposing here.
                                ctx.FinalizeDeltas();
                            }
                            finally
                            {
                                if (okResult is { } ok)
                                    tcs.SetResult(ok);
                                else if (failResult is { } fail)
                                    tcs.SetResult(fail);
                                else if (cancelled)
                                    tcs.TrySetCanceled(ct);
                                else if (unexpected is { } ex)
                                    tcs.TrySetException(ex);
                            }
                        }
                    },
                    ex => tcs.TrySetException(ex)
                ),
                CancellationToken.None // WorkerPool skips a cancelled entry, which would keep the write gate for ever
            );
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    // Bundle every delta the command recorded (a command may write several surfaces) into one undo
    // entry. Kind heuristic: any tile deltas ⇒ Raster (the bundle carries the pre-images); none ⇒
    // Structural (the entry retains the command object; undo is pure anchor republication). NO-OP
    // commands (ReferenceEquals guard) never reach here, so they record nothing. `forcedKind`, when
    // supplied by the internal ExecuteAsync(command, HistoryEntryKind, ct) overload, overrides that
    // heuristic — doc 11 §Step grouping: every IInteractiveSession commit records Kind=Session
    // regardless of whether it happened to touch tile deltas (e.g. an offset-only Move).
    //
    // Record's only throw is the anchor-guard on `published` (History.Record's TryRetain-false); that
    // cannot fire here because `published` was just published onto the chain (refcount >= 1) and the
    // single-writer gate serializes every mutation, so no concurrent path can have already released it.
    // There is therefore no live "edit applied but unrecorded" hole to guard against.
    private void RecordHistory(
        DocumentCommand command,
        DocumentRevision published,
        CommandContext ctx,
        HistoryEntryKind? forcedKind
    )
    {
        var sets = ctx.TakeDeltasForHistory();
        TileDeltaBundle? bundle = null;
        try
        {
            bundle = new TileDeltaBundle(sets);
            var kind = forcedKind ?? (sets.Length > 0 ? HistoryEntryKind.Raster : HistoryEntryKind.Structural);
            ((IHistoryRecorder)History).Record(
                new HistoryRecord(
                    command.DisplayName,
                    kind,
                    published,
                    bundle,
                    kind == HistoryEntryKind.Structural ? command : null,
                    ctx.DirtyRegion
                )
            );
        }
        catch
        {
            bundle?.Dispose(); // never leak the pre-images if recording itself fails
            throw;
        }
    }

    // Undo/redo republish an anchored revision through the single-writer gate (called only from a
    // HistoryLog job on the Refine lane, which holds the gate). Retain-for-publish first — the
    // sanctioned pin protocol (TryRetain, never an unconditional Retain): history's own anchor keeps
    // the target alive, so this cannot observe zero, and the chain's Publish then drops the OUTGOING
    // revision's publishing reference while ITS history anchor keeps it alive for the opposite move.
    // Self-publish (anchor == current) is impossible by cursor logic and, were it to happen, is
    // net-zero-safe: Publish's previous.Release() drops exactly the reference this TryRetain added.
    internal void RepublishAnchor(DocumentRevision anchor, RectI dirty)
    {
        if (!anchor.TryRetain())
            throw new InvalidOperationException("history anchor already released");
        _revisions.Publish(anchor);
        // A structural entry carries no tile deltas (empty dirty): invalidate the whole canvas so a
        // visible structural undo (e.g. a reorder) still recomposites.
        var region = dirty.IsEmpty ? new RectI(0, 0, anchor.CanvasSize.Width, anchor.CanvasSize.Height) : dirty;
        _compositor?.Invalidate(TileMath.TilesCovering(region));
        try
        {
            Changed?.Invoke(this, new DocumentChangedEventArgs(anchor, region));
        }
        catch
        {
            // engine-thread event handlers must not break undo/redo (doc 00)
        }
    }

    // Mirrors ExecuteAsync's write-gate + Refine-lane + TCS discipline for a history action that
    // carries a CommandResult (undo/redo). Serializes with edits and interactive previews on the same
    // gate; cleanup inside the action happens-before any awaiter observes completion.
    internal async Task<CommandResult> RunHistoryActionAsync(Func<CommandResult> action, CancellationToken ct)
    {
        await EnterWriteGateAsync(ct).ConfigureAwait(false);
        try
        {
            var tcs = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _runtime.Workers.Enqueue(
                EngineJob.FromAction(
                    JobLane.Refine,
                    _ =>
                    {
                        try
                        {
                            ct.ThrowIfCancellationRequested();
                            tcs.TrySetResult(action());
                        }
                        catch (OperationCanceledException)
                        {
                            tcs.TrySetCanceled(ct);
                        }
                        catch (Exception ex)
                        {
                            tcs.TrySetException(ex);
                        }
                    },
                    ex => tcs.TrySetException(ex)
                ),
                CancellationToken.None // WorkerPool skips a cancelled entry, which would keep the write gate for ever
            );
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    // Read-and-clear the previous preview's footprint. Every gesture ends by committing or rolling
    // back and both paths clear it, so a carry never outlives the session that set it.
    private RectI TakePreviewCarry()
    {
        var carry = _previewDirty;
        _previewDirty = default;
        return carry;
    }

    internal Task PreviewInteractiveAsync(DocumentCommand command, CancellationToken ct) =>
        PreviewInteractiveAsync(command, _interactiveBaseline ?? _revisions.Current, ct);

    /// <summary>
    /// The same volatile preview against an EXPLICIT baseline, for a session that pins its own rather
    /// than going through <see cref="BeginInteractive"/> — the shape create/edit sessions, which own
    /// their pin because they validate a target in their constructor. Taking the baseline as a parameter
    /// rather than reading a field is what lets a second kind of session share this path at all.
    /// </summary>
    internal Task PreviewInteractiveAsync(DocumentCommand command, DocumentRevision baseline, CancellationToken ct)
    {
        // Dropped rather than thrown: sessions call this on a pool thread and swallow its failures.
        if (ReadOnlyReason is not null)
            return Task.CompletedTask;
        return RunOnWriterLaneAsync(
            () =>
            {
                // Every preview is built from the session baseline, never a prior preview, so gestures
                // never compound and commit is one clean step from the baseline.
                var ctx = new CommandContext(
                    baseline,
                    _revisions,
                    _runtime.Store,
                    _runtime.Diagnostics,
                    _runtime.Color,
                    _runtime.Text,
                    null,
                    ct,
                    isPreview: true
                );
                try
                {
                    var preview = command.Apply(ctx);
                    // Volatile publish: shown on-canvas, no undo-history growth (doc 00 §Two-tier model).
                    _revisions.PublishVolatile(preview);
                    var repaint = RectI.Union(_previewDirty, ctx.DirtyRegion);
                    _previewDirty = ctx.DirtyRegion;
                    // Only invalidate an already-materialized compositor (see ExecuteAsync). The widened
                    // region has to reach the EVENT as well: RenderDirector schedules the viewport
                    // repaint from Changed, so dropping the cached tiles alone would correct the data
                    // and leave the stale band on screen.
                    _compositor?.Invalidate(TileMath.TilesCovering(repaint));
                    try
                    {
                        Changed?.Invoke(this, new DocumentChangedEventArgs(preview, repaint));
                    }
                    catch
                    {
                        // engine-thread event handlers must not break the preview (doc 00)
                    }
                }
                finally
                {
                    // PublishVolatile took the chain's OWN reference via TryRetain, so — unlike
                    // ExecuteAsync, whose Publish adopts the created-list reference — release EVERY
                    // created revision here: the published preview goes 2 → 1 (chain-owned); one left
                    // unpublished by a throw goes 1 → 0 (freed). This runs before RunOnWriterLaneAsync
                    // completes the lane task, so no awaiter can race the cleanup.
                    foreach (var rev in ctx.CreatedRevisions)
                        rev.Release();
                    // Same ownership handoff as ExecuteAsync: drop each written tile's writer-Rent ref
                    // (the published preview's revision is left sole owner; a thrown-away one frees).
                    ctx.FinalizeDeltas();
                }
            },
            ct
        );
    }

    /// <summary>
    /// Republishes <paramref name="baseline"/>, dropping any volatile previews, for a session that owns
    /// its own pin rather than going through <see cref="BeginInteractive"/>. PublishVolatile takes the
    /// chain's own reference, so the caller must not retain the revision first.
    /// </summary>
    internal Task PublishBaselineAsync(DocumentRevision baseline, CancellationToken ct) =>
        RunOnWriterLaneAsync(() => _revisions.PublishVolatile(baseline), ct);

    /// <param name="claimRearmOnFailure">
    /// Revive the interactive state — a fresh baseline pin, the active slot, the develop composite —
    /// when the command does not succeed, so the session that asked for the commit is still usable.
    /// Invoked once, immediately after the revival, to hand it to that session: returning false means
    /// the session terminated while the command was in flight and will never release what was just
    /// revived, so the revival is undone instead.
    ///
    /// <para>Null — every caller but <see cref="InteractiveSession{TValue}"/> — means never revive.
    /// MoveSession, TransformSession and TransformSelectionSession all set their terminal flag
    /// SYNCHRONOUSLY on entry to their own CommitAsync, so their Cancel and Dispose early-return
    /// afterwards: a pin re-armed for them would have nothing left to release it, and would leak the
    /// baseline revision for the document's life.</para>
    /// </param>
    /// <param name="command">The command the session built from its final value.</param>
    /// <param name="ct">Cancels the commit.</param>
    internal async Task<CommandResult> CommitInteractiveAsync(
        DocumentCommand command,
        CancellationToken ct,
        Func<bool>? claimRearmOnFailure = null
    )
    {
        // Read BEFORE the teardown below, because ReleaseInteractivePin → EndDevelopComposite is what
        // clears it. A re-arm has to know whether the gesture it is reviving was compositing through
        // the develop pipeline, and afterwards there is nothing left to read.
        bool wasDeveloping = Volatile.Read(ref _developComposite) == 1;
        // Only a teardown that actually released a pin may be undone by one that takes a fresh one.
        bool torndown = false;
        if (_interactiveBaseline is { } baseline)
        {
            torndown = true;
            // Republish the baseline (dropping the previews) and release the session pin BEFORE the real
            // command runs, so ExecuteAsync starts from a clean single-writer state (current == baseline,
            // chain-owned) and records exactly one undo step baseline → final.
            try
            {
                // CancellationToken.None, exactly as RollbackInteractiveAsync passes below, and NOT the
                // caller's token. This job is the only thing that releases the session pin, and
                // RunOnWriterLaneAsync's very first act is to wait for the write gate on ct: handed an
                // already-cancelled token it throws before the job runs, so the pin is never released
                // while the finally below still clears _interactiveBaseline — stranding the baseline
                // revision's extra reference for the document's life (its tiles never return to the
                // pool, and they outlive CloseAsync) and leaving _developComposite at 1 so the
                // compositor keeps rendering through a develop provider the gesture has finished with.
                // The republish is a few pointer swaps on the writer lane and is not worth cancelling;
                // the bake below is, and keeps the caller's token.
                await RunOnWriterLaneAsync(
                        () =>
                        {
                            _revisions.PublishVolatile(baseline);
                            ReleaseInteractivePin(); // exactly once, AFTER the republish took the chain's ref
                        },
                        CancellationToken.None
                    )
                    .ConfigureAwait(false);
            }
            finally
            {
                // Clear even if the publish above throws: otherwise a hypothetical failure would strand
                // _interactiveActive at 1 and permanently wedge every future BeginInteractive call.
                _interactiveBaseline = null;
                Volatile.Write(ref _interactiveActive, 0);
            }
        }
        else
        {
            Volatile.Write(ref _interactiveActive, 0);
        }
        // The teardown above is deliberately ordered BEFORE the command, so ExecuteAsync starts from a
        // clean single-writer state and records exactly one undo step. That is what makes a cancelled
        // commit leave the session with no baseline pin and no active slot — and why v0.18 had to exit
        // and re-enter Develop rather than stay. Reviving on the failure path costs the success path
        // nothing and is what lets the session outlive a cancel.
        var rearm = torndown ? claimRearmOnFailure : null;
        CommandResult result;
        try
        {
            // doc 11 §Step grouping: every commit reached through this baseline-pin/republish seam is
            // an IInteractiveSession gesture fold (Move/FreeTransform/TransformSelection/adjustment
            // scrub) — force Kind=Session so it records as one step named from the session, not
            // Raster/Structural.
            result = await ExecuteAsync(command, HistoryEntryKind.Session, ct).ConfigureAwait(false);
        }
        catch
        {
            if (rearm is { } claim)
                RearmInteractive(wasDeveloping, claim);
            throw;
        }
        // A refusal never reaches the catch: ExecuteCoreAsync turns every ImagingException into
        // a CommandResult.Fail and returns it. The document is as untouched as it is after a cancel —
        // nothing was published and nothing was recorded — so the session has the same claim to
        // survive, and InteractiveSession<TValue> stays open on exactly this branch.
        if (rearm is { } onRefusal && !result.Succeeded)
            RearmInteractive(wasDeveloping, onRefusal);
        return result;
    }

    // A fresh pin of the CURRENT revision, which the teardown's republish has already made equal to the
    // pre-commit baseline — so the revived session restarts from exactly the pixels the person is
    // looking at. Sound only because scrub handlers build ABSOLUTE commands (see
    // LayerOpacityScrubDescriptor's own remarks, and DevelopScrubDescriptor, whose handler holds no
    // baseline state at all); a relative handler would need its original baseline back, not an equal one.
    //
    // `claim` runs AFTER the revival rather than before it, and that ordering is the whole guard: this
    // runs on the commit's pool continuation while the session's own terminals run on the UI thread, so
    // asking first would leave a gap in which a rollback finds nothing to release and the pin below is
    // taken behind its back. Asking last leaves no gap — either the terminal gets there first and this
    // claim is refused, or it arrives to find a session already reopened over a pin it can roll back.
    private void RearmInteractive(bool wasDeveloping, Func<bool> claim)
    {
        BeforeRearmPinForTests?.Invoke();
        // Everything below runs with the write gate ALREADY RELEASED — ExecuteCoreAsync drops it in its
        // finally, before the caller reaches here — so a CloseAsync that was parked on that gate is
        // through it and tearing the document down concurrently. Racing it loses both ways round: pin
        // after the close's revision release and RevisionChain.Pin throws, replacing the commit's own
        // outcome, pin just before its pin release and the fresh pin is one nothing will ever drop. Under _interactiveStateGate the two are exclusive instead, and
        // _closed is what tells this side to stand down. `claim` is invoked inside the lock: it is one
        // interlocked CAS on the session's own state word and re-enters nothing here.
        lock (_interactiveStateGate)
        {
            if (_closed)
                return;
            // The slot has been free since this commit's own teardown, and a fresh gesture may already
            // have taken it — leaving Develop mid-bake and going straight back in does exactly that, and
            // BeginDevelopAsync's wait on the write gate is released by the same command completion that
            // leads here. So take the slot the way BeginInteractive takes it, with a CAS: a blind write
            // would overwrite the baseline-pin field that gesture is holding, leaking its revision and
            // leaving it live over a document with no baseline of its own.
            if (Interlocked.CompareExchange(ref _interactiveActive, 1, 0) != 0)
                return;
            // Bounded only because _closed is false under this lock: the chain still holds Current's
            // publishing reference, so TryRetain has something live to win against.
            var baseline = _revisions.Pin();
            _interactiveBaseline = baseline;
            Volatile.Write(ref _interactivePinReleased, 0);
            if (wasDeveloping && _developProvider is { } provider)
            {
                // Reinstalled rather than rebuilt: EndDevelopComposite keeps the provider precisely so a
                // render still in flight cannot read a dropped tile, and its warm pyramid is why the
                // revived session does not stutter.
                Compositor.SetProvider(provider);
                Volatile.Write(ref _developComposite, 1);
            }
            if (claim())
                return;
            // Refused: the session ended while the command was baking, and a revival nobody owns is the
            // a147459 pin leak with the slot wedged on top of it. Nothing above published, so releasing
            // the fresh pin and clearing the slot is the entire undo — and it has to be synchronous,
            // because the session that would have driven a rollback through the writer lane is gone.
            ReleaseInteractivePin(); // drops the pin above, and swaps the develop composite back off
            _interactiveBaseline = null;
            Volatile.Write(ref _interactiveActive, 0);
        }
    }

    /// <summary>
    /// Restores a gesture's pinned baseline ON THE WRITER LANE and announces the whole canvas. Every
    /// gesture that ends without committing — a cancel, a refused or cancelled commit — ends here.
    ///
    /// <para><see cref="RevisionChain.PublishVolatile"/> takes the chain's own reference, so a caller must
    /// NOT retain the baseline first; one that does leaks a reference per restore.</para>
    ///
    /// <para>The whole canvas is announced rather than the empty region: RenderDirector schedules the
    /// repaint from the event's region, and a preview may have covered any part of the canvas.</para>
    /// </summary>
    internal Task RestoreSessionBaselineAsync(DocumentRevision baseline) =>
        RunOnWriterLaneAsync(() => RestoreBaselineOnLane(baseline), CancellationToken.None);

    private void RestoreBaselineOnLane(DocumentRevision baseline)
    {
        _revisions.PublishVolatile(baseline);
        // A preview may have published a larger canvas (a Develop crop-mode frame), and the area it
        // painted outside the baseline's canvas has to be repainted too.
        var canvas = RectI.Union(new RectI(0, 0, baseline.CanvasSize.Width, baseline.CanvasSize.Height), _previewDirty);
        _previewDirty = default;
        _compositor?.Invalidate(TileMath.TilesCovering(canvas));
        try
        {
            Changed?.Invoke(this, new DocumentChangedEventArgs(baseline, canvas));
        }
        catch
        {
            // engine-thread event handlers must not break the rollback (doc 00)
        }
    }

    /// <summary>
    /// Drops every cached composite and announces the whole canvas over whatever is current. For a gesture
    /// whose last preview no longer matches the document — a refused or failed commit — which the commit path
    /// itself leaves unannounced.
    /// </summary>
    internal Task RepaintWholeCanvasAsync() =>
        RunOnWriterLaneAsync(
            () =>
            {
                var current = _revisions.Current;
                _previewDirty = default;
                var canvas = new RectI(0, 0, current.CanvasSize.Width, current.CanvasSize.Height);
                _compositor?.Invalidate(TileMath.TilesCovering(canvas));
                try
                {
                    Changed?.Invoke(this, new DocumentChangedEventArgs(current, canvas));
                }
                catch
                {
                    // engine-thread event handlers must not break the repaint (doc 00)
                }
            },
            CancellationToken.None
        );

    // For the catch block of a failed or cancelled commit: a document that closed meanwhile has nothing left to restore,
    // and its ObjectDisposedException would hide the failure the caller is about to rethrow.
    internal static async Task RestoreUnlessClosedAsync(Task restore)
    {
        try
        {
            await restore.ConfigureAwait(false);
        }
        catch (ObjectDisposedException) { }
    }

    internal async Task RollbackInteractiveAsync()
    {
        if (_interactiveBaseline is not { } baseline)
        {
            Volatile.Write(ref _interactiveActive, 0);
            return;
        }
        try
        {
            await RunOnWriterLaneAsync(
                    () =>
                    {
                        try
                        {
                            RestoreBaselineOnLane(baseline);
                            ReleaseInteractivePin(); // exactly once, AFTER the republish took the chain's ref
                        }
                        finally
                        {
                            // Clear even if the publish above throws: otherwise a hypothetical failure would
                            // strand _interactiveActive at 1 and permanently wedge every future BeginInteractive
                            // call.
                            _interactiveBaseline = null;
                            Volatile.Write(ref _interactiveActive, 0);
                        }
                    },
                    CancellationToken.None
                )
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException) when (_closed)
        {
            // The document closed while this waited, and the close dropped the pin: nothing is left to roll back.
        }
    }

    private void ReleaseInteractivePin()
    {
        if (Interlocked.Exchange(ref _interactivePinReleased, 1) == 0)
        {
            _interactiveBaseline?.Release();
            EndDevelopComposite(); // no-ops unless the gesture that just ended was a develop session
        }
    }

    // Mirrors ExecuteAsync's write-gate + Refine-lane + TCS-last discipline for the volatile interactive
    // lane, which carries no CommandResult, no no-op guard, and no typed-failure mapping. `job` performs
    // the publish and MUST do its own created-revision release / delta dispose in a finally; this helper
    // only guarantees the write gate is held for the job and that the returned task completes after the
    // job returns or faults (cleanup inside the job happens-before any awaiter observes completion).
    private async Task RunOnWriterLaneAsync(Action job, CancellationToken ct)
    {
        await EnterWriteGateAsync(ct).ConfigureAwait(false);
        try
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _runtime.Workers.Enqueue(
                EngineJob.FromAction(
                    JobLane.Refine,
                    _ =>
                    {
                        Exception? unexpected = null;
                        var cancelled = false;
                        try
                        {
                            ct.ThrowIfCancellationRequested();
                            job();
                        }
                        catch (OperationCanceledException)
                        {
                            cancelled = true;
                        }
                        catch (Exception ex)
                        {
                            unexpected = ex;
                        }
                        finally
                        {
                            if (cancelled)
                                tcs.TrySetCanceled(ct);
                            else if (unexpected is { } ex)
                                tcs.TrySetException(ex);
                            else
                                tcs.TrySetResult();
                        }
                    },
                    ex => tcs.TrySetException(ex)
                ),
                CancellationToken.None // WorkerPool skips a cancelled entry, which would keep the write gate for ever
            );
            await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    internal async Task CloseAsync()
    {
        _director?.Dispose(); // unsubscribe from Changed + cancel in-flight renders before releasing tiles
        // Drain: hold the write gate so no command is in flight and none can start, so releasing the
        // current revision cannot race a command's Publish (double-free). In-flight renders hold their own
        // revision pins (see RenderDirector), so releasing the publishing reference here is safe.
        await EnterWriteGateAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            // A session still live at close holds a baseline pin nothing below would drop: the releases
            // there cover the publishing reference and the history anchors, and the pin is neither. That
            // was always true and merely unreachable in practice, because every session terminal released
            // it first. Two things reach it now: closing the document part-way through developing, and a
            // commit that fails, which leaves a re-armed pin behind for a session the person may then close
            // rather than terminate. Clearing the fields as well as releasing is what makes a later
            // rollback from that dispose a no-op rather than an error.
            // Under _interactiveStateGate, and _closed set FIRST inside it: a failed commit's revival runs
            // with no write gate held, so holding this one is the only thing that stops it pinning the
            // revision the release below is about to zero. See RearmInteractive.
            lock (_interactiveStateGate)
            {
                _closed = true;
                ReleaseInteractivePin(); // idempotent; also swaps the develop composite off, before the dispose
                _interactiveBaseline = null;
                Volatile.Write(ref _interactiveActive, 0);
            }
            // Dispose the compositor (if a composite was ever materialized) BEFORE releasing the revision:
            // it drops the composite cache's AddRef'd Regenerable tiles and unregisters its eviction
            // participant, neither of which the revision release covers (I1).
            _compositor?.Dispose();
            _developProvider?.Dispose(); // drops the develop source pyramid's cached levels (same I1 rule)
            foreach (var retired in _retiredDevelopProviders ?? [])
                retired.Dispose();
            _revisions.Close();
            // Release every history anchor + dispose every bundle: the current revision (still held by its
            // tail anchor after the publishing-ref release above) and all older/redo anchors free here, so
            // the pool returns to baseline (the Stage-3 C1 close-path leak class).
            History.Dispose();
        }
        finally
        {
            // Released, not disposed: disposing a SemaphoreSlim strands whoever waits on it, while each waiter
            // that gets the gate finds the document closed and passes it on.
            _writeGate.Release();
        }
    }

    // Explicit implementation: satisfies CA1001 (the type owns _writeGate) without exposing a
    // public Dispose contract that isn't part of the doc 00/01 Document surface.
    void IDisposable.Dispose() => _writeGate.Dispose();

    // On-canvas text editing (doc 07). Thin: the session pins the baseline and validates the target
    // (ForLayer on a non-text or locked layer throws in the constructor, which drops the pin and rethrows).
    public Text.ITextEditSession BeginTextEdit(Text.TextEditDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var text = _runtime.Text ?? throw new Text.TextBackendUnavailableException();
        return new Text.TextEditSession(this, descriptor, text);
    }
}
