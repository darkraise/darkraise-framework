using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Viewports;

namespace Darkraise.Imaging.Editor.Ports;

public sealed class ViewportFramePayload(ViewportFrameLease lease) : IFramePayload
{
    public ReadOnlySpan<byte> PixelsBgra => lease.PixelsBgra;
    public int Stride => lease.Stride;
    public RectI DirtyRect => lease.DirtyRect;
    public bool IsPreviewQuality => lease.IsPreviewQuality;
    public SelectionOutline? Selection => lease.Selection;

    public void Dispose() => lease.Dispose();
}

public sealed class ViewportFrameSource : IFrameSource, IDisposable
{
    private readonly ViewportView _view;

    /// <summary>
    /// Takes ownership of <paramref name="view"/>. Disposing this source disposes the view, which is the
    /// only path that credits the frame pool's full-viewport buffers back to the MemoryManager —
    /// unsubscribing alone leaks them on every closed document. RenderDirector has no Unregister, so a
    /// caller must dispose only after awaiting the document close.
    /// </summary>
    public ViewportFrameSource(ViewportView view)
    {
        _view = view;
        _view.FrameAvailable += OnFrame;
    }

    public event Action<IFramePayload>? FrameAvailable;

    private void OnFrame(ViewportFrameLease lease)
    {
        // No pump yet: viewport creation and re-activation both schedule renders before the canvas
        // attaches one. Dispose rather than drop — a short-circuited ?.Invoke never constructs the
        // payload, and the lease's pool slot would be stranded for the viewport's lifetime.
        if (FrameAvailable is { } deliver)
            deliver(new ViewportFramePayload(lease));
        else
            lease.Dispose();
    }

    public void Update(in ViewportSpec spec) => _view.Update(spec);

    public void RequestFullFrame() => _view.RequestFullFrame();

    public void Suspend() => _view.Suspend();

    public void Resume() => _view.Resume();

    public void Dispose()
    {
        _view.FrameAvailable -= OnFrame;
        _view.Dispose();
    }
}

public sealed class DocumentSurface : IDocumentSurface, IDisposable
{
    private readonly DocumentManager _manager;
    private readonly Document _document;

    /// <summary>The engine document behind the surface, for this package's own readers (<see cref="LayerPixels"/>).</summary>
    internal Document Document => _document;
    private readonly DocumentLayerTreeSource _layers;
    private readonly DocumentLayerScrubPort _layerScrub;
    private readonly DocumentShapePort _shapes;
    private readonly DocumentGradientPort _gradient;
    private readonly DocumentInpaintPort _inpaint;
    private readonly DocumentLayerEditPort _edit;
    private readonly DocumentPaintPort _paint;
    private readonly DocumentSelectionPort _selection;
    private readonly DocumentTransformPort _transform;
    private readonly DocumentTextPort _text;
    private readonly DocumentSavePort _save;
    private readonly ExportServiceAdapter _export;
    private readonly HistoryLogFeed _history;
    private readonly DocumentScrubPort _scrub;
    private readonly DocumentHistogramPort _histogram;
    private readonly CameraProfileStore? _cameraProfiles;
    private ImmutableArray<Slice> _lastSlices;

