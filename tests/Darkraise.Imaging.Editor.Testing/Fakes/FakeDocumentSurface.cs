using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>
/// Every call this fake and its frame source receive is appended to a shared log, so tests can assert
/// ORDER as well as counts — the suspend/close/dispose sequence in EditorDocument.DisposeAsync is
/// load-bearing and a count-only assertion cannot see it.
/// </summary>
public sealed class FakeDocumentSurface : IDocumentSurface
{
    public FakeDocumentSurface(List<string>? log = null, DocumentId? id = null)
    {
        Log = log ?? [];
        Id = id ?? DocumentId.New();
    }

    public List<string> Log { get; }
    public DocumentId Id { get; }
    public SizeI CanvasSize { get; set; } = new(4, 4);
    public double Ppi { get; set; } = 72;
    public ImmutableArray<Guide> Guides { get; set; } = [];
    public ImmutableArray<Slice> Slices { get; set; } = [];
    public ColorDepth Depth { get; set; } = ColorDepth.Bpc8;
    public ColorProfileId Profile { get; set; } = ColorProfileId.SRgb;
    public bool IsDirty { get; set; }
    public string? SourceFingerprint { get; set; }
    public FakeLayerTreeSource LayerTree { get; set; } = new();
    public FakeLayerEditPort EditPort { get; set; } = new();
    public FakeHistoryFeed HistoryFeed { get; set; } = new();
    public Exception? CloseThrows { get; set; }
    public int CloseCount { get; private set; }
    public int CreateFrameSourceCount { get; private set; }
    public ViewportSpec? LastSpec { get; private set; }
    public TrackingFrameSource? Frames { get; private set; }

    public ILayerTreeSource Layers => LayerTree;
    public ILayerEditPort Edit => EditPort;
    public ILayerThumbnailRenderer Thumbnails { get; set; } = new FakeThumbnailRenderer();
    public IDocumentPaintPort Paint { get; set; } = new FakePaintPort();
    public IDocumentSelectionPort Selection { get; set; } = new FakeSelectionPort();
    public IDocumentTransformPort Transform { get; set; } = new FakeTransformPort();
    public IDocumentTextPort Text { get; set; } = new FakeDocumentTextPort();
    public IDocumentSavePort Save { get; set; } = new FakeSavePort();
    public IExportPort Export { get; set; } = new FakeExportPort();
    public IHistoryFeed History => HistoryFeed;
    public IAdjustmentScrubPort Scrub { get; set; } = new FakeScrubPort();
    public ILayerScrubPort LayerScrub { get; set; } = new FakeLayerScrubPort();
    public IDocumentShapePort Shapes { get; set; } = new FakeShapePort();
    public IDocumentGradientPort Gradient { get; set; } = new FakeGradientPort();
    public IHistogramPort Histogram { get; set; } = new FakeHistogramPort();
    public IInpaintPort Inpaint { get; set; } = new FakeInpaintPort();

    /// <summary>
    /// The session <see cref="BeginDevelopAsync"/> hands out. Typed as the fake rather than the port so
    /// a test can read what the session was asked to do without a cast at every call site.
    /// </summary>
    public FakeDevelopPort DevelopPort { get; set; } = new FakeDevelopPort();
    public int BeginDevelopCount { get; private set; }

    /// <summary>What <see cref="BaseLayerChangedSinceDevelop"/> answers.</summary>
    public bool BaseLayerChangedSinceDevelop { get; set; }

    public int BeginDevelopFromCurrentCount { get; private set; }

    /// <summary>Counts the call, then opens the way <see cref="BeginDevelopAsync"/> does.</summary>
    public Task<IDocumentDevelopPort> BeginDevelopFromCurrentAsync(CancellationToken ct = default)
    {
        BeginDevelopFromCurrentCount++;
        return BeginDevelopAsync(ct);
    }

    /// <summary>When set, <see cref="BeginDevelopAsync"/> fails with this instead of opening a session.</summary>
    public Exception? BeginDevelopThrows { get; set; }

    /// <summary>
    /// When set, <see cref="BeginDevelopAsync"/> does not complete until
    /// <see cref="CompleteDevelopOpen"/> or <see cref="CancelDevelopOpen"/> is called. The real entry
    /// point awaits the engine's document write gate, so the shell can reach the next view switch while
    /// an open is still in flight; this is how a test holds that window open on purpose.
    /// </summary>
    public bool HoldDevelopOpen { get; set; }

