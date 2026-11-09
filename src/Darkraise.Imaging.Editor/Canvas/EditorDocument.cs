using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;
using Darkraise.Win32UI.Core;

namespace Darkraise.Imaging.Editor.Canvas;

public enum DocumentViewMode : byte
{
    Layers,
    Develop,
}

/// <summary>How the Develop view lays out compare (spec §6.5, R8). Backslash's full-canvas before stays separate.</summary>
public enum DevelopCompareView : byte
{
    [SuppressMessage(
        "Naming",
        "CA1720:Identifier contains type name",
        Justification = "'Single' is the one-pane layout of the Develop view, not System.Single."
    )]
    Single,
    Split,
    SideBySide,
}

/// <summary>
/// One open document's app-side state (doc 12 §Document canvas): its view transform, its frame source,
/// its dirty flag and its lifetime. The registry owns workspaces and workspaces own documents, so
/// disposing a workspace closes its document — view teardown never does (doc 16 seam S2).
/// </summary>
public sealed class EditorDocument : ObservableObject, IAsyncDisposable
{
    private readonly Action<Action> _post;
    private CanvasViewState _view = new(1.0, new PointD(0, 0));
    private IFrameSource? _frames;
    private string _displayTitle;
    private string? _filePath;
    private bool _isActive;
    private bool _isDirty;
    private bool _surfaceDirty;
    private bool _hasPendingDevelopEdits;
    private DocumentViewMode _viewMode = DocumentViewMode.Layers;
    private DevelopCompareView _compareView = DevelopCompareView.Single;
    private bool _clippingOverlay;
    private string? _readOnlyReason;
    private bool _disposed;