    /// <param name="post">
    /// The UI-thread marshaller both feeds post their <c>Changed</c> notifications through. Null keeps
    /// their own default (MessageLoop.BeginInvoke); it is threaded from the composition root so a
    /// headless caller can supply a synchronous one, exactly as <c>EditorDocument</c> already allows —
    /// without which neither layer rows nor history are observable outside a running message loop.
    /// </param>
    /// <param name="cameraProfiles">
    /// The machine's scanned camera-profile store (Task 10), used only to build the Develop picker's
    /// list when this document later enters Develop — see <see cref="BeginDevelopAsync"/>. Null for a
    /// document that can never be raw (<see cref="EngineDocumentCreatePort"/>'s clipboard-born
    /// documents), where the picker will never show anyway. This is the CONCRETE store rather than
    /// <see cref="EngineRuntime.CameraProfiles"/>'s resolver-only view, because the picker needs
    /// <c>MatchesFor</c> and <c>Select</c>, neither of which <c>ICameraProfileResolver</c> exposes.
    /// </param>
    /// <param name="manager">The engine's document manager, which saves, exports and closes the document.</param>
    /// <param name="engine">The engine the document belongs to.</param>
    /// <param name="document">The engine document this surface wraps.</param>
    public DocumentSurface(
        DocumentManager manager,
        EngineRuntime engine,
        Document document,
        Action<Action>? post = null,
        CameraProfileStore? cameraProfiles = null
    )
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(document);
        _manager = manager;
        _document = document;
        _cameraProfiles = cameraProfiles;
        _lastSlices = document.CurrentRevision.Slices;
        _document.History.Changed += OnHistoryChanged;
        // Built once and held: the panels subscribe to Changed on these instances, so a fresh adapter
        // per property read would leave every subscription attached to an object nothing republishes.
        _layers = new DocumentLayerTreeSource(document, post);
        _edit = new DocumentLayerEditPort(document);
        _paint = new DocumentPaintPort(document);
        _selection = new DocumentSelectionPort(document);
        _transform = new DocumentTransformPort(document, engine.Text);
        _text = new DocumentTextPort(document, post);
        _shapes = new DocumentShapePort(document);
        _gradient = new DocumentGradientPort(document);
        _inpaint = new DocumentInpaintPort(document);
        _save = new DocumentSavePort(manager, document);
        _export = new ExportServiceAdapter(engine, document);
        _history = new HistoryLogFeed(document.History, post);
        _scrub = new DocumentScrubPort(document);
        _layerScrub = new DocumentLayerScrubPort(document);
        _histogram = new DocumentHistogramPort(document);
    }

    public DocumentId Id => _document.Id;
    public SizeI CanvasSize => _document.CurrentRevision.CanvasSize;
    public double Ppi => _document.CurrentRevision.Ppi;
    public ImmutableArray<Guide> Guides => _document.CurrentRevision.Guides;
    public ImmutableArray<Slice> Slices => _document.CurrentRevision.Slices;
    public ColorDepth Depth => _document.CurrentRevision.Depth;
    public ColorProfileId Profile => _document.CurrentRevision.Profile;
    public bool IsDirty => _document.History.IsDirty;
    public string? SourceFingerprint => _document.SourceFingerprint;

    public string? ReadOnlyReason
    {
        get => _document.ReadOnlyReason;
        set => _document.ReadOnlyReason = value;
    }
    public ILayerTreeSource Layers => _layers;
    public ILayerEditPort Edit => _edit;
    public ILayerThumbnailRenderer Thumbnails => _document.Thumbnails;
    public IDocumentPaintPort Paint => _paint;
    public IDocumentSelectionPort Selection => _selection;
    public IDocumentTransformPort Transform => _transform;
    public IDocumentTextPort Text => _text;
    public IDocumentSavePort Save => _save;
    public IExportPort Export => _export;
    public IHistoryFeed History => _history;
    public IAdjustmentScrubPort Scrub => _scrub;

    public ILayerScrubPort LayerScrub => _layerScrub;

    public IDocumentShapePort Shapes => _shapes;
    public IDocumentGradientPort Gradient => _gradient;
    public IHistogramPort Histogram => _histogram;
    public IInpaintPort Inpaint => _inpaint;

    public async Task<ThumbnailBitmap?> RenderCompositeThumbnailAsync(int maxSize, CancellationToken ct) =>
        await _document.RenderCompositeThumbnailAsync(maxSize, ct).ConfigureAwait(false);

    public event Action? DirtyChanged;

    public event Action? SlicesChanged;

    private void OnHistoryChanged(object? sender, HistoryChangedEventArgs e)
    {
        DirtyChanged?.Invoke();
        var slices = _document.CurrentRevision.Slices;
        if (slices == _lastSlices)
            return;
        _lastSlices = slices;
        SlicesChanged?.Invoke();
    }

    public bool BaseLayerChangedSinceDevelop => _document.BaseLayerChangedSinceDevelop;

    public Task<IDocumentDevelopPort> BeginDevelopAsync(CancellationToken ct = default) =>
        OpenDevelopAsync(fromCurrent: false, ct);

    public Task<IDocumentDevelopPort> BeginDevelopFromCurrentAsync(CancellationToken ct = default) =>
        OpenDevelopAsync(fromCurrent: true, ct);

    private async Task<IDocumentDevelopPort> OpenDevelopAsync(bool fromCurrent, CancellationToken ct)
    {
        var session = fromCurrent
            ? await _document.BeginDevelopFromCurrentAsync(ct).ConfigureAwait(true)
            : await _document.BeginDevelopAsync(ct).ConfigureAwait(true);
        // BeginDevelopAsync has already seeded/published DevelopState onto CurrentRevision by the time
        // it returns (Document.cs: PublishDevelop), so this reads the parameters the session actually
        // opened with — defaults on a first entry, or the last commit's on a re-entry — rather than
        // assuming DevelopParameters.Defaults, which would be wrong the second time a document is
        // developed.
        var develop = _document.CurrentRevision.Develop!;
        return new DocumentDevelopPort(
            session,
            develop.Parameters,
            develop.CameraReading,
            CameraProfilesFor(develop),
            develop.IsFirstDevelopEntry,
            DevelopCrop.FromCommitted(develop, _document.CurrentRevision.CanvasSize),
            DevelopGeometry.OrientedSize(develop.Geometry.Orientation, develop.Source.Pixels.Size),
            _document.LastDevelopEntryRecaptured,
            new DevelopThumbnailRenderer(_document)
        );
    }

    /// <summary>
    /// The profiles the Develop picker offers for this document's camera (spec §4): every match for its
    /// <c>UniqueCameraModel</c>, Adobe Standard first, each carrying the REAL persisted identity
    /// (<see cref="CameraProfileStore.Select"/>'s content SHA-256 and byte length) in place of the
    /// store's own scan-time cache key — so a selection can copy <c>ContentHash</c>/<c>Length</c>
    /// straight onto <see cref="DevelopParameters.CameraProfileId"/>/
    /// <see cref="DevelopParameters.CameraProfileBytes"/> with no lookup of its own. A profile that no
    /// longer reads (deleted, grown past the cap, or corrupted since the scan) is left out entirely —
    /// the store's own "one damaged file must not cost the thousands beside it" rule, applied here too.
    ///
    /// <para>Empty for a document with no camera to ask (a rendered source) or before a store has ever
    /// been installed. If this document's OWN stored selection is not among the matches, one
    /// placeholder entry is appended — <see cref="CameraProfileInfo.ProfileName"/> says so — so the
    /// picker can show it as unavailable rather than silently landing on Embedded matrix or on a
    /// different profile.</para>
    /// </summary>
    private List<CameraProfileInfo> CameraProfilesFor(DevelopState develop)
    {
        if (_cameraProfiles is not { } store || (develop.Source as RawFileSource)?.Camera is not { } camera)
            return [];

        List<CameraProfileInfo> profiles = [];
        foreach (var info in store.MatchesFor(camera.Make, camera.Model))
            if (store.Select(info.ContentHash) is { } selection)
                profiles.Add(info with { ContentHash = selection.ContentSha256, Length = selection.ByteLength });

        if (develop.Parameters.CameraProfileId is { Length: > 0 } id && !profiles.Exists(p => p.ContentHash == id))
            profiles.Add(
                new CameraProfileInfo(id, "Missing profile", camera.Model, Path: "", develop.Parameters.CameraProfileBytes ?? 0)
            );

        return profiles;
    }

    public IFrameSource CreateFrameSource(in ViewportSpec spec) => new ViewportFrameSource(_document.CreateViewport(spec));

    public async Task CloseAsync()
    {
        Release();
        await _manager.CloseAsync(_document.Id).ConfigureAwait(true);
    }

    public void Dispose() => Release();

    /// <summary>
    /// Detaches every engine subscription this surface holds and releases native resources. Called from
    /// both teardown paths because nothing disposes the surface: EditorDocument.DisposeAsync closes
    /// it and drops it, so a close-only teardown would leak the adapters' Document.Changed and
    /// HistoryLog.Changed handlers for the lifetime of the document. Every Dispose body here is idempotent, so
    /// this is too.
    /// </summary>
    private void Release()
    {
        _document.History.Changed -= OnHistoryChanged;
        _layers.Dispose();
        _history.Dispose();
        _export.Dispose();
    }
}