    /// <summary>The cancellation token of the most recent <see cref="BeginDevelopAsync"/>.</summary>
    public CancellationToken LastDevelopToken { get; private set; }

    /// <summary>True while a held open has been asked for and has not been let go yet.</summary>
    public bool DevelopOpenIsPending => _developGate is { Task.IsCompleted: false };

    private TaskCompletionSource<IDocumentDevelopPort>? _developGate;

    /// <summary>
    /// What <see cref="RenderCompositeThumbnailAsync"/> answers with; unset, it answers null, as a surface with no engine
    /// document behind it does.
    /// </summary>
    public Func<int, CancellationToken, Task<ThumbnailBitmap?>>? CompositeRender { get; set; }

    /// <summary>How many times <see cref="RenderCompositeThumbnailAsync"/> was asked for a thumbnail.</summary>
    public int CompositeRenderCount { get; private set; }

    /// <summary>Counts the call, then answers from <see cref="CompositeRender"/>, else null.</summary>
    public Task<ThumbnailBitmap?> RenderCompositeThumbnailAsync(int maxSize, CancellationToken ct)
    {
        CompositeRenderCount++;
        return CompositeRender?.Invoke(maxSize, ct) ?? Task.FromResult<ThumbnailBitmap?>(null);
    }

    public event Action? DirtyChanged;

    /// <summary>Replays an engine-thread history change.</summary>
    public void RaiseDirtyChanged(bool dirty)
    {
        IsDirty = dirty;
        DirtyChanged?.Invoke();
    }

    public event Action? SlicesChanged;

    public void RaiseSlicesChanged() => SlicesChanged?.Invoke();

    public Task<IDocumentDevelopPort> BeginDevelopAsync(CancellationToken ct = default)
    {
        BeginDevelopCount++;
        LastDevelopToken = ct;
        if (BeginDevelopThrows is { } ex)
            return Task.FromException<IDocumentDevelopPort>(ex);
        if (!HoldDevelopOpen)
            return Task.FromResult<IDocumentDevelopPort>(DevelopPort);
        // Deliberately WITHOUT RunContinuationsAsynchronously: the waiter resumes inline on whichever
        // thread releases the gate below, so a test drives the late continuation itself rather than
        // racing a thread-pool one it would have to poll for.
        _developGate = new TaskCompletionSource<IDocumentDevelopPort>();
        return _developGate.Task;
    }

    /// <summary>
    /// Lets a held open finish successfully — the engine's own behaviour when the write gate is
    /// released after the caller has already stopped wanting the session.
    /// </summary>
    public void CompleteDevelopOpen() => _developGate?.TrySetResult(DevelopPort);

    /// <summary>Lets a held open observe its cancellation instead, as an unentered write gate does.</summary>
    public void CancelDevelopOpen() => _developGate?.TrySetCanceled(LastDevelopToken);

    public IFrameSource CreateFrameSource(in ViewportSpec spec)
    {
        CreateFrameSourceCount++;
        LastSpec = spec;
        Frames = new TrackingFrameSource(Log);
        return Frames;
    }

    public Task CloseAsync()
    {
        CloseCount++;
        Log.Add("close");
        if (CloseThrows is { } ex)
            return Task.FromException(ex);
        return Task.CompletedTask;
    }
}

public sealed class TrackingFrameSource(List<string> log) : IFrameSource, IDisposable
{
    public event Action<IFramePayload>? FrameAvailable;

    public int UpdateCount { get; private set; }
    public int FullFrameCount { get; private set; }
    public int SuspendCount { get; private set; }
    public int ResumeCount { get; private set; }
    public int DisposeCount { get; private set; }
    public ViewportSpec? LastSpec { get; private set; }

    /// <summary>
    /// Fault injection for the ghost-document guard tests (GhostDocumentTests.cs): a Suspend forced by
    /// DocumentRegistry.Add deactivating a previously-active workspace is a genuine, real way for that
    /// call to throw from inside the guard's window — not a contrived one.
    /// </summary>
    public Exception? SuspendThrows { get; set; }

