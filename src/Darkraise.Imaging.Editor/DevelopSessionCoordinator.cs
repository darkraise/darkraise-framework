using System.Collections.Immutable;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Develop;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

/// <summary>What a person chose when asked about Develop edits not yet applied (D133).</summary>
public enum DevelopLeaveChoice
{
    Apply,
    Discard,
    Cancel,
}

/// <summary>What entering Develop does with a bottom layer painted since it was last developed.</summary>
public enum DevelopEntryChoice
{
    DevelopOriginal,
    StartFromCurrent,
    Cancel,
}

/// <summary>
/// Turns a document's Develop VIEW into a develop SESSION (spec §3.4, §4.3). Entering opens
/// <see cref="IDocumentSurface.BeginDevelopAsync"/>, builds a <see cref="DevelopPanelViewModel"/> over
/// what it returns and puts the ten sliders in the panel column; leaving cancels and disposes the
/// session and gives the editor's own groups back.
///
/// <para><b>The canvas's compare badge (spec R3) follows the same lifetime as the panel</b>, set in
/// <see cref="ShowPanel"/> and cleared in <see cref="DetachPanel"/>: both already fire exactly when a
/// session's port becomes the one on screen and exactly when it stops being that, so the badge asking
/// the same question the panel already answers — is THIS the active document's open session — needs no
/// bookkeeping of its own.</para>
///
/// <para><b>The whole difficulty is one asymmetry.</b> <see cref="DevelopCommandRegistrar"/> writes
/// <see cref="EditorDocument.ViewMode"/> SYNCHRONOUSLY, and the open is ASYNCHRONOUS because it
/// awaits the engine's document write gate. So a person can be back in the Layers view — or have closed
/// the picture altogether — before the engine hands anything over. Every session therefore carries its
/// own cancellation and its own identity, and a session that arrives after the workspace stopped wanting
/// it is cancelled and disposed rather than attached: an abandoned one would hold the document's single
/// interactive slot for the rest of its life.</para>
///
/// <para><b>Per document, in order.</b> Each workspace has its own session and its own queue, so two
/// pictures entering Develop at once cannot cross their ports, and a re-entry cannot reach the engine
/// until the session before it has been let go — the engine permits ONE interactive session per document
/// and would refuse the second outright.</para>
///
/// <para><b>The panel column follows the ACTIVE document</b>, because there is only one of it. A
/// background tab keeps its session; it just has nowhere to show it until it is the tab in front again.</para>
///
/// <para>All of this runs on the UI thread, like every other per-document panel in this builder: the
/// view-mode writes arrive from command handlers, and the awaits below resume through the framework's
/// synchronization context.</para>
/// </summary>
/// <param name="canvas">
/// The one canvas the shell paints the active document on. Read only through
/// <see cref="CanvasControl.CompareBadge"/> — this coordinator sets and clears that single delegate
/// property and never touches anything else on it.
/// </param>
/// <param name="presetStore">
/// Where develop presets live (FR-DEV-04). One store for the whole shell rather than one per session:
/// it is a folder on disk, shared by every document, and the host already seeded
/// it once at startup so entering Develop twice does not re-scan the shipped starter pack twice.
/// </param>
/// <param name="documents">The open workspaces, whose active document decides which session the panel column shows.</param>
/// <param name="region">The panel column the Develop panel replaces the editor's own groups in.</param>
/// <param name="layout">The panel layout the editor's own groups are restored through when a session ends.</param>
/// <param name="reportError">Where an open or commit failure is reported, as the window's Error dialog.</param>
/// <param name="reportNotice">Where a non-fatal notice is reported. Null drops it.</param>
public sealed class DevelopSessionCoordinator(
    IEditorDocuments documents,
    PanelRegion region,
    PanelLayoutController layout,
    CanvasControl canvas,
    DevelopPresetStore presetStore,
    Action<string> reportError,
    Action<string>? reportNotice = null
) : IDisposable
{
    internal const string RecapturedNotice =
        "This picture was resized, changed depth or transformed since it was developed, so Develop "
        + "started again from the picture as it is now. Earlier develop settings and the link to the "
        + "raw file no longer apply.";

    /// <summary>Spec §9's own wording for the badge: "A badge reading Before draws in a canvas corner
    /// while CompareMode == DevelopCompareMode.Before."</summary>
    private const string BeforeCaption = "Before";

    private readonly Dictionary<EditorDocument, WorkspaceState> _states = [];
    private EditorDocument? _shown;
    private DevelopPanelViewModel? _model;
    private DevelopPresetsViewModel? _presets;
    private IDisposable? _view;
    private CompareCapture? _capture;
    private DevelopHistogramView? _histogram;
    private bool _clippingMap;
    private bool _attached;
    private bool _disposed;

    /// <summary>
    /// Starts following the registry. Idempotent, and it picks up whatever is already open — a workspace
    /// registered before this ran is not a workspace this may ignore.
    /// </summary>
    public void Attach()
    {
        if (_attached || _disposed)
            return;
        _attached = true;
        ((INotifyCollectionChanged)documents.Workspaces).CollectionChanged += OnWorkspacesChanged;
        documents.ActiveChanged += OnActiveChanged;
        foreach (var workspace in documents.Workspaces)
            Track(workspace);
        SyncActiveWorkspace();
    }

    /// <summary>
    /// The workspace's open session, or null when it is not in the Develop view — or is, but the engine
    /// has not handed the session over yet.
    /// </summary>
    public IDocumentDevelopPort? SessionFor(EditorDocument workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        return _states.TryGetValue(workspace, out var state) ? state.Current?.Port : null;
    }

    /// <summary>
    /// Whether this workspace is in a develop session at this instant — spec §4.4's question, asked by
    /// <see cref="Input.ShortcutManager"/> to decide whether a bare-letter editor chord is live.
    ///
    /// <para>Deliberately NOT <see cref="SessionFor"/>: that hands back the engine PORT, which arrives
    /// some frames after the view switches because the open waits on the document write gate. The
    /// column, the switcher and the person's own eyes all say Develop for that whole stretch, so
    /// answering "not yet" there would let B pick up the brush in a view that has no brush in it. A
    /// session that then fails to open clears itself and puts the view mode back, which takes this
    /// with it.</para>
    ///
    /// <para>A null workspace answers false rather than throwing, unlike <see cref="SessionFor"/>: no
    /// document open at all is the ordinary resting state of the window this is asked from, not a
    /// caller mistake.</para>
    /// </summary>
    public bool IsDeveloping(EditorDocument? workspace) =>
        workspace is not null && _states.TryGetValue(workspace, out var state) && state.Current is not null;

    /// <summary>
    /// Whether <paramref name="document"/>'s session holds parameters or a crop other than the ones it opened with, for any
    /// open document, active or not (spec §3.2). False outside Develop and while the session is still opening.
    /// </summary>
    public bool HasPendingEdits(EditorDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!_states.TryGetValue(document, out var state) || state.Current is not { Port: { } port } session)
            return false;
        var (parameters, crop) = PendingPair(document, port);
        return parameters != session.OpeningParameters || crop != session.OpeningCrop;
    }

    /// <summary>Raised when <see cref="HasPendingEdits"/> changes for a document, which is when its tab dot moves.</summary>
    public event Action<EditorDocument>? PendingEditsChanged;

    /// <summary>
    /// Bakes <paramref name="document"/>'s session as Edit in Editor does for the active one, whether or not it is the
    /// active one, and returns once the session has been let go. Does nothing when the document is not developing.
    /// </summary>
    public async Task CommitAsync(EditorDocument document, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (CommitCommand is not { } commit || SessionFor(document) is not { } port || commit.IsCommitting(document))
            return;
        bool shown = ReferenceEquals(_shown, document);
        if (shown)
        {
            await SettleCompareCaptureAsync().ConfigureAwait(true);
            SetCommitting(true);
        }
        try
        {
            await commit.ExecuteAsync(document, port, ct).ConfigureAwait(true);
        }
        finally
        {
            if (shown)
                SetCommitting(false);
        }
        if (_states.TryGetValue(document, out var state))
            await state.Queue.ConfigureAwait(true);
    }

    /// <summary>Ends <paramref name="document"/>'s session without applying it, and returns once it has been let go.</summary>
    public async Task DiscardAsync(EditorDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!_states.TryGetValue(document, out var state))
            return;
        document.ViewMode = DocumentViewMode.Layers;
        await state.Queue.ConfigureAwait(true);
    }

    /// <summary>The question asked before Develop edits not yet applied are left (spec §3.2); the shell asks it too.</summary>
    public static string LeaveQuestion(string documentTitle) => $"Apply your Develop edits to \"{documentTitle}\"?";

    /// <summary>What Save asks inside Develop while edits are pending (D134).</summary>
    public const string SaveQuestion = "Apply your Develop edits and save?";

    /// <summary>Asks a Develop question: the message, and whether it is Save's (Apply and Save, or Cancel). The workspace
    /// opens the dialog; with nothing set the answer is Cancel, which loses nothing.</summary>
    internal Func<string, bool, CancellationToken, Task<DevelopLeaveChoice>>? Ask { get; set; }

    /// <summary>
    /// The Layers switch's and Exit Develop's question (D133): true at once with nothing pending; otherwise asks Apply,
    /// Discard or Cancel, applies on Apply, and answers whether the caller may go on to Layers. The coordinator's own returns
    /// to Layers, after a bake or a failed open, never ask.
    /// </summary>
    public async Task<bool> ConfirmLeaveAsync(EditorDocument document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!HasPendingEdits(document))
            return true;
        var choice = Ask is { } ask
            ? await ask(LeaveQuestion(document.DisplayTitle), false, ct).ConfigureAwait(true)
            : DevelopLeaveChoice.Cancel;
        switch (choice)
        {
            case DevelopLeaveChoice.Apply:
                await CommitAsync(document, ct).ConfigureAwait(true);
                return document.ViewMode != DocumentViewMode.Develop;
            case DevelopLeaveChoice.Discard:
                return true;
            default:
                // The switcher moved to Edit when it was pressed; this puts it back on Develop.
                SessionStateChanged?.Invoke();
                return false;
        }
    }

    /// <summary>
    /// Save's question inside Develop (D134): true at once with nothing pending; otherwise asks Apply and Save or Cancel,
    /// and answers true only once the edits have been applied.
    /// </summary>
    public async Task<bool> ConfirmSaveAsync(EditorDocument document, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!HasPendingEdits(document))
            return true;
        var choice = Ask is { } ask ? await ask(SaveQuestion, true, ct).ConfigureAwait(true) : DevelopLeaveChoice.Cancel;
        if (choice != DevelopLeaveChoice.Apply)
            return false;
        await CommitAsync(document, ct).ConfigureAwait(true);
        return !HasPendingEdits(document) && document.ViewMode != DocumentViewMode.Develop;
    }

    /// <summary>
    /// What <paramref name="document"/>'s session would bake now, or null outside Develop: what Export As and Copy Merged
    /// from Develop produce (D134). A crop-mode frame is snapped as the commit snaps it.
    /// </summary>
    public (DevelopParameters Parameters, DevelopCrop Crop)? DevelopedValue(EditorDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (SessionFor(document) is not { } port)
            return null;
        var (parameters, crop) = PendingPair(document, port);
        bool cropMode = ReferenceEquals(_shown, document) && _model is { } model ? model.CropMode : port.CropMode;
        return (parameters, cropMode ? crop with { Frame = DevelopCrop.SnapInward(crop.Frame) } : crop);
    }

    /// <summary>Edit in Editor, as the Develop registrar runs it; the workspace sets it once both exist.</summary>
    internal EditInEditorCommand? CommitCommand { get; set; }

    // The panel's record leads the port's, which is written only after each post has landed.
    private (DevelopParameters Parameters, DevelopCrop Crop) PendingPair(EditorDocument document, IDocumentDevelopPort port) =>
        ReferenceEquals(_shown, document) && _model is { } model ? (model.Session, model.Crop) : (port.Current, port.Crop);

    private void UpdatePending(EditorDocument document)
    {
        bool pending = HasPendingEdits(document);
        if (document.HasPendingDevelopEdits == pending)
            return;
        document.HasPendingDevelopEdits = pending;
        PendingEditsChanged?.Invoke(document);
    }

    /// <summary>
    /// True when the ACTIVE document's develop panel is holding a preset application that can be put
    /// back (decision D49) — what the shell's Undo predicate asks before it asks layer history.
    ///
    /// <para>Null-safe at every level, and that is the whole point rather than defensiveness: no
    /// document open, no session on the one that is, or a session with nothing applied all answer
    /// false, which is what leaves Ctrl+Z behaving exactly as it always has everywhere else.</para>
    ///
    /// <para>Read off <see cref="_model"/> — the panel of the document ON SCREEN — and not off the
    /// per-workspace state, deliberately: a background tab keeps its session and its own applied
    /// preset, and Ctrl+Z belongs to the picture the person is looking at.</para>
    /// </summary>
    public bool CanRestoreApplied => _model is { CanRestoreApplied: true };

    /// <summary>Develop's undo on the panel on screen (D137); false with nothing to undo.</summary>
    public bool TryRestoreApplied() => _model?.RestoreApplied() ?? false;

    /// <summary>Develop's redo on the panel on screen; false with nothing to redo.</summary>
    public bool TryRedoApplied() => _model?.RedoApplied() ?? false;

    /// <summary>
    /// True while the document on screen is in Develop, which is when the shell's Undo must not reach the
    /// editor's history (v0.32, D76). Asked through <see cref="IsDeveloping"/> rather than off the panel,
    /// so the frames between switching the view and the session opening count as Develop too.
    /// </summary>
    public bool IsInSession => IsDeveloping(documents.Active);

    /// <summary>Replaces the compare capture's 250 ms debounce clock. Test-only: a headless test has no time to wait.</summary>
    internal Func<TimeSpan, CancellationToken, Task>? CompareDelayForTest { get; set; }

    internal DevelopPanelViewModel? ModelForTest => _model;

    internal DevelopPresetsViewModel? PresetsForTest => _presets;

    /// <summary>
    /// Ends a split or side-by-side capture in flight and completes once the session is back on Off (spec §6.5).
    /// <see cref="DevelopCommandRegistrar"/> awaits it before the backslash toggle and before Edit in Editor, which
    /// both read the session's compare mode and must read the person's rather than the capture's.
    /// </summary>
    public Task SettleCompareCaptureAsync() => _capture?.SettleAsync() ?? Task.CompletedTask;

    /// <summary>Develop's Reset (v0.32, D82), on the panel of the document on screen.</summary>
    public void ResetActive() => _model?.Reset();

    private DevelopCropController? _cropController;
    private CanvasViewState? _viewAtCropModeChange;

    /// <summary>R and the panel's toggle: crop mode on the session on screen.</summary>
    public void ToggleCropMode()
    {
        if (_model is { } model)
            model.CropMode = !model.CropMode;
    }

    // Crop mode takes the canvas's input as a modal gesture, the seam Free Transform uses: it runs
    // ahead of the active tool without replacing it, so the rail and the tool are untouched. The canvas
    // refits because it has just changed size (the square in crop mode, the frame outside it).
    private void OnCropModeSettled(bool resized)
    {
        if (_model is not { } model || _cropController is not { } crop)
            return;
        if (model.CropMode)
            canvas.ActiveGesture = crop;
        else if (ReferenceEquals(canvas.ActiveGesture, crop))
            canvas.ActiveGesture = null;
        // A zoom or pan made while the crop post was in flight is the person's choice and outranks the refit.
        var before = _viewAtCropModeChange;
        _viewAtCropModeChange = null;
        if (!resized)
            return;
        if (
            before is null
            || canvas.Workspace is not { } workspace
            || ReferenceEquals(workspace.View, before)
            || workspace.ViewIsAutoFit
        )
            canvas.FitToWindow();
        canvas.InvalidateOverlay();
    }

    private void ClearCropGesture()
    {
        if (_cropController is { } crop && ReferenceEquals(canvas.ActiveGesture, crop))
            canvas.ActiveGesture = null;
    }

    /// <summary>
    /// Raised when <see cref="CanRestoreApplied"/> may have changed: after a preset is applied and after
    /// one is put back. The menu bar's Undo row is push-refreshed, not polled — the shell re-evaluates
    /// it from history notifications and on a document switch, and neither fires for a preset, so
    /// without this the row stays greyed after an apply while Ctrl+Z, which the dispatcher evaluates
    /// live, works. Relayed from the panel's own property change rather than exposing the panel, for
    /// ruling R21's reason. Also raised when the document on screen enters or leaves Develop, because
    /// <see cref="IsInSession"/> keeps Undo available for the whole session (v0.32, D76).
    /// </summary>
    public event Action? RestoreAvailabilityChanged;

    /// <summary>
    /// Asked before a session opens on a document whose bottom layer was painted since it was last developed.
    /// Null opens the session over the original, as before the question existed.
    /// </summary>
    public Func<EditorDocument, CancellationToken, Task<DevelopEntryChoice>>? AskBaseLayerChanged { get; set; }

    private Label? _hiddenLayersNotice;

    /// <summary>The line under the histogram, or null with nothing above the base. A group counts once.</summary>
    internal static string? HiddenLayersNotice(ImmutableArray<LayerRowInfo> rows)
    {
        int above = rows.Count(r => r.Depth == 0) - 1;
        return above switch
        {
            <= 0 => null,
            1 => "Developing the bottom layer. 1 layer above it is hidden in Develop.",
            _ =>
                $"Developing the bottom layer. {above.ToString(CultureInfo.InvariantCulture)} layers above it are hidden in Develop.",
        };
    }

    /// <summary>
    /// Raised when a session's engine half arrives or ends, and when a bake starts or finishes: the moments the hold and
    /// the commands it greys must be read again (spec §3.1).
    /// </summary>
    public event Action? SessionStateChanged;

    private bool _committingShown;

    /// <summary>
    /// True while <paramref name="workspace"/> is in Develop but its session cannot take a press: still opening, or baking.
    /// The Layers|Develop switcher and Develop's two buttons grey for it (register row 16).
    /// </summary>
    public bool IsHandingOver(EditorDocument? workspace) =>
        workspace is not null
        && IsDeveloping(workspace)
        && (SessionFor(workspace) is null || (ReferenceEquals(workspace, _shown) && _committingShown));

    /// <summary>
    /// Tells the panel on screen that the canvas is about to show, or has stopped showing, the "before"
    /// picture (spec §3.9). Called by <see cref="DevelopCommandRegistrar"/> on BOTH sides of its own
    /// <see cref="IDocumentDevelopPort.SetCompareAsync"/>, which is what brackets the toggle's await.
    ///
    /// <para>Entering puts a standing hover back first. The preview is a value the session does not hold,
    /// and compare returns to whatever the port last held — so a hover left there is what backslash would
    /// hand back as the person's own picture. Then previews are withheld: while comparing, one would show
    /// NOTHING and still rewrite the session record twice.</para>
    ///
    /// <para><b>Applying is deliberately not suppressed</b>, only previewing:
    /// <see cref="DevelopPresetsViewModel.SuppressPreview"/> gates hover alone, because applying a preset
    /// while comparing is a change to what compare returns to and is exactly what the person asked for.
    /// </para>
    ///
    /// <para>The presets view-model is reached rather than exposed, for ruling R21's reason: one poster.
    /// Nothing outside this type may post a preview, or the next slider nudge would silently revert it.
    /// </para>
    ///
    /// <para>It also holds the split and side-by-side capture (spec §6.5) for as long as the person's own Before is
    /// up: that picture is already the before frame, and the capture would turn it off under them.</para>
    /// </summary>
    public void SetComparing(bool comparing)
    {
        SuppressPresetPreview(comparing);
        _capture?.Hold(comparing);
    }

    /// <summary>The preset half of <see cref="SetComparing"/>, which the capture drives on its own switches.</summary>
    private void SuppressPresetPreview(bool suppress)
    {
        if (_presets is not { } presets)
            return;
        if (suppress)
            presets.HoverLeave();
        presets.SuppressPreview = suppress;
    }

    /// <summary>
    /// Tells the panel on screen that a bake is starting, or has finished without landing. Called by
    /// <see cref="DevelopCommandRegistrar"/> on BOTH sides of the commit, the way
    /// <see cref="SetComparing"/> brackets the compare toggle.
    ///
    /// <para>Entering puts a standing hover preview back first: <c>CommitAsync</c> bakes the LAST POSTED
    /// value, and Edit in Editor is reachable with the pointer at rest on a preset row — the panel's
    /// button is focusable and activates on Enter and Space, and Image ▸ Edit in Editor is reachable from
    /// Alt/F10 menubar focus — neither of which moves the pointer, so neither fires the hover-leave that
    /// would otherwise take the preview back. Without this the hover is what gets baked into the base
    /// layer permanently.</para>
    ///
    /// <para>Then hovering is withheld until the bake is over. The engine session refuses a preview while
    /// it is Committing by THROWING, which the panel reports as a modal error — and a hover that had
    /// posted would also leave the browser believing it was previewing, so the leave that followed would
    /// post a restore into a session the commit had since closed and raise a second one. Withholding at
    /// the hover means neither post is ever made. Nothing else disables the panel during a bake; the
    /// sliders stay live and only the browser is held back here.</para>
    ///
    /// <para>Leaving sets suppression to plain false, and that is right rather than lossy: the port turns
    /// compare OFF on its way into every bake and nothing on a failure path puts it back, so compare
    /// cannot still be holding suppression up by the time this is lifted. After a bake that landed the
    /// panel is already gone and this is a no-op.</para>
    /// </summary>
    public void SetCommitting(bool committing)
    {
        _committingShown = committing;
        if (_presets is { } presets)
        {
            if (committing)
                presets.HoverLeave();
            presets.SuppressPreview = committing;
        }
        // No capture may start under a bake; the registrar has already settled one in flight.
        _capture?.Hold(committing);
        SessionStateChanged?.Invoke();
    }

    /// <summary>
    /// Leaves Develop for a session the caller has just COMMITTED (spec §4.5's Edit in Editor): the
    /// panel goes, the session is disposed, and the view returns to Layers — but the session is not
    /// cancelled, because a cancel restores the parameters it opened with and would undo the very
    /// revision the commit has just written. One call rather than a flag the caller sets before writing
    /// <see cref="EditorDocument.ViewMode"/> itself, so the two halves cannot be done in the wrong
    /// order.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The workspace has already left the Develop view. That is the wrong order rather than a harmless
    /// no-op: leaving ran the ordinary exit, which CANCELLED the session and rolled the commit back, and
    /// a silent return here would leave the caller believing its commit had survived.
    /// </exception>
    public void ExitAfterCommit(EditorDocument workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (workspace.ViewMode != DocumentViewMode.Develop)
            throw new InvalidOperationException(
                $"ExitAfterCommit needs \"{workspace.DisplayTitle}\" to still be in the Develop view; "
                    + "it is in Layers. Commit first, then call this — writing ViewMode yourself runs "
                    + "the cancelling exit and undoes the commit."
            );
        if (_states.TryGetValue(workspace, out var state) && state.Current is { } session)
            session.Committed = true;
        workspace.ViewMode = DocumentViewMode.Layers;
    }

    /// <summary>
    /// Stops following the registry and ends every session it still holds. Idempotent, and deliberately
    /// synchronous: shutdown has no message pump left to drain a posted teardown on, so the sessions are
    /// released the same fire-and-forget way a document close releases them.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_attached)
        {
            ((INotifyCollectionChanged)documents.Workspaces).CollectionChanged -= OnWorkspacesChanged;
            documents.ActiveChanged -= OnActiveChanged;
        }
        foreach (var workspace in _states.Keys.ToArray())
            Forget(workspace);
        DetachPanel();
        _shown = null;
    }

    /// <summary>
    /// Awaits the engine work every tracked workspace has queued. Test-only: the shipped shell drives
    /// this from a message loop and never has to ask whether the queue has drained, but a headless test
    /// has no loop and would otherwise have to poll for the panel to appear.
    /// </summary>
    internal async Task DrainForTest()
    {
        // Bounded rather than "until quiet": work queued BY the work being awaited is expected (an open
        // followed by its teardown), work that never stops is a defect this must not hang on.
        for (int pass = 0; pass < 16; pass++)
        {
            var pending = _states.Values.Select(state => state.Queue).ToArray();
            if (Array.TrueForAll(pending, task => task.IsCompleted))
                return;
            await Task.WhenAll(pending).ConfigureAwait(true);
        }
    }

    private void OnWorkspacesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            // Reset carries no items, so the collection itself is the only account of what went.
            foreach (var workspace in _states.Keys.ToArray())
                if (!documents.Workspaces.Contains(workspace))
                    Forget(workspace);
            foreach (var workspace in documents.Workspaces)
                Track(workspace);
            return;
        }

        foreach (var workspace in e.OldItems?.OfType<EditorDocument>() ?? [])
            Forget(workspace);
        foreach (var workspace in e.NewItems?.OfType<EditorDocument>() ?? [])
            Track(workspace);
    }

    private void Track(EditorDocument workspace)
    {
        if (_states.ContainsKey(workspace))
            return;
        _states[workspace] = new WorkspaceState();
        workspace.PropertyChanged += OnWorkspacePropertyChanged;
        // A workspace can arrive already in the Develop view — a restored session, or anything that
        // sets the mode before registering — and the registry's Add is the first this hears of it.
        if (workspace.ViewMode == DocumentViewMode.Develop)
            Enter(workspace);
    }

    private void Forget(EditorDocument workspace)
    {
        if (!_states.Remove(workspace, out var state))
            return;
        workspace.PropertyChanged -= OnWorkspacePropertyChanged;
        if (ReferenceEquals(_shown, workspace))
        {
            // The column has to be put back here rather than left to the active-document change that
            // follows a close: with the last document gone that change reports null, which is the same
            // "nothing shown" this already is, so it would return on its own reference check and leave
            // the Develop group standing over no document at all.
            DetachPanel();
            _shown = null;
            layout.ApplyViewMode(region, DocumentViewMode.Layers);
        }
        EndSession(state);
        UpdatePending(workspace);
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not EditorDocument workspace)
            return;
        if (e.PropertyName == nameof(EditorDocument.CompareView))
        {
            if (ReferenceEquals(_shown, workspace) && _capture is { } capture)
                capture.Enabled = workspace.CompareView != DevelopCompareView.Single;
            return;
        }
        if (e.PropertyName == nameof(EditorDocument.ClippingOverlay))
        {
            if (ReferenceEquals(_shown, workspace))
            {
                SyncClippingDisplay();
                if (_histogram is { } histogram)
                    histogram.OverlayOn = workspace.ClippingOverlay;
            }
            return;
        }
        if (e.PropertyName != nameof(EditorDocument.ViewMode))
            return;
        if (workspace.ViewMode == DocumentViewMode.Develop)
            Enter(workspace);
        else
            Leave(workspace);
        // IsInSession follows the view mode, and Undo's menu row follows IsInSession (v0.32, D76).
        if (ReferenceEquals(_shown, workspace))
            RestoreAvailabilityChanged?.Invoke();
    }

    private void Enter(EditorDocument workspace)
    {
        if (!_states.TryGetValue(workspace, out var state) || state.Current is not null)
            return;
        var session = new DevelopSession();
        state.Current = session;
        // The column follows the view mode at once, ahead of the session it will hold. The alternative —
        // waiting for the engine — leaves the switcher saying Develop over a Layers column for as long
        // as the write gate is held, which is a lie the person can see.
        if (ReferenceEquals(_shown, workspace))
            layout.ApplyViewMode(region, DocumentViewMode.Develop);
        _ = RunQueuedAsync(state, () => OpenAsync(workspace, state, session));
    }

    private void Leave(EditorDocument workspace)
    {
        if (!_states.TryGetValue(workspace, out var state))
            return;
        // Cleared BEFORE anything is awaited, because this reference is what an open still in flight
        // tests itself against to find out whether it is still wanted.
        var session = state.Current;
        state.Current = null;
        if (ReferenceEquals(_shown, workspace))
        {
            DetachPanel();
            layout.ApplyViewMode(region, DocumentViewMode.Layers);
        }
        if (session is not null)
            EndSession(state, session);
        UpdatePending(workspace);
    }

    private void EndSession(WorkspaceState state)
    {
        var session = state.Current;
        state.Current = null;
        if (session is not null)
            EndSession(state, session);
    }

    private void EndSession(WorkspaceState state, DevelopSession session)
    {
        // Cancelled HERE and not inside the queued teardown: the token exists to reach an open that has
        // not finished, and a teardown queued behind that very open could only cancel it after it had
        // already returned.
        session.Cancellation.Cancel();
        _ = RunQueuedAsync(state, () => CloseSessionAsync(session));
        SessionStateChanged?.Invoke();
    }

    private async Task OpenAsync(EditorDocument workspace, WorkspaceState state, DevelopSession session)
    {
        var choice = DevelopEntryChoice.DevelopOriginal;
        if (workspace.Surface.BaseLayerChangedSinceDevelop && AskBaseLayerChanged is { } ask)
        {
            choice = await ask(workspace, session.Cancellation.Token).ConfigureAwait(true);
            // The person may have left Develop or closed the picture while the question was up.
            if (!ReferenceEquals(state.Current, session))
                return;
            if (choice == DevelopEntryChoice.Cancel)
            {
                // Leave ends the session this entry made, which never reached the engine.
                workspace.ViewMode = DocumentViewMode.Layers;
                return;
            }
        }

        IDocumentDevelopPort port;
        try
        {
            port =
                choice == DevelopEntryChoice.StartFromCurrent
                    ? await workspace.Surface.BeginDevelopFromCurrentAsync(session.Cancellation.Token).ConfigureAwait(true)
                    : await workspace.Surface.BeginDevelopAsync(session.Cancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (session.Cancellation.IsCancellationRequested)
        {
            // Asked for by the exit that cancelled it, which has already put the column back. A shell
            // that reported this would be apologising for doing as it was told. Filtered on OUR token
            // rather than catching every cancellation: one the engine raised for its own reasons is a
            // refusal like any other, and swallowing it silently is exactly what would strand a Develop
            // view with nothing in it.
            return;
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(state.Current, session))
                return; // nobody is waiting for this any more; the refusal is nobody's news
            state.Current = null;
            SessionStateChanged?.Invoke();
            // The view mode goes back FIRST: reportError is a modal dialog in the shipped app, and the
            // person dismissing it must not find the window still claiming a Develop view with no panel
            // in it. Writing the mode runs Leave, which is what restores the column.
            workspace.ViewMode = DocumentViewMode.Layers;
            // The engine's own sentence, not a replacement for it: DevelopSourceUnavailableException
            // says what is wrong with THIS picture, which no message written here could.
            reportError($"Couldn't develop this picture. {ex.Message}");
            return;
        }

        if (!ReferenceEquals(state.Current, session))
        {
            // The view left Develop, or the document closed, while the engine was still opening. An
            // abandoned session holds the document's single interactive slot and keeps compositing
            // through the develop pipeline, so it is ended exactly as a leave would end it.
            await EndPortAsync(port, committed: false).ConfigureAwait(true);
            return;
        }

        if (port.Recaptured)
            (reportNotice ?? reportError)(RecapturedNotice);

        session.Port = port;
        session.OpeningParameters = port.Current;
        session.OpeningCrop = port.Crop;
        if (ReferenceEquals(_shown, workspace))
            ShowPanel(port);
        UpdatePending(workspace);
        SessionStateChanged?.Invoke();
    }

    private static async Task CloseSessionAsync(DevelopSession session)
    {
        var port = session.Port;
        session.Port = null;
        if (port is not null)
            await EndPortAsync(port, session.Committed).ConfigureAwait(true);
        session.Cancellation.Dispose();
    }

    private static async Task EndPortAsync(IDocumentDevelopPort port, bool committed)
    {
        try
        {
            // Cancel discards every uncommitted preview and leaves the document exactly as the session
            // opened it, which is what leaving Develop means. Skipped for a committed session for the
            // opposite reason: there it would undo the commit.
            if (!committed)
                await port.CancelAsync().ConfigureAwait(true);
            // Compare must not outlive the session that owns it, and only the committed path has to be
            // told: the cancel above already put the opening composite back and cleared the flag with
            // it, so asking there would cost a composite nobody sees.
            else
                await port.SetCompareAsync(DevelopCompareMode.Off).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // A rollback against a document that is already closing under it is the failure this sees,
            // and there is nothing for a person to do about it. Swallowed rather than reported so that
            // closing a picture mid-develop cannot become a dialog, and the dispose below still runs.
        }

        try
        {
            await port.DisposeAsync().ConfigureAwait(true);
        }
        catch (Exception)
        {
            // Same reasoning, and this is the last chance the session gets: there is nothing left to
            // fall back to and nothing worth saying.
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> after everything already queued for this document. One document at a
    /// time, in the order its view switches happened: the engine permits a single interactive session
    /// per document, so a re-entry that reached it before the previous session's teardown had finished
    /// would be refused outright.
    /// </summary>
    private async Task RunQueuedAsync(WorkspaceState state, Func<Task> work)
    {
        var previous = state.Queue;
        var completion = new TaskCompletionSource();
        state.Queue = completion.Task;
        try
        {
            await previous.ConfigureAwait(true);
            await work().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // Both bodies queued here handle their own expected failures, so anything reaching this is
            // unexpected — and it arrives on a task nobody awaits, where silence would make a broken
            // Develop view look like a Develop view that simply did nothing.
            reportError($"Develop ran into a problem. {ex.Message}");
        }
        finally
        {
            completion.SetResult();
        }
    }

    private void ShowPanel(IDocumentDevelopPort port)
    {
        DetachPanel();
        // A slider's setter is fire-and-forget on purpose (DevelopPanelViewModel.Post) and never passes
        // through CommandDispatcher's onError, so without this a failed preview reaches nobody -- the
        // same reporter every other unexpected failure in this window uses.
        var shownState = _shown is { } shownWorkspace && _states.TryGetValue(shownWorkspace, out var state) ? state : null;
        var ui = shownState?.PanelUi ?? new DevelopPanelUiState();
        _model = new DevelopPanelViewModel(
            port,
            ex => reportError($"The preview couldn't be updated. {ex.Message}"),
            ui,
            shownState?.Current?.Undo
        );
        _model.PropertyChanged += OnModelPropertyChanged;
        // A first entry's panel picks the default camera profile as it is built; that pick is where the session starts,
        // not an edit made in it.
        if (_shown is { } owner && _states.TryGetValue(owner, out var owned) && owned.Current is { OpeningSettled: false } opened)
        {
            opened.OpeningSettled = true;
            opened.OpeningParameters = _model.Session;
        }
        _cropController = new DevelopCropController(
            _model,
            () => canvas.Workspace?.View ?? new CanvasViewState(1.0, new PointD(0, 0))
        );
        _model.CropModeSettled += OnCropModeSettled;
        if (_model.CropMode)
            OnCropModeSettled(true);
        // Raw or Rendered decides whether a preset's white balance may be applied at all (spec §3.8):
        // a camera reading means the session neutralises through camera-matrix gains with tint zero on
        // the Planckian locus, no reading means a Bradford adaptation with tint zero on the daylight
        // locus, and the same stated temperature and tint do not mean the same picture across the two.
        _presets = new DevelopPresetsViewModel(
            presetStore,
            _model,
            port.CameraReading is not null ? DevelopPresetSourceKind.Raw : DevelopPresetSourceKind.Rendered,
            reportError
        );
        // Compare belongs to the SESSION and survives a tab switch; the panel that suppresses hovering
        // does not, because this method builds a fresh one on the way back. Seeded from the port rather
        // than left at its default, or the first hover after that switch would post a preview the port
        // withholds -- nothing on screen, and the session record rewritten twice for it.
        _presets.SuppressPreview = port.CompareMode == DevelopCompareMode.Before;
        // Added first, so it sits above the panel's own column (spec §6.5). The analysis request lives
        // exactly as long as the histogram does: frame analysis costs the render lane only while someone
        // shows its result (§6.1).
        _histogram = new DevelopHistogramView { Info = InfoFor(port) };
        _histogram.ShowAnalysis(canvas.LatestAnalysis);
        region.DevelopHost.Add(_histogram);
        if (HiddenLayersNotice(_shown?.Surface.Layers.Rows ?? []) is { } notice)
        {
            _hiddenLayersNotice = new Label
            {
                Text = notice,
                Wrap = true,
                FontSizeKind = FontSize.Small,
                TextColor = ThemeColor.Subtle,
            };
            region.DevelopHost.Add(_hiddenLayersNotice);
        }
        canvas.AnalysisUpdated += OnAnalysisUpdated;
        canvas.RequestAnalysis(this, FrameAnalysisRequest.Histogram);
        _clippingMap = false;
        if (_histogram is { } histogram)
        {
            histogram.OverlayOn = _shown?.ClippingOverlay == true;
            histogram.TriangleClicked += ToggleClippingOverlay;
        }
        _view = DevelopPanelView.Attach(
            region.DevelopHost,
            _model,
            _presets,
            layout.IsCollapsed,
            layout.SetCollapsed,
            ShowClippingMap
        );
        var capture = new CompareCapture(
            port.SetCompareAsync,
            () => port.CompareMode,
            SuppressPresetPreview,
            () => canvas.Workspace?.Frames?.RequestFullFrame(),
            canvas.Invalidate,
            ex => reportError($"The before picture couldn't be captured. {ex.Message}"),
            CompareDelayForTest
        );
        _capture = capture;
        canvas.CompareCapture = capture;
        capture.Hold(port.CompareMode == DevelopCompareMode.Before);
        capture.Enabled = _shown?.CompareView is DevelopCompareView.Split or DevelopCompareView.SideBySide;
        // The capture holds Before for a moment of its own; the badge speaks for the person's backslash only.
        canvas.CompareBadge = () => port.CompareMode == DevelopCompareMode.Before && !capture.OwnsCompare ? BeforeCaption : null;
        canvas.SuppressDocumentChrome = true;
        SyncClippingDisplay();
        canvas.InvalidateOverlay();
    }

    private void DetachPanel()
    {
        // FIRST, before anything is disposed. A hover posted a preview the session does NOT hold, and
        // this method is the only thing that runs when the panel goes: the pointer is still resting on
        // the row, so no HoveredIndexChanged will ever arrive to take it back. Left standing, the preview
        // is what the port reports as Current -- which is exactly what ShowPanel rebuilds the panel from
        // on the way back, promoting a picture the person never chose into their edit. Harmless when
        // nothing is previewed: HoverLeave is guarded on that.
        _presets?.HoverLeave();
        _view?.Dispose();
        _view = null;
        // Off without a repaint, as the capture and the badge are cleared: the session's own next frame
        // repaints them together.
        if (_histogram is { } shownHistogram)
            shownHistogram.TriangleClicked -= ToggleClippingOverlay;
        canvas.ClippingDisplay = ClippingDisplayMode.Off;
        _clippingMap = false;
        canvas.AnalysisUpdated -= OnAnalysisUpdated;
        // Removes only the coordinator's own request (C13): the column histogram and the clipping display keep theirs.
        canvas.RequestAnalysis(this, FrameAnalysisRequest.None);
        if (_histogram is { } histogram)
        {
            region.DevelopHost.Remove(histogram);
            _histogram = null;
        }
        if (_hiddenLayersNotice is { } shownNotice)
        {
            region.DevelopHost.Remove(shownNotice);
            _hiddenLayersNotice = null;
        }
        if (_model is { } model)
        {
            model.PropertyChanged -= OnModelPropertyChanged;
            model.CropModeSettled -= OnCropModeSettled;
        }
        ClearCropGesture();
        _cropController = null;
        _viewAtCropModeChange = null;
        _model = null;
        _presets = null;
        // A badge left behind after the panel it belongs to has gone would be the same class of lie in
        // the other direction: the canvas claiming compare is still on for a session nobody can reach.
        //
        // No InvalidateOverlay() here, and that is load-bearing rather than an oversight -- but only
        // TWO of this method's five callers need the reasoning below: Leave and Forget, both of which
        // reach this on their way to ending the session (EndSession -> CloseSessionAsync ->
        // EndPortAsync), whose own cancel-or-compare-off post is itself about to deliver a new frame
        // through CanvasControl.ApplyFrame, whose Invalidate() repaints content and foreground together
        // in one pass. Forcing an earlier repaint here would paint the OLD "before" bitmap under the
        // NOW-cleared badge — the picture still lying, with nothing on screen left saying so — for
        // however long that real frame takes to arrive. Leaving the stale badge-and-picture pair on
        // screen until they can both change together is the correct wait, not a bug.
        //
        // The other three callers are safe for reasons of their own, not this one: ShowPanel's own
        // self-call and SyncActiveWorkspace's own call both settle the badge synchronously in the same
        // pass -- re-set for a re-entered or newly active session before anything repaints, or left
        // clear because the canvas is about to show a different document entirely -- and Dispose is
        // safe because the application is shutting down and nothing will ever repaint again. A fifth
        // (or sixth) caller added later must not assume this wait comes for free.
        //
        // Cleared without a repaint, for the reason the paragraph above gives; disposing puts a capture's own Before
        // back to Off, so a background tab never keeps a session on the before picture.
        canvas.CompareCapture = null;
        _capture?.Dispose();
        _capture = null;
        canvas.CompareBadge = null;
        canvas.SuppressDocumentChrome = false;
    }

    private void OnAnalysisUpdated(object? sender, EventArgs e) => _histogram?.ShowAnalysis(canvas.LatestAnalysis);

    /// <summary>The histogram's info row: the photograph's size after its orientation, and the document's
    /// bit depth (spec §6.5; capture data is out of scope, R10).</summary>
    private string InfoFor(IDocumentDevelopPort port)
    {
        int bits = _shown?.Surface.Depth == ColorDepth.Bpc16 ? 16 : 8;
        return $"{port.OrientedSize.Width} × {port.OrientedSize.Height} px · {bits}-bit";
    }

    /// <summary>
    /// The sliders' Alt map (spec §7.4, Task 71's callback): the map replaces the frame for as long as the press
    /// lasts, over whatever the overlay switch says. Internal so a headless test can stand in for an Alt press.
    /// </summary>
    internal void ShowClippingMap(bool on)
    {
        _clippingMap = on;
        SyncClippingDisplay();
    }

    /// <summary>A triangle's press: the same switch as O, on the document on screen.</summary>
    private void ToggleClippingOverlay()
    {
        if (_shown is { } workspace)
            workspace.ClippingOverlay = !workspace.ClippingOverlay;
    }

    /// <summary>The canvas's clipping display, from the Alt map, the document's switch and the triangles' need for a histogram.</summary>
    private void SyncClippingDisplay()
    {
        // Only an attached panel owns the clipping display; DetachPanel leaves it Off until ShowPanel returns.
        if (_histogram is null)
            return;
        var mode =
            _clippingMap ? ClippingDisplayMode.Map
            : _shown?.ClippingOverlay == true ? ClippingDisplayMode.Overlay
            : ClippingDisplayMode.Stats;
        if (canvas.ClippingDisplay == mode)
            return;
        canvas.ClippingDisplay = mode;
        canvas.Invalidate();
    }

    private void OnActiveChanged(object? sender, EventArgs e) => SyncActiveWorkspace();

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DevelopPanelViewModel.CanRestoreApplied) or nameof(DevelopPanelViewModel.CanRedoApplied))
            RestoreAvailabilityChanged?.Invoke();
        if (e.PropertyName == nameof(DevelopPanelViewModel.Crop))
            canvas.InvalidateOverlay();
        // The view from the first of overlapping changes: a zoom between two of them is the person's too.
        if (e.PropertyName == nameof(DevelopPanelViewModel.CropMode))
            _viewAtCropModeChange ??= canvas.Workspace?.View;
        // The before picture is the identity composite under the pending crop: a crop moves it, a slider does not.
        if (e.PropertyName is nameof(DevelopPanelViewModel.Crop) or nameof(DevelopPanelViewModel.CropMode))
            _capture?.Invalidate();
        else if (
            e.PropertyName
            is not (nameof(DevelopPanelViewModel.CanRestoreApplied) or nameof(DevelopPanelViewModel.CanRedoApplied))
        )
            _capture?.ParametersChanged();
        if (_shown is { } shown)
            UpdatePending(shown);
    }

    private void SyncActiveWorkspace()
    {
        var incoming = documents.Active;
        if (ReferenceEquals(_shown, incoming))
            return;
        DetachPanel();
        _shown = incoming;
        var mode = incoming?.ViewMode ?? DocumentViewMode.Layers;
        layout.ApplyViewMode(region, mode);
        if (incoming is not null && mode == DocumentViewMode.Develop && SessionFor(incoming) is { } port)
            ShowPanel(port);
    }

    /// <summary>Everything one open document carries here: its session, and the order of its engine work.</summary>
    private sealed class WorkspaceState
    {
        public DevelopSession? Current { get; set; }

        public Task Queue { get; set; } = Task.CompletedTask;

        /// <summary>The Develop panel's HSL mode and curve channel for this document. Kept here rather
        /// than on the view-model, which is rebuilt on every tab switch.</summary>
        public DevelopPanelUiState PanelUi { get; } = new();
    }

    /// <summary>
    /// One entry into Develop. Its identity is what an in-flight open compares itself against, so a
    /// second entry is a second instance rather than a mutated first one.
    /// </summary>
    private sealed class DevelopSession
    {
        public CancellationTokenSource Cancellation { get; } = new();

        public IDocumentDevelopPort? Port { get; set; }

        /// <summary>Set by <see cref="ExitAfterCommit"/>: this session must be disposed, never cancelled.</summary>
        public bool Committed { get; set; }

        /// <summary>The parameters the port opened with: what "no pending edits" compares against (spec §3.2).</summary>
        public DevelopParameters? OpeningParameters { get; set; }

        public DevelopCrop? OpeningCrop { get; set; }

        /// <summary>Whether the first panel built over this session has settled the opening record.</summary>
        public bool OpeningSettled { get; set; }

        /// <summary>Develop's undo for this visit (D137); it ends with the session.</summary>
        public DevelopUndoStack Undo { get; } = new();
    }
}