/// <summary>
/// Adapts InteractiveSession&lt;DevelopSessionValue&gt; to <see cref="IDocumentDevelopPort"/>. Tracks
/// <see cref="Current"/> itself because the session exposes no getter for its own last-updated value —
/// only Update/Commit/Cancel.
///
/// <para><b>Keeping that record and the canvas in step is this class's own job, and it is done twice, in
/// opposite directions.</b> <see cref="CancelAsync"/> restores <see cref="Current"/> to
/// <paramref name="opening"/>, mirroring the baseline revision the engine republishes under it. A commit
/// that did NOT land republishes that same baseline but leaves the session alive holding the person's
/// parameters, so there the canvas is what has to move: see <c>RestorePreviewAsync</c>.</para>
/// </summary>
public sealed class DocumentDevelopPort(
    InteractiveSession<DevelopSessionValue> session,
    DevelopParameters opening,
    DevelopCameraReading? cameraReading,
    IReadOnlyList<CameraProfileInfo> cameraProfiles,
    bool isFirstDevelopEntry,
    DevelopCrop openingCrop,
    SizeI orientedSize,
    bool recaptured,
    DevelopThumbnailRenderer? thumbnails = null
) : IDocumentDevelopPort
{
    private readonly DevelopParameters _opening = opening;
    private DevelopParameters _current = opening;

    public DevelopCameraReading? CameraReading { get; } = cameraReading;

    public IReadOnlyList<CameraProfileInfo> CameraProfiles { get; } = cameraProfiles;

    public bool IsFirstDevelopEntry { get; } = isFirstDevelopEntry;

    private readonly DevelopCrop _openingCrop = openingCrop;
    private DevelopCrop _crop = openingCrop;
    private bool _cropMode;

    public DevelopCrop Crop => _crop;

    public bool CropMode => _cropMode;

    public SizeI OrientedSize { get; } = orientedSize;

    public bool Recaptured { get; } = recaptured;

    // The engine records the value it will commit before the preview renders, so every post is built from these.
    private DevelopParameters _latestParameters = opening;
    private DevelopCrop _latestCrop = openingCrop;
    private bool _latestCropMode;
    private SharpeningPreview _latestPreview;

    /// <summary>The preview mode of the last value this port handed the session.</summary>
    internal SharpeningPreview LastPostedPreview { get; private set; }

    /// <summary>The preview mode this port holds and will carry on its next post.</summary>
    internal SharpeningPreview LatestPreview => _latestPreview;

    private Task PostAsync(DevelopSessionValue value)
    {
        LastPostedPreview = value.Preview;
        return session.UpdateAsync(value);
    }

    private DevelopSessionValue ValueOf(DevelopParameters parameters) =>
        new(parameters, _latestCrop, _latestCropMode, _latestPreview);

    /// <summary>
    /// Whether the engine session has been handed a value yet. It refuses a commit before its first one,
    /// and entering Develop supplies none: <c>Document.BeginDevelopAsync</c> installs the composite and
    /// posts nothing. See <see cref="CommitAsync"/>.
    /// </summary>
    private bool _posted;

    public DevelopParameters Current => _current;

    public DevelopCompareMode CompareMode { get; private set; }

    public async Task UpdateAsync(DevelopParameters parameters)
    {
        _latestParameters = parameters;
        if (CompareMode == DevelopCompareMode.Before)
        {
            // A slider moved while the "before" picture is up changes what compare will return TO, not
            // what is on screen now. Pushing it at the session would replace the source with a preview
            // the person cannot see and did not ask to see.
            _current = parameters;
            return;
        }
        // ConfigureAwait(true), and not for this method's own sake: whatever resumes here is also what
        // COMPLETES the task DevelopPanelViewModel.Post hangs its fault continuation on, and that
        // continuation is ExecuteSynchronously against TaskScheduler.Default. Under the framework's
        // synchronization context this resumption is the UI thread, so the fault runs there and the
        // modal dialog behind it is raised from the only thread allowed to raise one. Flipped to false
        // for the throughput it looks like it would buy, that dialog silently moves to a pool thread.
        await PostAsync(ValueOf(parameters)).ConfigureAwait(true);
        _posted = true;
        _current = parameters;
    }

    public async Task UpdateCropAsync(DevelopCrop crop, bool cropMode)
    {
        ArgumentNullException.ThrowIfNull(crop);
        var parameters = CompareMode == DevelopCompareMode.Before ? DevelopParameters.Defaults : _latestParameters;
        _latestCrop = crop;
        _latestCropMode = cropMode;
        try
        {
            await PostAsync(
                    new DevelopSessionValue(
                        parameters,
                        crop,
                        cropMode,
                        CompareMode == DevelopCompareMode.Before ? SharpeningPreview.None : _latestPreview
                    )
                )
                .ConfigureAwait(true);
        }
        catch
        {
            // A refused frame must not ride every later post.
            if (Equals(_latestCrop, crop) && _latestCropMode == cropMode)
            {
                _latestCrop = _crop;
                _latestCropMode = _cropMode;
            }
            throw;
        }
        _posted = true;
        _crop = crop;
        _cropMode = cropMode;
    }

    /// <summary>
    /// Posts the identity parameters, or the person's own, as an ordinary preview — the same channel
    /// every slider move uses. <see cref="Current"/> is deliberately NOT written: it is what
    /// DevelopSessionCoordinator rebuilds the slider panel from on a tab switch, so a compare that
    /// reported identity there would reset every slider the person had moved.
    /// </summary>
    public async Task SetCompareAsync(DevelopCompareMode mode)
    {
        if (mode == CompareMode)
            return;
        await PostAsync(
                mode == DevelopCompareMode.Before
                    ? new DevelopSessionValue(DevelopParameters.Defaults, _latestCrop, _latestCropMode)
                    : ValueOf(_latestParameters)
            )
            .ConfigureAwait(true);
        _posted = true;
        // Written AFTER the await, as _current is in UpdateAsync and CancelAsync: this flag describes
        // the composite, so it must not run ahead of one. An update that throws would otherwise leave
        // it stuck on Before, and UpdateAsync withholds slider posts while comparing — every later
        // edit would be recorded and silently dropped on the way to the canvas.
        CompareMode = mode;
    }

    public async Task SetPreviewAsync(SharpeningPreview mode)
    {
        // Nothing is held, so there is nothing to clear: after a commit the session is closed and a post would fault.
        if (mode == SharpeningPreview.None && _latestPreview == SharpeningPreview.None)
            return;
        _latestPreview = mode;
        // While "before" is up the mode is held, as parameters are: compare's own posts carry none, so Alt
        // held during a compare toggle never greys the "before" picture.
        if (CompareMode == DevelopCompareMode.Before)
            return;
        try
        {
            await PostAsync(ValueOf(_latestParameters)).ConfigureAwait(true);
        }
        catch (InvalidOperationException) when (mode == SharpeningPreview.None)
        {
            // Alt released after the document closed: there is no picture left to clear. ObjectDisposedException
            // derives from this, as in RestorePreviewAsync. A commit cannot be what refused it, because CommitAsync
            // drops the held mode first and the guard above returns. The catch also takes a develop fault raised
            // while rendering the cleared picture; that leaves the mask on screen, but the next post of the same
            // parameters raises the fault again where it is reported. Asking for a preview still faults, because
            // that is a request the person made and can be told about.
            return;
        }
        _posted = true;
    }

    public Task<ThumbnailBitmap?> RenderThumbnailAsync(DevelopParameters parameters, int maxSize, CancellationToken ct) =>
        thumbnails is null ? Task.FromResult<ThumbnailBitmap?>(null) : thumbnails.RenderAsync(parameters, maxSize, ct);

    public async Task<DevelopCommitOutcome> CommitAsync(IProgress<double>? progress, CancellationToken ct)
    {
        _latestPreview = SharpeningPreview.None;
        // The engine bakes what the session was last given, which while comparing is the identity
        // record. Without this a commit taken with the "before" picture up would flatten the
        // photograph back to its source and throw the develop away.
        //
        // The flag does NOT come back if the commit then fails, and must not. This call takes no token
        // and runs to completion, so the identity record the comparison posted is already off the canvas
        // — replaced by the person's own parameters — before the cancellable work below begins, and
        // nothing on the failure path puts Before back — the restore below re-posts these same
        // parameters, never the comparison. Off is what this port last posted, so it is the
        // only value it can report honestly whichever way the commit then goes. That used to rest on the
        // session being dead by now; it no longer is, since a cancelled or refused commit leaves it
        // usable, and the conclusion holds for a live one for its own reason: UpdateAsync withholds
        // slider posts while comparing, so a port left reporting Before would silently drop every later
        // edit, and SetCompareAsync puts the comparison back the moment the person asks for it.
        await SetCompareAsync(DevelopCompareMode.Off).ConfigureAwait(true);

        // InteractiveSession<TValue>.CommitAsync refuses a session that has never been given a value,
        // and entering Develop gives it none. So "enter Develop, press Edit in Editor" — the first thing
        // anyone tries — would throw "no interactive value to commit" rather than baking the record this
        // port already reports as Current. Posting it first makes that the no-op commit it looks like:
        // by the identity guarantee the opening parameters composite byte-for-byte as the source, so the
        // commit writes no tile deltas and raises no warning.
        if (!_posted)
            await UpdateAsync(_current).ConfigureAwait(true);

        CommandResult result;
        try
        {
            result = await session.CommitAsync(ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            await RestorePreviewAsync().ConfigureAwait(true);
            throw;
        }

        // A refusal reaches here rather than the catch: Document.ExecuteAsync turns every
        // ImagingException into a CommandResult.Fail. The engine re-arms the session on both
        // paths, so both need the picture back.
        if (!result.Succeeded)
            await RestorePreviewAsync().ConfigureAwait(true);

        return new DevelopCommitOutcome(
            result.Succeeded,
            HasWarning(result, DevelopWarning.BaseChangedUnderEdits),
            HasWarning(result, DevelopWarning.BaseLayerEditsDiscarded)
        );
    }

    /// <summary>
    /// Puts the person's own parameters back on the canvas after a commit that did not land, so the
    /// picture agrees with the sliders again.
    ///
    /// <para><b>Why it is needed at all.</b> A commit's first act, inside the engine, is to republish the
    /// session baseline and drop every preview — that is what makes the bake one undo step. Until v0.19
    /// the session died with it and the shell rebuilt the whole Develop view, which reset both halves
    /// together. The session now survives, so nothing resets anything: without this the canvas keeps
    /// showing the undeveloped picture while <see cref="Current"/>, and the ten sliders bound to it,
    /// still report the develop the person did. This is the sibling of <see cref="CancelAsync"/>, which
    /// mirrors the same republish the other way — there the baseline is what the canvas keeps, so
    /// <see cref="Current"/> is moved to meet it.</para>
    ///
    /// <para><b>Compare is off by the time this runs</b>, either because it already was or because
    /// <see cref="CommitAsync"/> turned it off through an untokened call before the cancellable work
    /// began. So this posts through a session that is not withholding, and it writes neither
    /// <see cref="CompareMode"/> nor <see cref="Current"/> — both already say what this restores.</para>
    ///
    /// <para><b>It must not assume the session survived.</b> The engine re-arms on a failure only if the
    /// session is still there to claim it (<c>InteractiveSession.TryClaimRearm</c>), and a close or an
    /// exit landing mid-bake wins that race instead — leaving a session that refuses every entry point.
    /// A canvas nobody is looking at is not worth turning a cancellation into the window's Error dialog,
    /// so that refusal is swallowed.</para>
    ///
    /// <para><b>What the catch actually covers is wider than that, deliberately.</b>
    /// <c>ObjectDisposedException</c> DERIVES from <c>InvalidOperationException</c>, so this also absorbs
    /// the document tearing down underneath the post — <c>WorkerPool.Enqueue</c>'s disposed guard, and a
    /// disposed write gate in <c>Document.RunOnWriterLaneAsync</c>. That is the close-racing-a-commit
    /// case, and absorbing it is the right outcome for the same reason: the document is going away, and
    /// the person is better served by the cancelled-or-refused notice than by an Error dialog about a
    /// canvas that no longer exists. It is NOT a catch-all: the faults worth hearing about on this path
    /// are <c>DevelopSourceUnavailableException</c> and its <c>ImagingException</c> siblings, and
    /// every one of those still propagates.</para>
    /// </summary>
    private async Task RestorePreviewAsync()
    {
        try
        {
            await PostAsync(ValueOf(_latestParameters)).ConfigureAwait(true);
        }
        catch (InvalidOperationException)
        {
            // The session refusing (closed, or still Committing behind a second press the app already
            // greys), or -- through the derived ObjectDisposedException -- the document going away under
            // the post. Neither leaves a canvas this port can put right.
        }
    }

    public async Task CancelAsync()
    {
        _latestPreview = SharpeningPreview.None;
        await session.CancelAsync().ConfigureAwait(true);
        _current = _opening;
        _crop = _openingCrop;
        _cropMode = false;
        _latestParameters = _opening;
        _latestCrop = _openingCrop;
        _latestCropMode = false;
        // The cancel already put the opening composite back on screen, so the comparison is over
        // whether this says so or not; leaving the flag set would only make the port lie about it.
        CompareMode = DevelopCompareMode.Off;
    }

    public ValueTask DisposeAsync() => session.DisposeAsync();

    private static bool HasWarning(CommandResult result, string code) => result.Warnings.Any(w => w.Code == code);
}

/// <summary>
/// The one funnel through which any document can be opened (Task 10, ledger R6). Both entry points
/// below await the SAME camera-profile scan before ever handing a path to the engine, which is what
/// guarantees <see cref="EngineRuntime.CameraProfiles"/> is installed before a <c>Document</c> can exist
/// to capture it — <c>Document.SeedDevelopSource</c>/<c>BuildDevelopState</c> capture it exactly once
/// per document, with no later chance to re-capture it, so a document whose open began while a scan was
/// still running would otherwise answer "embedded" for its whole life, even after the scan lands. This
/// is proof by construction rather than a race won by timing: nothing downstream of either open method
/// can run until <see cref="_cameraProfilesReady"/> has completed.
///
/// <para>The scan itself runs on a thread-pool thread (<see cref="Task.Run(Func{Task})"/>), started once
/// here at composition time rather than on the first open: Adobe's directory holds several thousand
/// `.dcp` files and costs roughly 538 ms to index (spec §6 risk 4), and by the time a person has picked
/// a file through a dialog that wait has almost always already finished. It never runs on the UI thread,
/// so the cost is felt — at most — as a slightly longer wait on the very first open of a session, never
/// a freeze.</para>
///
/// <para><see cref="EngineRuntime.CameraProfiles"/> itself stays a plain, unsynchronised setter: this
/// class is its only production writer, and that write happens exactly once, awaited to completion
/// before either open method below ever reaches the engine. Task completion is itself a synchronisation
/// point, so the single write here is guaranteed visible to every later reader on every later document
/// thread without a separate barrier — deliberately, not by oversight.</para>
/// </summary>
public sealed class EngineDocumentOpenPort : IDocumentOpenPort
{
    private readonly EngineRuntime _engine;
    private readonly Action<Action>? _post;
    private readonly Task<CameraProfileStore> _cameraProfilesReady;

    public EngineDocumentOpenPort(EngineRuntime engine, Action<Action>? post = null)
        : this(engine, post, DefaultScanAsync) { }

    /// <summary>
    /// Test seam: substitutes how the machine's camera-profile store is produced, so a test can point it
    /// at a temp directory and control exactly when the scan finishes — proving the sequencing guarantee
    /// above rather than merely hoping a real scan happens to race the same way twice.
    /// </summary>
    internal EngineDocumentOpenPort(
        EngineRuntime engine,
        Action<Action>? post,
        Func<Task<CameraProfileStore>> scanCameraProfilesAsync
    )
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(scanCameraProfilesAsync);
        _engine = engine;
        _post = post;
        _cameraProfilesReady = InstallAsync(engine, scanCameraProfilesAsync);
    }

    private static async Task<CameraProfileStore> InstallAsync(
        EngineRuntime engine,
        Func<Task<CameraProfileStore>> scanCameraProfilesAsync
    )
    {
        var store = await scanCameraProfilesAsync().ConfigureAwait(false);
        engine.CameraProfiles = store;
        return store;
    }

    private static Task<CameraProfileStore> DefaultScanAsync() =>
        Task.Run(() =>
        {
            var store = new CameraProfileStore();
            try
            {
                store.Scan();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leaves the store empty rather than failing every future open: an unreadable
                // profile directory is the same "nothing installed" outcome CameraProfileStore
                // itself already treats as ordinary for a single root or a single file.
            }
            return store;
        });

    public async Task<OpenedDocument> OpenAsync(
        string path,
        IProgress<OperationProgress>? progress,
        CancellationToken ct,
        ImmutableArray<Slice>? slices = null
    )
    {
        var cameraProfiles = await _cameraProfilesReady.ConfigureAwait(true);
        var manager = _engine.Documents;
        var result = await manager.OpenAsync(path, new OpenOptions(Slices: slices), progress, ct).ConfigureAwait(true);
        return new OpenedDocument(new DocumentSurface(manager, _engine, result.Document, _post, cameraProfiles), result.Warnings);
    }

    public async Task<OpenedDocument> OpenRawAsync(string path, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var cameraProfiles = await _cameraProfilesReady.ConfigureAwait(true);
        var manager = _engine.Documents;
        var result = await manager.OpenRawAsync(path, progress, ct).ConfigureAwait(true);
        return new OpenedDocument(new DocumentSurface(manager, _engine, result.Document, _post, cameraProfiles), result.Warnings);
    }
}