    /// <summary>
    /// Fault injection for DocumentRegistry.Add's own atomicity (DocumentRegistryTests.cs): the newly
    /// added workspace's own Activate() call — via EditorDocument.Activate resuming its frame source —
    /// is a real, unmodified way for registry.Add's SetActive step to throw, not a contrived stand-in.
    /// </summary>
    public Exception? ResumeThrows { get; set; }

    public void Emit(IFramePayload payload) => FrameAvailable?.Invoke(payload);

    /// <summary>
    /// Publishes a frame from inside <see cref="Update"/>, the way the real source can. ViewportView.Update
    /// requests a full frame and raises RenderRequested, which RenderDirector turns into a scheduled render
    /// — so a re-spec is a publish trigger, not just a bookkeeping call. Setting this is what makes the
    /// order of "subscribe the pump" against "re-spec the source" observable to a test.
    /// </summary>
    public Func<IFramePayload>? EmitOnUpdate { get; set; }

    public void Update(in ViewportSpec spec)
    {
        UpdateCount++;
        LastSpec = spec;
        log.Add("update");
        if (EmitOnUpdate is { } publish)
            Emit(publish());
    }

    public void RequestFullFrame()
    {
        FullFrameCount++;
        log.Add("full");
    }

    public void Suspend()
    {
        SuspendCount++;
        log.Add("suspend");
        if (SuspendThrows is { } ex)
            throw ex;
    }

    public void Resume()
    {
        ResumeCount++;
        log.Add("resume");
        if (ResumeThrows is { } ex)
            throw ex;
    }

    public void Dispose()
    {
        DisposeCount++;
        log.Add("dispose");
    }
}

public sealed class FakeDocumentOpenPort : IDocumentOpenPort
{
    public Func<string, IDocumentSurface>? SurfaceFactory { get; set; }

    /// <summary>
    /// Full control over timing, progress reporting and cancellation observation per call — the plain
    /// synchronous <see cref="SurfaceFactory"/> below cannot simulate an in-flight engine call that
    /// reports progress or reacts to cancellation. Takes priority over <see cref="SurfaceFactory"/>.
    /// </summary>
    public Func<
        string,
        IProgress<OperationProgress>?,
        CancellationToken,
        Task<IDocumentSurface>
    >? AsyncSurfaceFactory { get; set; }

    public Exception? Throws { get; set; }
    public ImmutableArray<ImportWarning> Warnings { get; set; } = [];

    public int OpenCount { get; private set; }
    public string? LastPath { get; private set; }
    public IProgress<OperationProgress>? LastProgress { get; private set; }
    public CancellationToken LastToken { get; private set; }

    public Task<OpenedDocument> OpenAsync(
        string path,
        IProgress<OperationProgress>? progress,
        CancellationToken ct,
        ImmutableArray<Slice>? slices = null
    )
    {
        OpenCount++;
        LastPath = path;
        LastProgress = progress;
        LastToken = ct;
        if (Throws is { } ex)
            return Task.FromException<OpenedDocument>(ex);
        if (AsyncSurfaceFactory is { } factory)
            return OpenAsyncCore(factory, path, progress, ct);
        var surface = SurfaceFactory?.Invoke(path) ?? new FakeDocumentSurface();
        return Task.FromResult(new OpenedDocument(surface, Warnings));
    }

    /// <summary>
    /// What the router asks for once the probe has said "raw". Counted and armed separately from
    /// <see cref="Throws"/> on purpose: the raw open is a SECOND engine call, reached only because the
    /// first refused with NeedsDevelopException, so a test that arms the first must still be able to
    /// let the second succeed.
    /// </summary>
    public Exception? RawThrows { get; set; }

    public int RawOpenCount { get; private set; }

    public string? LastRawPath { get; private set; }

    public Task<OpenedDocument> OpenRawAsync(string path, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        RawOpenCount++;
        LastRawPath = path;
        LastProgress = progress;
        LastToken = ct;
        if (RawThrows is { } ex)
            return Task.FromException<OpenedDocument>(ex);
        var surface = SurfaceFactory?.Invoke(path) ?? new FakeDocumentSurface();
        return Task.FromResult(new OpenedDocument(surface, Warnings));
    }

    private async Task<OpenedDocument> OpenAsyncCore(
        Func<string, IProgress<OperationProgress>?, CancellationToken, Task<IDocumentSurface>> factory,
        string path,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        var surface = await factory(path, progress, ct).ConfigureAwait(false);
        return new OpenedDocument(surface, Warnings);
    }
}