    public EditorDocument(
        IDocumentSurface surface,
        string displayTitle,
        string? filePath = null,
        SourceContext? source = null,
        Action<Action>? post = null
    )
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentException.ThrowIfNullOrEmpty(displayTitle);
        Surface = surface;
        _displayTitle = displayTitle;
        _filePath = filePath;
        Source = source;
        _post = post ?? MessageLoop.BeginInvoke;
        _surfaceDirty = surface.IsDirty;
        _isDirty = _surfaceDirty;
        _readOnlyReason = surface.ReadOnlyReason;
        surface.DirtyChanged += OnSurfaceDirtyChanged;
    }

    public IDocumentSurface Surface { get; }

    /// <summary>File name, or "Untitled-N" from DocumentRegistry.NextUntitledTitle.</summary>
    public string DisplayTitle
    {
        get => _displayTitle;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            Set(ref _displayTitle, value);
        }
    }

    public string? FilePath
    {
        get => _filePath;
        set => Set(ref _filePath, value);
    }

    /// <summary>Doc 16 seam S8: stored in v1, consumed by Library mode in v2.</summary>
    public SourceContext? Source { get; }

    /// <summary>
    /// The fingerprint of the file the surface was read from (modder-adoption spec D-MA6), or null.
    /// Independent of <see cref="FilePath"/>, which a host may point at another file, such as the game
    /// file a .dfp sidecar belongs to.
    /// </summary>
    public string? SourceFingerprint => Surface.SourceFingerprint;

    public IFrameSource? Frames => _frames;

    public CanvasViewState View
    {
        get => _view;
        set => SetView(value, automaticFit: false);
    }

    /// <summary>
    /// Assigns a view the canvas derived from its own size — the fit — rather than one somebody picked.
    /// Identical to the <see cref="View"/> setter but for what it leaves <see cref="ViewIsAutoFit"/>
    /// saying.
    /// </summary>
    public void SetFittedView(CanvasViewState view) => SetView(view, automaticFit: true);

    private void SetView(CanvasViewState view, bool automaticFit)
    {
        // Ahead of the notification below, so a PropertyChanged handler that reads either of these
        // already sees the answer for the view it is being told about.
        HasChosenView = true;
        ViewIsAutoFit = automaticFit;
        // Named explicitly because CallerMemberName would otherwise report this helper rather than the
        // property that changed.
        Set(ref _view, view, nameof(View));
    }

    /// <summary>
    /// Whether a view has ever been chosen for this document, as against the 100% placeholder the
    /// constructor starts it at. The shell fits a document to the window the first time it reaches the
    /// canvas and never again — switching back to a tab you left at 400% must return you to 400%, not to
    /// the fit — and this is how the first time is told from every later one. Written by
    /// <see cref="View"/>'s own setter rather than by whoever chooses the view, so it cannot fall out of
    /// step with the thing it describes: a fit, a gesture, a zoom command and a restored session all
    /// count, because every one of them is someone deciding how this document should be looked at.
    /// </summary>
    public bool HasChosenView { get; private set; }

    /// <summary>
    /// Whether the view on screen is one the canvas derived from its own size rather than one anybody
    /// picked. A fit turns it on; a gesture, a zoom command or a restored session writing
    /// <see cref="View"/> turns it off. The canvas refits itself when its width changes and this is its
    /// only use: a picture still sitting where the fit put it should follow the canvas, and one
    /// somebody zoomed or panned should not.
    ///
    /// <para>It starts FALSE, not true. The constructor's 100% placeholder is nobody's choice either,
    /// but it is also not a fit, and refitting it would mean a workspace that has never been displayed
    /// silently changing scale on a resize. Every picture that reaches the screen has been fitted first
    /// (ShellWindowBuilder fits on first display), so nothing real is lost by waiting for that fit.</para>
    ///
    /// <para>Distinct from <see cref="HasChosenView"/> and not derivable from it: that flag answers
    /// whether this document has ever been looked at, and counts a fit as a choice, so it is already
    /// true for every picture on screen.</para>
    /// </summary>
    public bool ViewIsAutoFit { get; private set; }

    public bool IsActive
    {
        get => _isActive;
        private set => Set(ref _isActive, value);
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set => Set(ref _isDirty, value);
    }

    /// <summary>
    /// Set by Develop's coordinator while this document's session holds parameters or a crop other than the ones it opened
    /// with (spec §3.2). It counts toward <see cref="IsDirty"/>, so the tab, the close prompt and the quit prompt see it.
    /// </summary>
    public bool HasPendingDevelopEdits
    {
        get => _hasPendingDevelopEdits;
        set
        {
            if (Set(ref _hasPendingDevelopEdits, value))
                IsDirty = _surfaceDirty || value;
        }
    }

    /// <summary>
    /// Per document, never per shell (spec §1.4): two tabs may sit in different views, and a tab
    /// switch restores each document's own. ModeHost is doc 16's app-global Library|Editor seam and
    /// is deliberately not reused here.
    /// </summary>
    public DocumentViewMode ViewMode
    {
        get => _viewMode;
        set => Set(ref _viewMode, value);
    }

    /// <summary>
    /// The Develop view's compare layout. Per document and not persisted, like <see cref="ViewMode"/>: a tab switch
    /// restores each document's own.
    /// </summary>
    public DevelopCompareView CompareView
    {
        get => _compareView;
        set => Set(ref _compareView, value);
    }

    /// <summary>
    /// The Develop view's clipping overlay (spec §7.4): red over clipped highlights, blue over clipped shadows. Per
    /// document and not persisted, like <see cref="CompareView"/>.
    /// </summary>
    public bool ClippingOverlay
    {
        get => _clippingOverlay;
        set => Set(ref _clippingOverlay, value);
    }

    /// <summary>
    /// Why this document cannot be edited, shown on the status line when a tool is refused, or null when it
    /// can. The one place a host changes it: the setter passes it on to the engine document.
    /// </summary>
    public string? ReadOnlyReason
    {
        get => _readOnlyReason;
        set
        {
            if (_readOnlyReason == value)
                return;
            _readOnlyReason = value;
            Surface.ReadOnlyReason = value;
            Raise();
        }
    }

    /// <summary>
    /// Creates the frame source on first call and re-specs it afterwards. The D1 canvas control calls
    /// this from its layout pass with the control's physical pixel size.
    /// </summary>
    public IFrameSource EnsureFrames(SizeI outputPhysicalPx, MonitorProfileId monitor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var spec = View.ToViewportSpec(outputPhysicalPx, monitor);
        if (_frames is null)
        {
            _frames = Surface.CreateFrameSource(spec);
            // A fresh ViewportView starts unsuspended with a full frame already requested
            // (Viewports/ViewportView.cs:14), so a background tab would render unless suspended now.
            if (!_isActive)
                _frames.Suspend();
        }
        else
        {
            // ViewportView.Update re-sizes the frame pool and requests a full frame itself
            // (Viewports/ViewportView.cs:27-33); a second RequestFullFrame here would duplicate both.
            _frames.Update(spec);
        }
        return _frames;
    }

    public void Activate()
    {
        if (_isActive)
            return;
        IsActive = true;
        if (_frames is { } frames)
        {
            frames.Resume();
            frames.RequestFullFrame(); // doc 01's amended resume contract
        }
    }

    public void Deactivate()
    {
        if (!_isActive)
            return;
        IsActive = false;
        _frames?.Suspend();
    }

    private void OnSurfaceDirtyChanged() =>
        _post(() =>
        {
            _surfaceDirty = Surface.IsDirty;
            IsDirty = _surfaceDirty || _hasPendingDevelopEdits;
        });

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        Surface.DirtyChanged -= OnSurfaceDirtyChanged;
        Deactivate();
        try
        {
            await Surface.CloseAsync().ConfigureAwait(true);
        }
        finally
        {
            // Only now: RenderDirector has no Unregister (Viewports/RenderDirector.cs:41), so the
            // view must outlive every scheduled render, and Document.CloseAsync disposes the
            // director (Documents/Document.cs:703). The finally matters: the registry removes the
            // workspace before disposing it, so a faulted close would otherwise leak the view.
            (_frames as IDisposable)?.Dispose();
            _frames = null;
        }
    }
}