public sealed class EnginePlaceSourcePort(DocumentManager manager) : IPlaceSourcePort
{
    public Task<PlacedSourceResult> LoadAsync(string path, IProgress<OperationProgress>? progress, CancellationToken ct) =>
        manager.PlacedSources.LoadAsync(path, progress, ct);

    public Task<CommandResult> PlaceAsync(IDocumentSurface target, TileSurface source, string layerName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        foreach (var document in manager.OpenDocuments)
            if (document.Id == target.Id)
                return document.ExecuteAsync(new PlaceLayerCommand(source, layerName), null, ct);

        // Place awaits a file decode, so the target can be closed underneath it. A refusal keeps that
        // race on the same reporting path as every other reason the engine declines the command.
        return Task.FromResult(
            CommandResult.Fail(new CommandFailure("DocumentClosed", $"Document {target.Id.Value} is not open."))
        );
    }
}

public sealed class EngineDocumentCreatePort(EngineRuntime engine) : IDocumentCreatePort
{
    public async Task<OpenedDocument> CreateFromSurfaceAsync(
        ClipboardReadResult read,
        double ppi,
        ColorDepth depth,
        ColorProfileId workingDefault,
        ImportColorPolicy policy,
        CancellationToken ct,
        ImmutableArray<Slice>? slices = null
    )
    {
        ArgumentNullException.ThrowIfNull(read);
        var content =
            read.Decoded.Surface ?? throw new InvalidOperationException("The clipboard read carries no pixels to adopt.");

        // One import-colour rule for every source. Clipboard pixels are always untagged, so every policy
        // resolves to the working default with no warning — the value here is single-sourcing the rule.
        var decision = ColorPolicies.PlanImport(embedded: null, workingDefault, policy);
        var manager = engine.Documents;
        var document = await manager
            .CreateFromSurfaceAsync(content, ppi, depth, decision.Working, ct, slices)
            .ConfigureAwait(true);

        // Never disposes `read`: the caller owns it and drops the transient tile reference afterwards.
        return new OpenedDocument(
            new DocumentSurface(manager, engine, document),
            decision.Warning is { } warning ? [warning] : []
        );
    }
}
