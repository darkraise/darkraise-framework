using System.Collections.Immutable;
using System.ComponentModel;
using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Viewports;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Canvas;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The document canvas (doc 12 §Document canvas, FR-UI-01): it asks the engine for a viewport the size
/// of its own surface, uploads each frame's dirty rows into an FX-01 retained bitmap, and paints that
/// bitmap over a screen-fixed checkerboard. It owns no rendering policy — the view transform lives in
/// <see cref="CanvasViewState"/>, the frame coalescing in <see cref="ViewportFramePump"/>.
/// </summary>
public sealed partial class CanvasControl : Control, IFrameTickable
{
    /// <summary>Above this the blit switches to nearest-neighbor so magnified pixels stay crisp.</summary>
    private const double CrispAboveScale = 4.0;

    /// <summary>Above 800 % a document pixel is big enough for a grid between pixels to help rather than clutter (spec §7.1).</summary>
    private const double PixelGridAboveScale = 8.0;

    /// <summary>
    /// The pixel grid's ink: a dark line with a light one beside it, so whatever tone the pixel under them is, one of
    /// the two contrasts with it and the grid shows over any picture without a hue of its own. A single mid-grey line
    /// vanishes over a mid-grey pixel.
    /// </summary>
    private static readonly Color PixelGridDarkInk = new(0x00, 0x00, 0x00, 0x66);

    private static readonly Color PixelGridLightInk = new(0xFF, 0xFF, 0xFF, 0x66);

    private static readonly ViewSettings DefaultViewOptions = new();

    /// <summary>
    /// Grid ink, alpha-blended so the picture reads through it. A grid is a measure laid over the work,
    /// not a layer of the work — an opaque one would change what a person thinks they are looking at.
    /// Cell edges are stronger than their subdivisions so cells can be counted at a glance.
    /// </summary>
    private static readonly Color GridMajorInk = new(0xB4, 0xB4, 0xB4, 0x80);

    private static readonly Color GridMinorInk = new(0xB4, 0xB4, 0xB4, 0x40);

    private readonly Action<Action>? _post;
    private readonly CanvasInputReducer _input = new();
    private readonly AntsModel _ants = new();
    private EditorDocument? _workspace;
    private ViewportFramePump? _pump;
    private Action<Action>? _analyseOnForTest;
    private CompareCapture? _compareCapture;
    private RetainedBitmap? _beforeBitmap;
    private int _beforeRevision = -1;
    private ClippingDisplayMode _clippingDisplay;
    private RetainedBitmap? _clipBitmap;
    private byte[] _clipPixels = [];

    /// <summary>The clipping display's owner key in <see cref="RequestAnalysis"/>, distinct from every panel's.</summary>
    private readonly object _clippingOwner = new();

    private FrameAnalysisResult? _clipSource;
    private ClippingDisplayMode _clipSourceMode;
    private SizeI _specViewport;
    private bool _dividerDragging;
    private bool _dividerHover;
    private readonly Dictionary<object, FrameAnalysisRequest> _analysisRequests = new(ReferenceEqualityComparer.Instance);
    private FrameAnalysisRequest _analysis;
    private RetainedBitmap? _bitmap;
    private bool _bitmapFilled;
    private bool _keepPresentedFrameCopy;

    /// <summary>
    /// The last shown frame's pixels under <see cref="KeepPresentedFrameCopy"/>, tightly packed at their own size,
    /// which is <see cref="_framePx"/> as it was when the frame landed.
    /// </summary>
    private (byte[] Pixels, SizeI Size)? _presentedCopy;

    // What a context without retained bitmaps draws in their place under KeepPresentedFrameCopy: the clipping overlay
    // or map for the latest analysis and display mode, and the compare capture's before frame for one revision.
    private (byte[] Pixels, SizeI Size)? _clipImage;
    private ClippingDisplayMode _clipImageMode;
    private (byte[] Pixels, CompareCapture Source, int Revision)? _beforeImage;

    /// <summary>
    /// The engine's frame size under the current spec, and so the blit's source rectangle. It is smaller
    /// than the bitmap above 100%, where the engine renders only the visible document pixels rather than
    /// the whole surface. <see cref="RespecViewport"/> is the only thing that refreshes it, so every
    /// assignment to <see cref="EditorDocument.View"/> has to be followed by one — a zoom path that
    /// changes the scale without re-speccing blits a stale source region.
    /// </summary>
    private SizeI _framePx;

    /// <summary>
    /// The view handed to the most recent <see cref="ViewportSpec"/>, and therefore the view the NEXT
    /// frame will have been rendered under. Promoted to <see cref="_renderedView"/> only when a frame
    /// actually lands, so a frame produced for a superseded spec is never offset against a view it was
    /// not rendered for.
    /// </summary>
    private CanvasViewState? _specView;

    /// <summary>
    /// The view the bitmap's CURRENT contents were rendered under — or, before any bitmap exists, the
    /// view the next arriving pixels will carry (see <see cref="ApplyFrame"/>'s null-bitmap branch). Null
    /// before any frame has landed at all.
    /// </summary>
    private CanvasViewState? _renderedView;

    public CanvasControl(Action<Action>? post = null)
    {
        _post = post;
        // Needed for Tab traversal and initial focus, both of which FocusManager derives from this flag
        // (GetFocusableControls skips a non-Focusable control entirely). It does NOT gate how the canvas
        // actually receives focus at runtime: InputRouter.SetFocus never consults it, and TakeFocus below
        // calls Window.SetFocus directly, bypassing (and suppressing) the framework's own click-to-focus
        // arming, which excludes middle-click anyway.
        Focusable = true;
    }

    /// <summary>VK_SPACE. The temporary-pan latch closes on this key's release.</summary>
    public const int SpaceKeyCode = 0x20;

    /// <summary>VK_TAB.</summary>
    public const int TabKeyCode = 0x09;

    /// <summary>
    /// What a plain Tab does while the canvas has keyboard focus (spec §5.3): the workspace hides and restores the
    /// panels with it. Null leaves Tab moving focus, as it does everywhere else. Shift+Tab always moves focus, so the
    /// canvas can be left from the keyboard.
    /// </summary>
    public Action? TogglePanels { get; set; }

    // Windows repeats WM_KEYDOWN while a key is held, so a held Tab would toggle on every repeat. One toggle per
    // press: released by Tab's key-up, or by focus leaving, since the key-up then goes to whatever took focus.
    private bool _tabHeld;

    // The router hands Tab to the focused control only while this is true (InputRouter.HandleTabKey). A tool taking
    // typed text keeps Tab out of it, as it keeps every other key that text needs.
    protected override bool WantsTabKey => TogglePanels is not null && Driver is not { ConsumesTypedCharacters: true };

    // False whatever WantsTabKey says, so Shift+Tab goes to traversal and leaves the canvas.
    protected override bool WantsShiftTabKey => false;

    internal bool WantsTabKeyForTest => WantsTabKey;

    internal bool WantsShiftTabKeyForTest => WantsShiftTabKey;

    /// <summary>
    /// The canvas input state machine. Exposed because the Space latch opens from the global
    /// TemporaryPan command (key-down is previewed at the window, before focus routing) and closes here
    /// on key-up, so the two halves have to reach the same object.
    /// </summary>
    public CanvasInputReducer Input => _input;

    /// <summary>
    /// The tool that receives pointer events the view itself did not consume. May be null, in which
    /// case the canvas still pans and zooms exactly as it would with a tool attached.
    /// </summary>
    public IToolController? ActiveTool
    {
        get => _activeTool;
        set
        {
            _activeTool = value;
            HintInputsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private IToolController? _activeTool;

    /// <summary>
    /// A modal gesture that takes pointer events, key presses and the overlay AHEAD of
    /// <see cref="ActiveTool"/> while it is set — Free Transform is the only one in v0.6. Null the rest
    /// of the time, which is when the active tool sees everything as before.
    ///
    /// <para>
    /// It exists because Ctrl+T must override whatever tool is selected rather than replace it: the
    /// rail's highlight does not move, and the tool comes back the moment the transform commits or is
    /// cancelled.
    /// </para>
    /// </summary>
    public IToolController? ActiveGesture
    {
        get => _activeGesture;
        set
        {
            _activeGesture = value;
            HintInputsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private IToolController? _activeGesture;

    /// <summary>
    /// Asked before a press reaches the driving tool; true refuses the whole gesture, so the tool sees none
    /// of its down, moves or up. The shell uses it for Quick Mask, where only the painting and viewing tools
    /// work (v0.34 D96), and reports the reason itself.
    /// </summary>
    public Func<ToolId, bool>? RefusePointerDown { get; set; }

    private bool _pressRefused;

    /// <summary>Whichever of <see cref="ActiveGesture"/> and <see cref="ActiveTool"/> is driving input.</summary>
    private IToolController? Driver => ActiveGesture ?? ActiveTool;

    /// <summary>
    /// The guide layer (FR-UI-09). Guides lie OVER the picture rather than in the bands, so the canvas
    /// paints them and the canvas grabs them — the rulers only pull new ones out. Null means a canvas
    /// with no guide layer at all, which is every test that predates one.
    /// </summary>
    public GuideOverlay? Guides { get; set; }

    /// <summary>
    /// The grid (FR-UI-09), resolved per paint from the view settings rather than pushed on change —
    /// the same pull the rulers use, and for the same reason: a pushed copy is one more thing that can
    /// be stale when the paint arrives. Null means no grid at all.
    /// </summary>
    public Func<CanvasGrid>? Grid { get; set; }

    /// <summary>
    /// The develop compare badge: the caption to show while the canvas is displaying something other
    /// than the person's edit, or null while it is showing the edit. Read per paint rather than
    /// cached, so it cannot latch on after compare goes back off.
    /// </summary>
    public Func<string?>? CompareBadge { get; set; }

    /// <summary>
    /// The Develop session's before-frame capture while a session is on screen, else null (spec §6.5). Set and
    /// cleared by <see cref="DevelopSessionCoordinator"/> beside <see cref="CompareBadge"/>. Every frame passes
    /// through it before it is presented, and every re-spec tells it the after side moved.
    ///
    /// <para>Attaching one repaints. Clearing one repaints nothing of its own: the coordinator clears it on its way to
    /// ending a session, where an early repaint would show a stale picture under chrome that has already gone (see its
    /// <c>DetachPanel</c>). Only a side-by-side layout, which took the engine viewport back from the right pane, re-specs
    /// and so repaints.</para>
    /// </summary>
    internal CompareCapture? CompareCapture
    {
        get => _compareCapture;
        set
        {
            if (ReferenceEquals(_compareCapture, value))
                return;
            _compareCapture = value;
            // A new capture counts its revisions from one again, so the old one's upload would pass for the new frame.
            // Released rather than only marked stale, so a capture cleared at a session's end leaves no GPU bitmap
            // behind (editor spec §6.5: compare costs nothing otherwise).
            ReleaseBeforeBitmap();
            OnCompareLayoutChanged(repaint: value is not null);
        }
    }

    /// <summary>The split's divider as a fraction of the viewport width (spec §6.5). Per canvas, not persisted.</summary>
    internal double CompareDivider { get; private set; } = 0.5;

    /// <summary>The compare layout in force: the document's own while a Develop session is on screen, else Single.</summary>
    private DevelopCompareView ActiveCompareView =>
        _compareCapture is not null && _workspace is { } workspace ? workspace.CompareView : DevelopCompareView.Single;

    private CompareLayout CompareGeometry => CompareLayout.For(ControlPhysicalSize, ActiveCompareView, CompareDivider);

    private SizeI ControlPhysicalSize
    {
        get
        {
            var scale = DpiScale;
            return new SizeI((int)MathF.Round(Width * scale), (int)MathF.Round(Height * scale));
        }
    }

    private int Dip(int physical) => (int)MathF.Round(physical / DpiScale);

    /// <summary>The side-by-side pane the current press landed in; a drag keeps its pane across the gutter.</summary>
    private bool? _pressInRightPane;

    /// <summary>
    /// A control-local x as the viewport sees it. Only side by side moves anything: the right pane is the viewport,
    /// and the left pane shows the same document region, so a press there lands on the same document point.
    /// A press latches its pane, and the moves and release of that drag keep it.
    /// </summary>
    private int ToViewportX(int x, bool press = false)
    {
        var geometry = CompareGeometry;
        if (geometry.View != DevelopCompareView.SideBySide)
            return x;
        int offset = Dip(geometry.ViewportOffset);
        if (press)
            _pressInRightPane = x >= offset;
        if (_pressInRightPane ?? x >= offset)
            return x - offset;
        // The gutter shows no picture: a point on it is the before pane's last visible column, never one past the
        // viewport (at an even width the gutter covers that pane's last column, so the point lands one left of it).
        int gutter = Dip(geometry.Divider);
        return x >= gutter && x < offset ? gutter - 1 : x;
    }

    private Rectangle ViewportArea(Rectangle contentArea, CompareLayout geometry)
    {
        if (geometry.View != DevelopCompareView.SideBySide)
            return contentArea;
        int offset = Dip(geometry.ViewportOffset);
        return new Rectangle(contentArea.X + offset, contentArea.Y, contentArea.Width - offset, contentArea.Height);
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorDocument.CompareView))
            OnCompareLayoutChanged(repaint: true);
    }

    /// <summary>
    /// Side by side changes the engine viewport, so it is re-specced, or refitted for a picture still sitting where a
    /// fit put it, exactly as a resize would be. Single and Split share the whole canvas and only repaint.
    /// </summary>
    private void OnCompareLayoutChanged(bool repaint)
    {
        // No pointer moves when the layout changes under it, so a divider that has gone would keep its resize cursor.
        if (_dividerHover && CompareGeometry.View != DevelopCompareView.Split)
        {
            _dividerHover = false;
            RefreshCursor();
        }
        if (_workspace is not { } workspace)
            return;
        if (PhysicalSize != _specViewport)
        {
            try
            {
                if (workspace.ViewIsAutoFit)
                {
                    FitToWindow();
                }
                else
                {
                    RespecViewport();
                    Invalidate();
                }
            }
            catch (ObjectDisposedException)
            {
                // The session clears the capture as its document closes; no engine is left to re-spec, and the
                // canvas is about to show another document. RespecViewport recorded the new size in _specViewport
                // before the engine refused, so this layout is not retried; the repoint that follows re-specs from
                // scratch, since Release clears _specViewport.
            }
            return;
        }
        if (repaint)
            Invalidate();
    }

    private bool TryBeginDividerDrag(MouseButton button, int x)
    {
        if (button != MouseButton.Left || ActiveGesture is not null || _input.SpaceHeld || _input.IsPanning)
            return false;
        if (!CompareGeometry.NearDivider(x * DpiScale))
            return false;
        _dividerDragging = true;
        CaptureMouse();
        RefreshCursor();
        return true;
    }

    /// <summary>
    /// The before frame, uploaded from the capture's CPU copy into a second retained bitmap. Created here because a
    /// retained bitmap can only be made inside a paint; re-uploaded on a new capture or after device loss.
    /// </summary>
    private RetainedBitmap? EnsureBeforeBitmap(IDrawingContext ctx, CompareCapture capture)
    {
        var size = capture.FrameSize;
        if (_beforeBitmap is { } owned && !ctx.CanDrawRetainedBitmap(owned))
            return null;
        if (_beforeBitmap is null || _beforeBitmap.Width != size.Width || _beforeBitmap.Height != size.Height)
        {
            ReleaseBeforeBitmap();
            RetainedBitmap fresh;
            try
            {
                fresh = ctx.CreateRetainedBitmap(size.Width, size.Height);
            }
            catch (Exception ex)
                when (ex is NotSupportedException or ArgumentOutOfRangeException or COMException or OutOfMemoryException)
            {
                return null;
            }
            fresh.ContentLost += OnBeforeBitmapContentLost;
            _beforeBitmap = fresh;
        }
        if (_beforeRevision != capture.Revision)
        {
            try
            {
                _beforeBitmap.CopyFromMemory(capture.Pixels, capture.Stride, 0, 0, size.Width, size.Height);
            }
            catch (DrawingBackendException)
            {
                return null;
            }
            _beforeRevision = capture.Revision;
        }
        return _beforeBitmap;
    }

    private void OnBeforeBitmapContentLost()
    {
        _beforeRevision = -1;
        Invalidate();
    }

    private void ReleaseBeforeBitmap()
    {
        if (_beforeBitmap is not { } bitmap)
            return;
        bitmap.ContentLost -= OnBeforeBitmapContentLost;
        bitmap.Dispose();
        _beforeBitmap = null;
        _beforeRevision = -1;
    }

    /// <summary>
    /// The cached before frame into <paramref name="frameArea"/>, clipped to <paramref name="clipArea"/>, offset by
    /// any pan since it was captured, and dimmed while it is stale.
    /// </summary>
    private void PaintBefore(IDrawingContext ctx, Rectangle frameArea, Rectangle clipArea)
    {
        if (_workspace is not { } workspace || _compareCapture is not { HasFrame: true, Enabled: true } capture)
            return;
        var bitmap = EnsureBeforeBitmap(ctx, capture);
        // A context that cannot hold the before bitmap (an offscreen capture) draws the capture's pixels instead.
        var image = bitmap is null && _keepPresentedFrameCopy ? BeforeImage(capture) : null;
        if (bitmap is null && image is null)
            return;
        var offset = capture.View is { } captured
            ? workspace.View.TranslationFrom(captured) ?? new PointD(0, 0)
            : new PointD(0, 0);
        float x = frameArea.X + (float)(offset.X / DpiScale);
        float y = frameArea.Y + (float)(offset.Y / DpiScale);
        var interpolation =
            workspace.View.Scale > CrispAboveScale ? BitmapInterpolation.NearestNeighbor : BitmapInterpolation.Linear;
        var clip = ctx.SaveState();
        ctx.SetClip(clipArea.X, clipArea.Y, clipArea.Width, clipArea.Height);
        if (bitmap is not null)
            ctx.DrawRetainedBitmap(
                bitmap,
                x,
                y,
                frameArea.Width,
                frameArea.Height,
                0,
                0,
                capture.FrameSize.Width,
                capture.FrameSize.Height,
                interpolation
            );
        else
            ctx.DrawImageData(
                image!,
                capture.FrameSize.Width,
                capture.FrameSize.Height,
                x,
                y,
                frameArea.Width,
                frameArea.Height,
                interpolation
            );
        if (!capture.IsCurrent)
            ctx.FillRectangle(clipArea.X, clipArea.Y, clipArea.Width, clipArea.Height, ComparePainter.StaleDim);
        ctx.RestoreState(clip);
    }

    // The capture's before frame, tightly packed. A new array per capture revision: DrawImageData may cache its upload
    // against the array reference.
    private byte[]? BeforeImage(CompareCapture capture)
    {
        if (_beforeImage is { } kept && ReferenceEquals(kept.Source, capture) && kept.Revision == capture.Revision)
            return kept.Pixels;
        var size = capture.FrameSize;
        int rowBytes = size.Width * 4;
        var source = capture.Pixels;
        if (capture.Stride < rowBytes || source.Length < ((long)capture.Stride * (size.Height - 1)) + rowBytes)
            return null;
        var pixels = new byte[rowBytes * size.Height];
        for (int row = 0; row < size.Height; row++)
            source.Slice(row * capture.Stride, rowBytes).CopyTo(pixels.AsSpan(row * rowBytes, rowBytes));
        _beforeImage = (pixels, capture, capture.Revision);
        return pixels;
    }

    /// <summary>
    /// What the canvas shows of clipping (spec §7.4), set by DevelopSessionCoordinator while a Develop session is on
    /// screen and Off otherwise. It also decides what the frame pump analyses (<see cref="ClippingAnalysis"/>).
    ///
    /// <para>Assigning it repaints nothing, like <see cref="CompareCapture"/>: the coordinator repaints when the
    /// display changes on screen, and clears it on its way out of a session, where an early repaint is forbidden
    /// (DevelopSessionCoordinator.DetachPanel).</para>
    /// </summary>
    internal ClippingDisplayMode ClippingDisplay
    {
        get => _clippingDisplay;
        set
        {
            if (_clippingDisplay == value)
                return;
            _clippingDisplay = value;
            // Its own owner (C13): Off removes the request, and the histogram panels' requests are never touched. A
            // newly gained mask asks for a full frame inside RequestAnalysis, so no stale flags are drawn.
            RequestAnalysis(_clippingOwner, ClippingAnalysis);
        }
    }

    /// <summary>
    /// The analysis the clipping display needs: the histogram for the triangles, the clip mask for the overlay and the
    /// map, and preview frames too for the map, so it follows an Alt drag rather than waiting for each refine.
    /// </summary>
    internal FrameAnalysisRequest ClippingAnalysis =>
        _clippingDisplay switch
        {
            ClippingDisplayMode.Stats => FrameAnalysisRequest.Histogram,
            ClippingDisplayMode.Overlay => FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask,
            ClippingDisplayMode.Map => FrameAnalysisRequest.Histogram
                | FrameAnalysisRequest.ClipMask
                | FrameAnalysisRequest.IncludePreviewFrames,
            _ => FrameAnalysisRequest.None,
        };

    /// <summary>
    /// The frame blit, with clipping: the map takes the frame's place, the overlay is drawn over it with the same
    /// geometry, so both stay on the pixels they were computed from through a stale-but-instant pan.
    /// </summary>
    private void DrawFrameWithClipping(
        IDrawingContext ctx,
        RetainedBitmap frame,
        float x,
        float y,
        float width,
        float height,
        SizeI source,
        BitmapInterpolation interpolation
    )
    {
        var clipping = _clippingDisplay is ClippingDisplayMode.Overlay or ClippingDisplayMode.Map
            ? EnsureClippingBitmap(ctx)
            : null;
        if (clipping is { } map && _clippingDisplay == ClippingDisplayMode.Map)
        {
            ctx.DrawRetainedBitmap(map.Bitmap, x, y, width, height, 0, 0, map.Size.Width, map.Size.Height, interpolation);
            return;
        }
        ctx.DrawRetainedBitmap(frame, x, y, width, height, 0, 0, source.Width, source.Height, interpolation);
        if (clipping is { } overlay)
            ctx.DrawRetainedBitmap(
                overlay.Bitmap,
                x,
                y,
                width,
                height,
                0,
                0,
                overlay.Size.Width,
                overlay.Size.Height,
                BitmapInterpolation.NearestNeighbor
            );
    }

    /// <summary>
    /// The overlay or map built from <see cref="LatestAnalysis"/>'s clip flags, on the UI thread, once per analysis
    /// and display mode. Null when the latest analysis carries no flags (the mask was not yet asked for) or the
    /// context cannot hold a bitmap.
    /// </summary>
    private (RetainedBitmap Bitmap, SizeI Size)? EnsureClippingBitmap(IDrawingContext ctx)
    {
        if (LatestAnalysis is not { ClipFlags: { } flags } analysis || analysis.Width <= 0 || analysis.Height <= 0)
            return null;
        int count = analysis.Width * analysis.Height;
        if (flags.Length < count)
            return null;
        var size = new SizeI(analysis.Width, analysis.Height);
        if (_clipBitmap is { } owned && !ctx.CanDrawRetainedBitmap(owned))
            return null;
        if (_clipBitmap is null || _clipBitmap.Width != size.Width || _clipBitmap.Height != size.Height)
        {
            ReleaseClippingBitmap();
            RetainedBitmap fresh;
            try
            {
                fresh = ctx.CreateRetainedBitmap(size.Width, size.Height);
            }
            catch (Exception ex)
                when (ex is NotSupportedException or ArgumentOutOfRangeException or COMException or OutOfMemoryException)
            {
                return null;
            }
            fresh.ContentLost += OnClippingBitmapContentLost;
            _clipBitmap = fresh;
        }
        if (!ReferenceEquals(_clipSource, analysis) || _clipSourceMode != _clippingDisplay)
        {
            int length = count * 4;
            if (_clipPixels.Length != length)
                _clipPixels = new byte[length];
            if (_clippingDisplay == ClippingDisplayMode.Map)
                ClippingPixels.Map(flags.AsSpan(0, count), _clipPixels);
            else
                ClippingPixels.Overlay(flags.AsSpan(0, count), _clipPixels);
            try
            {
                _clipBitmap.CopyFromMemory(_clipPixels, size.Width * 4, 0, 0, size.Width, size.Height);
            }
            catch (DrawingBackendException)
            {
                return null;
            }
            _clipSource = analysis;
            _clipSourceMode = _clippingDisplay;
        }
        return (_clipBitmap, size);
    }

    internal FrameAnalysisResult? ClipSourceForTest
    {
        get => _clipSource;
        set => _clipSource = value;
    }

    /// <summary>
    /// Runs the frame pump's analyses on the caller's schedule instead of the pump's worker thread, so a test sees each
    /// result in order on its own thread; null, the default, is the worker.
    /// </summary>
    internal Action<Action>? AnalyseOnForTest
    {
        get => _analyseOnForTest;
        set
        {
            _analyseOnForTest = value;
            if (_pump is { } pump)
                pump.AnalyseOnForTest = value;
        }
    }

    private void OnClippingBitmapContentLost()
    {
        _clipSource = null;
        Invalidate();
    }

    private void ReleaseClippingBitmap()
    {
        if (_clipBitmap is not { } bitmap)
            return;
        bitmap.ContentLost -= OnClippingBitmapContentLost;
        bitmap.Dispose();
        _clipBitmap = null;
        _clipSource = null;
    }

    /// <summary>
    /// The view settings the canvas paints from — surround, checker size, pixel grid (spec §7.1) — read per paint, like
    /// <see cref="Grid"/>. Null paints the defaults.
    /// </summary>
    public Func<ViewSettings>? ViewOptions { get; set; }

    /// <summary>
    /// What a right-click on the surround — the canvas outside the document — does (spec §7.1); the workspace opens the
    /// surround menu with it. Null lets the right button through to the tool, as before.
    /// </summary>
    public Action? SurroundMenu { get; set; }

    /// <summary>A right press landed on the surround; the menu opens on its release.</summary>
    private bool _surroundMenuArmed;

    /// <summary>Whether a control-local point is on the surround: a document is shown and the point is outside it.</summary>
    internal bool IsOnSurround(int x, int y)
    {
        if (_workspace is null)
            return false;
        if (DocumentRect(new Rectangle(0, 0, Width, Height)) is not { } document)
            return true; // the document is panned wholly out of view
        return x < document.X || x >= document.X + document.Width || y < document.Y || y >= document.Y + document.Height;
    }

    /// <summary>
    /// D120: hides the selection outline and the guides, and stops a guide drag from starting, for as
    /// long as a Develop session is on screen. Both are drawn in canvas coordinates, and a pending crop
    /// moves the canvas away from them; Develop edits neither.
    /// </summary>
    public bool SuppressDocumentChrome { get; set; }

    private const FrameAnalysisRequest MeasuredParts = FrameAnalysisRequest.Histogram | FrameAnalysisRequest.ClipMask;

    /// <summary>
    /// What the frame pump measures on each presented frame (spec §6.1): the union of every owner's
    /// <see cref="RequestAnalysis"/>.
    /// </summary>
    public FrameAnalysisRequest Analysis => _analysis;

    /// <summary>
    /// Records what <paramref name="owner"/> wants measured, replacing its earlier request; <see cref="FrameAnalysisRequest.None"/>
    /// removes the owner. Owners never touch each other's bits, so two panels that both want a histogram keep it until
    /// both withdraw. Gaining a measure in the union asks for a full frame, so the first result does not wait for the
    /// next edit; a union with no measure clears <see cref="LatestAnalysis"/>.
    /// </summary>
    public void RequestAnalysis(object owner, FrameAnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (request == FrameAnalysisRequest.None)
            _analysisRequests.Remove(owner);
        else
            _analysisRequests[owner] = request;

        var union = FrameAnalysisRequest.None;
        foreach (var each in _analysisRequests.Values)
            union |= each;
        if (_analysis == union)
            return;
        bool gained = (union & ~_analysis & MeasuredParts) != 0;
        _analysis = union;
        if (_pump is { } pump)
            pump.Analysis = union;
        if ((union & MeasuredParts) == 0)
            ClearAnalysis();
        if (gained)
            _workspace?.Frames?.RequestFullFrame();
    }

    /// <summary>
    /// The measurement of the newest presented frame that had one, or null. The pump reuses the object once a newer
    /// result replaces it, so a reader copies what it keeps past the next <see cref="AnalysisUpdated"/>.
    /// </summary>
    public FrameAnalysisResult? LatestAnalysis { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="LatestAnalysis"/> changes.</summary>
    public event EventHandler? AnalysisUpdated;

    // UI thread, via the pump: the measurement of a frame ApplyFrame reported as shown.
    private void PublishAnalysis(FrameAnalysisResult analysis)
    {
        if ((_analysis & MeasuredParts) == 0)
        {
            // Measured on the analysis worker before the request was dropped; nobody wants it now.
            _pump?.Recycle(analysis);
            return;
        }
        var replaced = LatestAnalysis;
        LatestAnalysis = analysis;
        _clipSource = null;
        _clipImage = null;
        if (replaced is not null && !ReferenceEquals(replaced, analysis))
            _pump?.Recycle(replaced);
        AnalysisUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void ClearAnalysis()
    {
        if (LatestAnalysis is not { } stale)
            return;
        LatestAnalysis = null;
        _pump?.Recycle(stale);
        AnalysisUpdated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// True while a guide is being dragged on the canvas. The gesture is taken AHEAD of the reducer
    /// rather than routed through it: grabbing a guide is not tool use and not a pan, and the reducer
    /// never sees the press, so nothing of its state has to be unwound afterwards.
    /// </summary>
    private bool _guideDragging;

    /// <summary>The right button over a painting tool (spec §7.7), taken ahead of the tool and the reducer.</summary>
    private readonly BrushRightGesture _brushRight = new();

    private bool _brushRightSwallowRelease;

    /// <summary>
    /// A right click over a painting tool that stayed a click: the options to edit and the release point in
    /// control-local DIPs, where the shell anchors the brush picker.
    /// </summary>
    internal event Action<BrushOptionsViewModel, PointD>? BrushPickerRequested;

    /// <summary>
    /// The pointer in viewport-local DIPs, or null once it has left. The readout plate sits beside it, so it
    /// is tracked here rather than asked of a tool: a tool knows document points, not where the cursor is.
    /// </summary>
    private PointD? _pointer;

    /// <summary>
    /// FR-SEL-06's hide-extras toggle, driven by Ctrl+H. Suppresses the marching-ants DRAWING only —
    /// the selection itself is document state this control never touches, which is what makes "Ctrl+H
    /// hides them while the selection stays active" true rather than merely intended.
    /// </summary>
    public bool ExtrasVisible
    {
        get => _extrasVisible;
        set
        {
            if (_extrasVisible == value)
                return;
            _extrasVisible = value;
            Invalidate();
        }
    }

    private bool _extrasVisible = true;

    /// <summary>The marching-ants geometry cache. Exposed for tests; the shell has no reason to touch it.</summary>
    internal AntsModel Ants => _ants;

    /// <summary>
    /// Repaint requests made for tool-overlay changes. <see cref="Control.Invalidate"/> itself is
    /// fire-and-forget Win32 with nothing observable until a live window paints, so tests assert
    /// against this count instead.
    /// </summary>
    internal int OverlayRepaintCount { get; private set; }

    /// <summary>
    /// Internal rather than private because the shell also calls it on a tool switch — a path none of
    /// this control's own dispatch sites can see, since the rail chord is consumed at the window
    /// before focus routing.
    /// </summary>
    internal void InvalidateOverlay()
    {
        OverlayRepaintCount++;
        // Every path that can change whether a tool wants the continuous tick already comes through
        // here: the gesture-boundary guard in Apply, HandleKeyDown's overlay flip, and the shell's
        // own unconditional call on a tool change. Refreshing here rather than at each of them is
        // what keeps the type tool from being the one tool whose caret stops blinking on some path
        // nobody remembered.
        RefreshFrameTicks();
        Invalidate();
    }

    /// <summary>
    /// Drop every input latch — the pan anchor, the Space latch and the wheel residue. Called when the
    /// active document changes underneath this control: a drop activates each document it opens, which
    /// can happen mid-gesture, and a keyboard tab switch changes the document without moving the
    /// pointer. Without this the anchor and latch carry onto the incoming document and it pans on the
    /// next hover move.
    ///
    /// <para>The mouse capture is deliberately NOT released. The button is still down, and holding the
    /// capture is what brings the mouse-up back to this control, where <see cref="Apply"/>'s EndCapture
    /// releases it. Releasing here would send that mouse-up somewhere else and leave the capture held.
    /// This is the difference from <see cref="HandleLostFocus"/>, where the capture is already gone.</para>
    /// </summary>
    public void ResetInput()
    {
        _input.Reset();
        // The guide drag is latched here rather than in the reducer, so it has to be dropped here too:
        // a half-finished drag carried onto the incoming document would commit a guide into it on the
        // next mouse-up, at a position measured against a view that document never had.
        _guideDragging = false;
        _brushRightSwallowRelease = false;
        if (_brushRight.Cancel())
            InvalidateOverlay();
        _dividerDragging = false;
        _pressInRightPane = null;
        Guides?.Cancel();
        RefreshCursor();
    }

    /// <summary>
    /// Re-reads the reducer's latches and shows the matching cursor. Called after anything that can
    /// change them, including the command-driven half of the Space latch, which this control never sees.
    /// The pan cursor takes priority over the active tool's: a pan gesture is not tool use, and a middle
    /// or Space drag with a tool set must still read as panning.
    /// </summary>
    public void RefreshCursor()
    {
        if (_input.SpaceHeld || _input.IsPanning)
        {
            CustomCursor = null;
            Cursor = CursorType.Hand;
            return;
        }

        if (_dividerDragging || _dividerHover)
        {
            CustomCursor = null;
            Cursor = CursorType.SizeWE;
            return;
        }

        if (Driver is { } tool)
        {
            CustomCursor = tool.Cursor;
            Cursor = tool.SystemCursor;
            return;
        }

        CustomCursor = null;
        Cursor = CursorType.Arrow;
    }

    // The framework declares these hooks protected internal, which across an assembly boundary an
    // override may only narrow to protected (CS0507) — so they cannot be driven from the test project
    // directly. Each one therefore forwards to an internal Handle* twin that carries the actual work,
    // mirroring the framework's own Window.Handle* naming.
    protected override void OnMouseDown(MouseButton button, int x, int y) => HandleMouseDown(button, x, y);

    protected override void OnMouseMove(int x, int y) => HandleMouseMove(x, y);

    protected override void OnMouseUp(MouseButton button, int x, int y) => HandleMouseUp(button, x, y);

    protected override void OnMouseDoubleClick(MouseButton button, int x, int y) => HandleMouseDoubleClick(button, x, y);

    protected override bool OnMouseWheel(in MouseWheelInput e) => HandleMouseWheel(in e);

    protected override bool OnKeyDown(int keyCode) => HandleKeyDown(keyCode) || base.OnKeyDown(keyCode);

    protected override void OnKeyUp(int keyCode) => HandleKeyUp(keyCode);

    protected override void OnChar(char c) => HandleChar(c);

    protected override void OnLostFocus() => HandleLostFocus();

    protected override void OnGotFocus() => HandleGotFocus();

    protected override void OnMouseLeave() => HandleMouseLeave();

    internal void HandleMouseDown(MouseButton button, int x, int y)
    {
        x = ToViewportX(x, press: true);
        SyncInput();
        _pointer = new PointD(x, y);
        // Focus follows the click so the Space key-up lands here rather than on the menu bar.
        TakeFocus();
        _surroundMenuArmed = false;
        _brushRightSwallowRelease = false;
        if (_brushRight.IsActive && _brushRight.Cancel())
            InvalidateOverlay();
        if (TryBeginDividerDrag(button, x))
            return;
        // Spec §7.1: a right press on the surround belongs to the surround menu, which opens on the release. A modal
        // gesture keeps the right button, as it keeps every other press.
        if (
            button == MouseButton.Right
            && SurroundMenu is not null
            && ActiveGesture is null
            && !_input.SpaceHeld
            && !_input.IsPanning
            && !_input.IsButtonHeld
            && IsOnSurround(x, y)
        )
        {
            _surroundMenuArmed = true;
            return;
        }
        if (
            button == MouseButton.Right
            && !_input.SpaceHeld
            && !_input.IsPanning
            && !_input.IsButtonHeld
            && _brushRight.Begin(ActiveGesture is null ? ActiveTool : null, PhysicalAt(x, y), ModifierProbe())
        )
        {
            // Taken directly, as a guide drag is: the reducer never saw this press and would not release it.
            CaptureMouse();
            if (_brushRight.IsHeadsUp)
                InvalidateOverlay();
            return;
        }
        if (TryBeginGuideDrag(button, x, y))
            return;
        Apply(_input.MouseDown(CurrentView, button, x, y, Modifiers.Current, clickCount: 1));
    }

    internal void HandleMouseMove(int x, int y)
    {
        x = ToViewportX(x);
        SyncInput();
        _pointer = new PointD(x, y);
        if (_brushRight.IsActive)
        {
            _brushRight.Move(PhysicalAt(x, y), CurrentView.Scale);
            if (_brushRight.IsHeadsUp)
                InvalidateOverlay();
            return;
        }
        if (_dividerDragging)
        {
            CompareDivider = CompareGeometry.FractionAt(x * DpiScale);
            Invalidate();
            return;
        }
        _dividerHover = !_input.IsPanning && CompareGeometry.NearDivider(x * DpiScale);
        _hoverLocal = (x, y);
        SetHover(_workspace is { } shown ? shown.View.ScreenToDocument(PhysicalAt(x, y)) : null);
        if (_guideDragging)
        {
            Guides?.Update(PhysicalAt(x, y), CurrentView);
            return;
        }
        Apply(_input.MouseMove(CurrentView, x, y, Modifiers.Current));
    }

    internal void HandleMouseUp(MouseButton button, int x, int y)
    {
        x = ToViewportX(x);
        _pressInRightPane = null;
        SyncInput();
        if (_dividerDragging && button == MouseButton.Left)
        {
            _dividerDragging = false;
            ReleaseCaptureIfHeld();
            RefreshCursor();
            return;
        }
        if (button == MouseButton.Right && _surroundMenuArmed)
        {
            _surroundMenuArmed = false;
            SurroundMenu?.Invoke();
            return;
        }
        if (button == MouseButton.Right && _brushRight.IsActive)
        {
            bool wasHeadsUp = _brushRight.IsHeadsUp;
            var picker = _brushRight.End(PhysicalAt(x, y), CurrentView.Scale);
            ReleaseCaptureIfHeld();
            if (wasHeadsUp)
                InvalidateOverlay();
            if (picker is { } options)
                BrushPickerRequested?.Invoke(options, new PointD(x, y));
            RefreshCursor();
            return;
        }
        if (button == MouseButton.Right && _brushRightSwallowRelease)
        {
            _brushRightSwallowRelease = false;
            return;
        }
        if (_guideDragging && button == MouseButton.Left)
        {
            _guideDragging = false;
            ReleaseCaptureIfHeld();
            _ = Guides?.EndAsync(PhysicalAt(x, y), CurrentView);
            RefreshCursor();
            return;
        }
        Apply(_input.MouseUp(CurrentView, button, x, y, Modifiers.Current));
    }

    /// <summary>
    /// Takes a left press that landed on a guide, ahead of the tool and the pan. Everything else is
    /// left alone: a press that misses every guide, a middle or right press, a Space-latched pan, and a
    /// press made while Free Transform owns the canvas all fall through untouched, so no existing
    /// gesture changes behaviour because a guide happens to exist somewhere.
    /// </summary>
    private bool TryBeginGuideDrag(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left || _workspace is null || ActiveGesture is not null)
            return false;
        if (_input.SpaceHeld || _input.IsPanning)
            return false;
        if (SuppressDocumentChrome || Guides is not { } guides || !guides.BeginOnCanvas(PhysicalAt(x, y), CurrentView))
            return false;

        _guideDragging = true;
        // Taken directly rather than through CanvasInputEffect.BeginCapture: the reducer never saw this
        // press, so it has no gesture to end and would not release it.
        CaptureMouse();
        RefreshCursor();
        return true;
    }

    /// <summary>
    /// A control-local DIP pair as canvas-local PHYSICAL pixels — the space <see cref="CanvasViewState"/>
    /// works in, and the one <see cref="CanvasInputReducer"/> converts to on every other path.
    /// </summary>
    private PointD PhysicalAt(int x, int y) => new(x * DpiScale, y * DpiScale);

    /// <summary>
    /// The framework raises this IN ADDITION to <see cref="OnMouseDown"/> for the second click of
    /// a pair, which is why it is routed as a pointer-down carrying clickCount 2 rather than as
    /// an event of its own: a tool that ignores the count sees an ordinary press, exactly as it
    /// did before this existed.
    ///
    /// <para>Nothing routed it until v0.12. <c>CanvasPointerEvent.ClickCount</c> has documented
    /// this pass since v0.5 and every canvas press was hardcoded to 1, so no tool could tell a
    /// double-click from a single one. The type tool's re-entry gesture is the first caller.</para>
    /// </summary>
    internal void HandleMouseDoubleClick(MouseButton button, int x, int y)
    {
        x = ToViewportX(x, press: true);
        SyncInput();
        if (TryBeginDividerDrag(button, x))
            return;
        // The second click of a right double-click is the gesture's own press, never a tool press.
        if (
            button == MouseButton.Right
            && !_input.SpaceHeld
            && !_input.IsPanning
            && !_input.IsButtonHeld
            && BrushRightGesture.Handles(ActiveGesture is null ? ActiveTool : null)
        )
        {
            _brushRightSwallowRelease = true;
            return;
        }
        Apply(_input.MouseDown(CurrentView, button, x, y, Modifiers.Current, clickCount: 2));
    }

    internal bool HandleMouseWheel(in MouseWheelInput e)
    {
        SyncInput();
        if (_workspace is null)
            return false; // nothing to scroll here; let an ancestor have it

        // Window.HandleRetainedMouseWheel delivers WINDOW-CLIENT coordinates, while InputRouter
        // converts the button events to CONTROL-LOCAL ones first. CanvasInputReducer treats both the
        // same, so the wheel has to be converted here or Ctrl+wheel anchors off by this control's
        // offset in the window — the menu bar's height, in the shipped shell.
        var (localX, localY) = ToLocal(e.X, e.Y);
        localX = ToViewportX(localX);
        var local = new MouseWheelInput(e.Delta, e.Horizontal, e.Modifiers, localX, localY);
        Apply(_input.Wheel(CurrentView, in local));
        return true;
    }

    internal void HandleMouseLeave()
    {
        _dividerHover = false;
        _hoverLocal = null;
        _pointer = null;
        SetHover(null);
        if (Driver is not { } tool)
            return;
        bool hadOverlay = tool.PaintsOverlay;
        bool hadReadout = tool.Readout is not null;
        tool.PointerLeave();
        // The counterpart of Apply's ToolPointerMove gate: an overlay that was showing has to be told
        // to repaint gone, or the last-drawn ring would survive on screen until an unrelated repaint.
        // The before-state is read too, so a leave that clears the overlay still repaints it away.
        if (hadOverlay || hadReadout || tool.PaintsOverlay)
            InvalidateOverlay();
    }

    /// <summary>
    /// The active tool's own key path, and the production caller <see cref="IToolController.HandleKey"/>
    /// went without through v0.5 — which is why <c>BrushToolController</c>'s Escape-cancels-a-stroke
    /// gesture shipped written, tested and unreachable by any keystroke.
    ///
    /// <para>
    /// Keys arrive here because the host routes <c>Window.PreviewKeyDown</c> to
    /// <see cref="Input.ShortcutManager.Process"/>, which returns false for any chord it does not own, so focus routing
    /// continues and unclaimed keys — Escape, the arrows — reach the focused canvas. Modifiers come from
    /// <c>Modifiers.Current</c> because the framework's hook passes only a virtual-key code; that is the
    /// same source <see cref="Apply"/>'s pointer path already reads them from.
    /// </para>
    ///
    /// <para>Returning true swallows the key. A tool that declines must not, or Tab traversal and every
    /// other focus-routed key would die on the canvas.</para>
    /// </summary>
    internal bool HandleKeyDown(int keyCode)
    {
        RefreshHeldModifiers();
        // Spec §5.3's Tab. Checked against the held modifiers because Ctrl+Tab is left to bubble by the router and
        // can still reach the focused control.
        if (
            keyCode == TabKeyCode
            && TogglePanels is { } togglePanels
            && WantsTabKey
            && (HeldModifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift)) == 0
        )
        {
            if (_tabHeld)
                return true;
            _tabHeld = true;
            togglePanels();
            return true;
        }

        if (Driver is not { } tool)
            return false;
        // The same probe the Tab check reads through HeldModifiers; outside a test it is Modifiers.Current.
        var modifiers = ModifierProbe();
        bool hadOverlay = tool.PaintsOverlay;
        bool handled = tool.HandleKey(
            new KeyChord(
                keyCode,
                (modifiers & KeyModifiers.Ctrl) != 0,
                (modifiers & KeyModifiers.Shift) != 0,
                (modifiers & KeyModifiers.Alt) != 0
            )
        );
        // The key half of Apply's gesture-end guard: Escape is how most gestures are abandoned, and a
        // key press repaints nothing on its own. A claimed key on a tool still painting an overlay is
        // treated the same as a pointer up under one — the tool may have reset what PaintOverlay would
        // draw with no flip to observe.
        if ((hadOverlay && !tool.PaintsOverlay) || (handled && tool.PaintsOverlay))
            InvalidateOverlay();
        return handled;
    }

    /// <summary>
    /// A typed character, routed to whatever is driving input — the same <see cref="Driver"/> the key
    /// path uses, so a modal gesture takes text ahead of the selected tool exactly as it takes keys.
    ///
    /// <para>Control characters are dropped here rather than in each tool. Every one of them arrives as
    /// a <c>WM_CHAR</c> of its own ALONGSIDE the key-down a tool has already handled through
    /// <see cref="IToolController.HandleKey"/> — Backspace 0x08, Tab 0x09, Enter 0x0D, Escape 0x1B,
    /// Ctrl+V 0x16, Ctrl+Backspace 0x7F — so forwarding them as text would insert a control code on top
    /// of whatever that key-down already did. <see cref="char.IsControl(char)"/> rather than the
    /// <c>c &lt; ' '</c> floor the framework's own <c>ComboBox.OnChar</c> uses, because that floor lets
    /// 0x7F through and Ctrl+Backspace is exactly the chord a text session will want.</para>
    /// </summary>
    internal void HandleChar(char c)
    {
        if (char.IsControl(c))
            return;
        Driver?.HandleChar(c);
    }

    internal void HandleKeyUp(int keyCode)
    {
        RefreshHeldModifiers();
        if (keyCode == TabKeyCode)
            _tabHeld = false;
        if (keyCode != SpaceKeyCode)
            return;
        _input.EndTemporaryPan();
        RefreshCursor();
    }

    internal void HandleGotFocus()
    {
        _keyboardElsewhere = false;
        RefreshHeldModifiers();
    }

    private bool _keyboardElsewhere;

    internal void HandleLostFocus()
    {
        // Focus moving to another control IN THIS WINDOW mid-gesture delivers neither the mouse-up nor
        // the key-up: the framework surfaces WM_CAPTURECHANGED only inside the popup families, never to
        // an ordinary control. Without this the drag anchor survives and every later hover move pans
        // with no button held. This hook covers only that case — it is raised from InputRouter.SetFocus,
        // and window DEACTIVATION (alt-tab) never clears router focus, so it does not fire there. The
        // Space latch is re-derived from the keyboard in SyncInput for exactly that reason.
        _input.Reset();
        _surroundMenuArmed = false;
        _tabHeld = false;
        // The guide latch is dropped here for the reason the paragraph above gives about the pan
        // anchor: this hook exists precisely because the mouse-up never arrives, and a guide drag left
        // live would keep taking every later hover move with no button held — then commit the guide
        // wherever the pointer happened to be at the next press.
        _guideDragging = false;
        _brushRightSwallowRelease = false;
        if (_brushRight.Cancel())
            InvalidateOverlay();
        _dividerDragging = false;
        _pressInRightPane = null;
        // The key-ups go to the control that took focus, so the hint row would go on showing a modifier held
        // (Ctrl after Ctrl+F opens command search). A hover replayed under the still pointer would read the key
        // while it is still down, so the canvas reports no held keys until focus comes back.
        _keyboardElsewhere = true;
        RefreshHeldModifiers();
        Guides?.Cancel();
        ReleaseCaptureIfHeld();
        ChromeInvalidated?.Invoke(this, EventArgs.Empty);
        RefreshCursor();
    }

    /// <summary>
    /// Brings the reducer's ambient state up to date before an event is reduced against it.
    /// </summary>
    private void SyncInput()
    {
        // Physical pixels are the reducer's contract, and DpiScale is only knowable once the control has
        // a window ancestor. Read per event rather than on the re-spec path: WM_DPICHANGED repositions
        // the window to the OS-suggested rect, whose LOGICAL size is unchanged, so ArrangeOverride's
        // resized guard skips the re-spec and a cached scale would stay stale until the next view change
        // — which is itself produced by an event reduced at the wrong scale.
        _input.DpiScale = DpiScale;
        ReconcileTemporaryPan(SpaceKeyProbe());
        RefreshHeldModifiers();
    }

    /// <summary>
    /// Reads the real Space key state. Replaced in tests, which have no keyboard to hold a key down on.
    /// </summary>
    internal Func<bool> SpaceKeyProbe { get; set; } = Modifiers.IsSpaceDown;

    /// <summary>Reads the real Shift, Ctrl and Alt state. Replaced in tests, which have no keyboard to hold.</summary>
    internal Func<KeyModifiers> ModifierProbe { get; set; } = () => Modifiers.Current;

    /// <summary>The Shift, Ctrl and Alt keys held at the last pointer or key event this canvas received.</summary>
    public KeyModifiers HeldModifiers { get; private set; }

    /// <summary>
    /// Raised when <see cref="HeldModifiers"/> changes and whenever <see cref="ActiveTool"/> or
    /// <see cref="ActiveGesture"/> is assigned: the two inputs <see cref="CurrentHint"/> is computed from
    /// (redesign spec §5.5).
    /// </summary>
    public event EventHandler? HintInputsChanged;

    /// <summary>What the tool or gesture driving input says its next press or drag does with
    /// <see cref="HeldModifiers"/> held; empty with nothing driving.</summary>
    public string CurrentHint => Driver?.HintFor(HeldModifiers) ?? "";

    // Polled per event rather than hooked: Alt arrives as a system key the framework may route to menu mode, but
    // the very next pointer move over the canvas still reads it here.
    private void RefreshHeldModifiers()
    {
        var held = _keyboardElsewhere ? KeyModifiers.None : ModifierProbe();
        if (held == HeldModifiers)
            return;
        HeldModifiers = held;
        HintInputsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Reconciles the temporary-pan latch with the keyboard, rather than trusting that the key-up which
    /// closes it always arrives. It does not: the latch opens from a window-previewed key-down, and
    /// alt-tabbing with Space held moves OS focus away without the framework ever clearing router focus
    /// (Window.UpdateActiveState), so the key-up lands in another application entirely. A latch derived
    /// from the keyboard on every event cannot survive a key-up this window never saw.
    /// </summary>
    internal void ReconcileTemporaryPan(bool spaceDown)
    {
        if (spaceDown == _input.SpaceHeld)
            return;
        if (spaceDown)
            _input.BeginTemporaryPan();
        else
            _input.EndTemporaryPan();
    }

    /// <summary>
    /// The view to reduce against. A canvas with no workspace still receives input — the window is
    /// empty until something is opened — and the reducer needs a view either way; the outcome is
    /// discarded by <see cref="ApplyView(CanvasViewState)"/>'s own guard.
    /// </summary>
    private CanvasViewState CurrentView => _workspace?.View ?? new CanvasViewState(1.0, new PointD(0, 0));

    private void Apply(CanvasInputOutcome outcome)
    {
        if ((outcome.Effect & CanvasInputEffect.BeginCapture) != 0)
            CaptureMouse();
        if ((outcome.Effect & CanvasInputEffect.EndCapture) != 0)
            ReleaseCaptureIfHeld();
        if ((outcome.Effect & CanvasInputEffect.ViewChanged) != 0)
            ApplyView(outcome.View);

        if (Driver is { } tool)
        {
            bool hadOverlay = tool.PaintsOverlay;
            bool hadReadout = tool.Readout is not null;
            if ((outcome.Effect & CanvasInputEffect.ToolPointerDown) != 0)
            {
                _pressRefused = RefusePointerDown?.Invoke(tool.Id) ?? false;
                if (!_pressRefused)
                    tool.PointerDown(outcome.Pointer);
            }
            if ((outcome.Effect & CanvasInputEffect.ToolPointerMove) != 0 && !_pressRefused)
            {
                tool.PointerMove(outcome.Pointer);
                // Gated on PaintsOverlay rather than raised unconditionally: nothing else invalidates on
                // a hover move (InputRouter.HandleMouseMove invalidates only on enter/leave), so a tool
                // whose overlay tracks the pointer needs this to avoid freezing at the point it entered
                // at — but a canvas with no tool, or one with no overlay (Move, Hand, Zoom), must not
                // start repainting on every motion event just because a pointer moved past it.
                // A readout follows the pointer too, and a tool can offer one with no overlay at all (Move,
                // Shapes), so either one earns the per-move repaint.
                if (tool.PaintsOverlay || tool.Readout is not null)
                    InvalidateOverlay();
            }
            if ((outcome.Effect & CanvasInputEffect.ToolPointerUp) != 0)
            {
                if (_pressRefused)
                    _pressRefused = false;
                else
                    tool.PointerUp(outcome.Pointer);
            }

            // The canvas guards gesture-end repaints itself rather than trusting each controller to
            // remember its own: five separate stale-overlay defects landed on five different paths —
            // Escape handlers, deactivation, a pointer up finalizing away from the last painted move —
            // each one a tool clearing or finalizing overlay state with nothing repainting it until an
            // unrelated event. Two cases, because PaintsOverlay differs in kind between tools. For a
            // live-state predicate (Marquee, Lasso) the overlay going out is the true→false flip. A
            // permanently-true one (Crop, Brush) never flips, so a pointer up under a still-painting
            // tool repaints unconditionally: the up point can differ from the last move (a coalesced or
            // synthetic event), leaving a final state nothing ever painted. Controllers keep their own
            // Invalidate calls; the redundancy is deliberate. This fires only at a gesture boundary or
            // an overlay flip, never per move — hover repainting stays gated exactly as above.
            bool gestureEnded = (outcome.Effect & CanvasInputEffect.ToolPointerUp) != 0;
            if (
                (hadOverlay && !tool.PaintsOverlay)
                || (gestureEnded && tool.PaintsOverlay)
                || (hadReadout && tool.Readout is null)
            )
                InvalidateOverlay();
        }

        RefreshCursor();
        if ((outcome.Effect & (CanvasInputEffect.BeginCapture | CanvasInputEffect.EndCapture)) != 0)
            ChromeInvalidated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Releases the mouse capture only when this control actually owns it. InputRouter.ReleaseCapture
    /// takes no owner and clears whoever holds it, so an unconditional release from the focus-loss hook
    /// would steal the capture the newly focused control took microseconds earlier (InputRouter takes
    /// the press capture, dispatches OnMouseDown, and only then calls SetFocus) — that control's drag
    /// would stop tracking outside its own bounds and its pressed state could stick.
    /// </summary>
    private void ReleaseCaptureIfHeld()
    {
        if (HasMouseCapture)
            ReleaseMouseCapture();
    }

    /// <summary>
    /// Moves keyboard focus here. Control exposes no Focus() of its own and both OwnerWindow and
    /// InputRouter.SetFocus are internal to the framework, so the owning Window — whose SetFocus IS
    /// public — is found by the same parent walk <see cref="DpiScale"/> uses. Needed because
    /// InputRouter focuses the hit control only for a press-arming button, and middle-click is
    /// deliberately excluded there (InputRouter.HandleMouseDown), so a middle-drag pan alone would
    /// never bring the Space key-up to this control.
    /// </summary>
    /// <summary>
    /// Pull keyboard focus onto the canvas. Public because controls outside the canvas hand focus back
    /// here after each commit: the type tool's options strip, since the canvas needs focus to receive
    /// WM_CHAR and every control in that strip takes focus when it is clicked, and a host's own fields,
    /// such as darkfoto's status bar zoom.
    /// </summary>
    public void TakeFocus()
    {
        for (var ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
            if (ancestor is Window window)
            {
                window.SetFocus(this);
                return;
            }
    }

    /// <summary>
    /// Window-client to control-local. The public half of CoordinateMapper.DescendFromWindow, which is
    /// internal to the framework: walk to the root subtracting each node's origin. The render-transform
    /// terms that method also inverts are omitted because no ancestor of the canvas sets one — a shell
    /// that later nests the canvas under a transforming container has to revisit this.
    /// </summary>
    private (int X, int Y) ToLocal(int windowX, int windowY)
    {
        var x = windowX;
        var y = windowY;
        for (var node = (Control?)this; node is not null and not Window; node = node.Parent)
        {
            x -= node.X;
            y -= node.Y;
        }
        return (x, y);
    }

    /// <summary>
    /// The document shown here, or null for none. The registry owns workspaces, so detaching one tears
    /// down this control's pump and bitmap and leaves the workspace itself alone.
    /// </summary>
    public EditorDocument? Workspace
    {
        get => _workspace;
        set
        {
            if (ReferenceEquals(_workspace, value))
                return;
            if (_workspace is { } previous)
                previous.PropertyChanged -= OnWorkspacePropertyChanged;
            Release();
            _workspace = value;
            if (value is not null)
                value.PropertyChanged += OnWorkspacePropertyChanged;
            // DevelopSessionCoordinator clears CompareCapture before the host repoints the canvas, and that detach
            // cancels the capture's debounce. A host that repointed first would have this re-spec invalidate, and so
            // re-arm, the outgoing document's capture.
            RespecViewport();
            Invalidate();
        }
    }

    /// <summary>Ctrl+0: the exact scale at which the whole document fits this surface less its margin, centred.</summary>
    public void FitToWindow()
    {
        if (_workspace is not { } workspace)
            return;
        var viewport = PhysicalSize;
        if (viewport.Width <= 0 || viewport.Height <= 0)
            return;

        var size = workspace.Surface.CanvasSize;
        double scale = ZoomLadder.Fit(size, viewport);
        ApplyView(
            new CanvasViewState(scale, ZoomLadder.CenteredOrigin(size, viewport, scale)),
            // Both callers mean the same thing by it — the shell's first display and Ctrl+0 alike ask
            // for this picture to be FITTED, not for the particular rung that fits the width the canvas
            // happens to have right now — so both leave the view following the canvas until something
            // else chooses one.
            automaticFit: true
        );
    }

    /// <summary>Ctrl+1 and Ctrl+0's absolute sibling: an exact scale, about the centre of the surface.</summary>
    public void ZoomTo(double scale) => ZoomAboutCentre(view => view.WithScaleAtCursor(scale, Centre));

    /// <summary>Ctrl++ / Ctrl+-: one ladder rung, about the centre of the surface.</summary>
    public void ZoomStep(int direction) => ZoomAboutCentre(view => view.WithZoomAtCursor(direction, Centre));

    /// <summary>
    /// Raised at the end of a view change that actually took effect (workspace present, surface
    /// non-zero). <see cref="ApplyView(CanvasViewState)"/> is the one funnel every view change reaches the workspace
    /// through — gestures, the zoom commands and fit — so this single raise point lets anything that
    /// mirrors the current view (the status bar's zoom readout) stay live without polling.
    /// </summary>
    public event EventHandler? ViewChanged;

    /// <summary>
    /// Raised when something the floating chrome over the canvas follows has moved without a view change: a pointer
    /// drag starting or ending (the canvas takes or releases the capture), an arriving frame changing the selection
    /// outline, or the canvas being resized (spec §7.6). <see cref="ViewChanged"/> covers pan and zoom.
    /// </summary>
    public event EventHandler? ChromeInvalidated;

    /// <summary>
    /// <paramref name="documentRect"/> in this control's DIPs under the current view, or null with no document. The
    /// view maps document pixels to physical ones and layout works in DIPs, so the DPI scale divides out here.
    /// </summary>
    internal RectD? DocumentRectToLocal(RectI documentRect)
    {
        if (_workspace is null)
            return null;
        var view = CurrentView;
        double scale = DpiScale > 0 ? DpiScale : 1.0;
        var topLeft = view.DocumentToScreen(new PointD(documentRect.X, documentRect.Y));
        var bottomRight = view.DocumentToScreen(new PointD(documentRect.Right, documentRect.Bottom));
        return new RectD(
            topLeft.X / scale,
            topLeft.Y / scale,
            (bottomRight.X - topLeft.X) / scale,
            (bottomRight.Y - topLeft.Y) / scale
        );
    }

    /// <summary>The document point under the pointer, or null while the pointer is off the canvas or no document is shown.</summary>
    public PointD? HoverDocumentPoint { get; private set; }

    /// <summary>Raised when <see cref="HoverDocumentPoint"/> changes.</summary>
    public event EventHandler? HoverChanged;

    /// <summary>The part of the document the canvas shows, in document pixels; null with no document or no size.</summary>
    public RectD? VisibleDocumentRect
    {
        get
        {
            if (_workspace is not { } workspace)
                return null;
            var size = PhysicalSize;
            if (size.Width <= 0 || size.Height <= 0)
                return null;
            var view = workspace.View;
            var topLeft = view.ScreenToDocument(new PointD(0, 0));
            return new RectD(topLeft.X, topLeft.Y, size.Width / view.Scale, size.Height / view.Scale);
        }
    }

    /// <summary>Pans, at the current zoom, so <paramref name="documentPoint"/> sits at the centre of the canvas.</summary>
    public void CenterOn(PointD documentPoint)
    {
        if (_workspace is not { } workspace)
            return;
        var size = PhysicalSize;
        if (size.Width <= 0 || size.Height <= 0)
            return;
        double scale = workspace.View.Scale;
        ApplyView(
            new CanvasViewState(
                scale,
                new PointD(documentPoint.X - (size.Width / 2.0 / scale), documentPoint.Y - (size.Height / 2.0 / scale))
            )
        );
    }

    private void SetHover(PointD? point)
    {
        if (HoverDocumentPoint == point)
            return;
        HoverDocumentPoint = point;
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The ONE place a view reaches the workspace. Everything that changes the view goes through here,
    /// because <see cref="_framePx"/> is the blit's source rectangle and only <see cref="RespecViewport"/>
    /// refreshes it — a path that assigns the view without re-speccing blits a stale source region.
    /// </summary>
    public void ApplyView(CanvasViewState view) => ApplyView(view, automaticFit: false);

    /// <summary>
    /// <paramref name="automaticFit"/> records that this view was derived from the canvas's own size
    /// rather than chosen, which is what lets <see cref="ArrangeOverride"/> tell a picture it may refit
    /// from one it must not touch. Only <see cref="FitToWindow"/> passes true.
    /// </summary>
    private void ApplyView(CanvasViewState view, bool automaticFit)
    {
        if (_workspace is not { } workspace)
            return;
        var size = PhysicalSize;
        if (size.Width <= 0 || size.Height <= 0)
            return; // ToViewportSpec rejects a zero-area surface by contract

        if (automaticFit)
            workspace.SetFittedView(view);
        else
            workspace.View = view;
        RespecViewport();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
        if (_hoverLocal is { } p)
            SetHover(workspace.View.ScreenToDocument(PhysicalAt(p.X, p.Y)));
    }

    private void ZoomAboutCentre(Func<CanvasViewState, CanvasViewState> zoom)
    {
        if (_workspace is not { } workspace)
            return;
        var size = PhysicalSize;
        if (size.Width <= 0 || size.Height <= 0)
            return;
        ApplyView(zoom(workspace.View));
    }

    /// <summary>
    /// The centre of the surface in physical pixels — the anchor for the keyboard zoom commands, which
    /// have no cursor position to zoom about.
    /// </summary>
    private PointD Centre
    {
        get
        {
            var size = PhysicalSize;
            return new PointD(size.Width / 2.0, size.Height / 2.0);
        }
    }

    /// <summary>
    /// The resize hook. NOT <c>OnResize</c>: the framework raises that only from <c>WM_SIZE</c>, and a
    /// control mounted under a window is a visual node with no HWND of its own, so layout resizes it
    /// through here and <c>OnResize</c> never runs (the precedent is Button.ArrangeOverride and
    /// Animate.ArrangeOverride). A canvas that misses this keeps the engine spec'd at its old size:
    /// after a shrink every arriving frame is too wide for the reallocated bitmap and is dropped, and
    /// after a growth an old-size frame is blitted through a stale <see cref="_framePx"/>.
    /// </summary>
    public override void ArrangeOverride(Rectangle bounds)
    {
        var resized = bounds.Width != Width || bounds.Height != Height;
        base.ArrangeOverride(bounds);
        if (!resized)
            return;
        ChromeInvalidated?.Invoke(this, EventArgs.Empty);

        // A picture still sitting where the fit put it is refitted to the new size; one the user zoomed
        // or panned is left exactly where they put it. This hook is the only place the change is
        // observable: the right-hand panel region takes layout space rather than overlaying, so opening
        // it or dragging its grip narrows the canvas, and DockPane raises nothing when its extent
        // changes (OpenChanged is its only public event and the grip is internal). A visual node under a
        // window receives no WM_SIZE either, so OnResize never runs.
        //
        // The same hook fires on every window resize, though, where refitting unconditionally would
        // silently undo a deliberate zoom — hence the flag. It is NOT HasChosenView: that one counts a
        // fit as a choice, and the shell fits every document on its first display
        // (ShellWindowBuilder.cs), so gating on it would never fire for a picture on screen.
        if (_workspace is { ViewIsAutoFit: true })
        {
            FitToWindow(); // re-specs and invalidates on its way through ApplyView
            return;
        }

        RespecViewport();
        Invalidate();
    }

    /// <summary>
    /// Doc 12's stale-but-instant pan offset: how far the already-rendered bitmap is shifted on the next
    /// paint so a drag tracks the cursor while the engine catches up. Zero before any frame has landed,
    /// and zero across a scale change (<see cref="CanvasViewState.TranslationFrom"/> returns null).
    /// </summary>
    public PointD PendingPanOffset
    {
        get
        {
            if (_workspace is not { } workspace || _renderedView is not { } rendered)
                return new PointD(0, 0);
            return workspace.View.TranslationFrom(rendered) ?? new PointD(0, 0);
        }
    }

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var geometry = CompareGeometry;
        if (geometry.View == DevelopCompareView.SideBySide)
        {
            // Up to the after pane, so the translucent gutter lies over the before pane's backdrop, not over nothing.
            var before = new Rectangle(contentArea.X, contentArea.Y, Dip(geometry.ViewportOffset), contentArea.Height);
            PaintViewportContent(ctx, before, drawFrame: false);
            PaintBefore(ctx, before, before);
            PaintViewportContent(ctx, ViewportArea(contentArea, geometry), drawFrame: true);
            return;
        }
        PaintViewportContent(ctx, contentArea, drawFrame: true);
        if (geometry.View == DevelopCompareView.Split)
            PaintBefore(ctx, contentArea, new Rectangle(contentArea.X, contentArea.Y, Dip(geometry.Divider), contentArea.Height));
    }

    private void PaintViewportContent(IDrawingContext ctx, Rectangle viewport, bool drawFrame)
    {
        PaintBackdrop(ctx, viewport);

        if (_workspace is not { } workspace)
            return;
        var size = PhysicalSize;
        if (size.Width <= 0 || size.Height <= 0)
            return;

        // Side by side paints the left pane's surround and checkerboard through here too, without the after frame.
        if (!drawFrame)
            return;

        // A bitmap belongs to the device that allocated it, and handing one to a foreign context fails
        // at EndDraw, where Direct2D discards the whole batch including the checkerboard already in it —
        // the window comes back black, not merely bare. Skip the draw and keep the bitmap: ownership is
        // keyed on the allocating manager, which survives device loss intact (Window.cs:1694 recreates
        // through the same instance), so a live context never fails this check. Only the transient
        // manager-less offscreen ones do, and the next live paint draws normally. Reallocating instead
        // would destroy the live bitmap and then throw, since those contexts refuse to allocate at all.
        if (_bitmap is { } owned && !ctx.CanDrawRetainedBitmap(owned))
        {
            PaintPresentedCopy(ctx, viewport, workspace);
            return;
        }

        if (_bitmap is null || _bitmap.Width != size.Width || _bitmap.Height != size.Height)
        {
            // First paint after an attach or a resize. CreateRetainedBitmap needs a drawing context,
            // which exists nowhere but inside a paint, so this cannot happen any earlier — and every
            // frame that arrived before it was dropped, which the full-frame request below repairs.
            ReleaseBitmap();
            RetainedBitmap fresh;
            try
            {
                fresh = ctx.CreateRetainedBitmap(size.Width, size.Height);
            }
            // Every documented failure of this call, and nothing else — a throw here would escape into
            // the message loop's paint handler and take the window down rather than degrade to a bare
            // checkerboard (the Image.OnPaintContent precedent, Image.cs:243-254). Named types rather
            // than a bare catch, so a wrong-thread InvalidOperationException or a null dereference still
            // surfaces as itself instead of becoming an unattributable blank canvas.
            catch (Exception ex)
                when (ex
                        // No render-target manager: the offscreen capture contexts refuse to allocate
                        // (Window.cs:1773, ControlRasterizer.cs:70).
                        is NotSupportedException
                            // Past the device's maximum bitmap dimension (RetainedBitmap.ValidateDimensions).
                            or ArgumentOutOfRangeException
                            // ID2D1RenderTarget::CreateBitmap failed. The manager surfaces that HRESULT
                            // through Marshal.ThrowExceptionForHR (D2DRenderTargetManager.cs:245), which
                            // maps E_OUTOFMEMORY to OutOfMemoryException and every D2DERR_/DXGI_ERROR_ code
                            // to COMException. NOT DrawingBackendException: that type is thrown only by the
                            // upload path, and is handled at that call site instead.
                            or COMException
                            or OutOfMemoryException
                )
            {
                // Leave the field null so a later live paint retries cleanly.
                if (_keepPresentedFrameCopy)
                {
                    // A context that cannot allocate never reaches the full-frame request below, so without a copy to
                    // show, a capture-only run would wait for a frame nobody asked for.
                    if (_presentedCopy is null)
                        workspace.Frames?.RequestFullFrame();
                    else
                        PaintPresentedCopy(ctx, viewport, workspace);
                }
                return;
            }
            fresh.ContentLost += OnBitmapContentLost;
            _bitmap = fresh;
            workspace.Frames?.RequestFullFrame();
            return;
        }

        // ID2D1Bitmap created without initial data holds UNDEFINED memory, so blitting one that has
        // never received a frame paints driver garbage over the checkerboard. A suspended workspace
        // never emits, so this is the steady state there rather than a narrow race.
        if (!_bitmapFilled)
            return;

        // Source in bitmap pixels, destination in the ambient (logical) space, so Direct2D's own DPI
        // mapping lands one bitmap pixel on one physical pixel. Above 100% the engine renders only the
        // visible document pixels, so the source is the frame, not the whole bitmap.
        var source = _framePx.Width > 0 ? _framePx : new SizeI(_bitmap.Width, _bitmap.Height);
        // Doc 12's stale-but-instant pan, in DIPs and snapped, so the stale picture's edge lands on the device pixel
        // the checkerboard starts on rather than a fraction of one away.
        var (offsetX, offsetY) = SnappedPanOffset();

        // The shifted destination extends past viewport on whichever axis the pan moves toward, and
        // this control cannot reach the framework's BoxStyle.ClipContent to have the renderer clip it for
        // us: that path requires UsesBoxModel, which is internal to Darkraise.Win32UI and invisible from
        // this assembly (confirmed by trying it — CS0103, the member does not exist in this context).
        // So the clip is established by hand here, the same SaveState/SetClip/RestoreState bracket
        // VisualTreeRenderer.PaintNodeContent uses for a control that CAN reach ClipContent. Without it an
        // upward pan paints the stale bitmap over whatever is docked above this control (e.g. the menu
        // bar), since the shell adds the menu first and children paint in child-list order.
        // The clip is the document's snapped rectangle, the one the checkerboard fills, so the two edges cannot differ
        // by a device pixel; outside it the frame is transparent anyway.
        if (DocumentRect(viewport) is not { } document)
            return;
        var clip = ctx.SaveState();
        ctx.SetClip(document.X, document.Y, document.Width, document.Height);
        DrawFrameWithClipping(
            ctx,
            _bitmap,
            viewport.X + offsetX,
            viewport.Y + offsetY,
            viewport.Width,
            viewport.Height,
            source,
            workspace.View.Scale > CrispAboveScale ? BitmapInterpolation.NearestNeighbor : BitmapInterpolation.Linear
        );
        ctx.RestoreState(clip);
    }

    /// <summary>
    /// Tool chrome (currently just the brush outline). Painted here rather than in
    /// <see cref="OnPaintContent"/> so it always lands above the checkerboard and the document bitmap.
    /// Translated by <paramref name="viewport"/>'s origin because <see cref="IToolController.PaintOverlay"/>
    /// works in DIPs relative to the canvas content origin — the same space <see cref="OnPaintContent"/>'s
    /// bitmap blit lands in via <c>contentArea.X + offsetX</c> — not this control's own ambient space.
    /// The framework's renderer calls this hook AFTER the child clip is released (its own step 5.5, past
    /// step 5's children), so without a clip of its own a large brush hovered near the canvas edge would
    /// paint its ring over the surrounding chrome; the same SaveState/SetClip/RestoreState bracket
    /// <see cref="OnPaintContent"/> uses for its own blit is used here too, which also makes the
    /// translate exception-safe — a throwing <see cref="IToolController.PaintOverlay"/> still gets its
    /// transform restored by <c>RestoreState</c> rather than leaking it into the next paint.
    /// </summary>
    private void PaintViewportForeground(IDrawingContext ctx, Rectangle viewport)
    {
        // No early return on a null tool any more: the ants must paint with no tool selected, and with
        // the Hand or Zoom tool, neither of which draws anything of its own.
        var options = ViewOptions?.Invoke() ?? DefaultViewOptions;
        bool pixelGrid = _workspace is not null && options.PixelGrid && CurrentView.Scale > PixelGridAboveScale;
        bool ants = !SuppressDocumentChrome && ExtrasVisible && _ants.HasGeometry;
        bool guides = !SuppressDocumentChrome && _workspace is not null && Guides is { } layer && layer.Visible();
        var grid = _workspace is not null ? Grid?.Invoke() : null;
        bool showGrid = grid is { Visible: true };
        string? badge = _workspace is not null ? CompareBadge?.Invoke() : null;
        if (!pixelGrid && !ants && !guides && !showGrid && badge is null && Driver is null)
            return;

        var state = ctx.SaveState();
        ctx.SetClip(viewport.X, viewport.Y, viewport.Width, viewport.Height);
        ctx.Translate(viewport.X, viewport.Y);
        // The pixel grid first: the finest measure, under the ants, the document grid, the guides and the tool chrome.
        if (pixelGrid)
            PaintPixelGrid(ctx);
        if (ants)
            PaintAnts(ctx);
        // Grid under guides under tool chrome, all over the picture: the grid is the background measure,
        // a guide is one a person placed deliberately, and a brush ring has to stay readable across both.
        if (showGrid && grid is { } spec)
            PaintGrid(ctx, spec);
        if (guides)
            PaintGuides(ctx);
        Driver?.PaintOverlay(ctx, CurrentView, DpiScale);
        // After the tool's own chrome, so a ring or a frame never hides the numbers describing it.
        if (Driver?.Readout is { } readout && _pointer is { } pointer)
            ReadoutPlate.Paint(ctx, readout, pointer, new SizeD(viewport.Width, viewport.Height));
        if (_brushRight.IsHeadsUp)
            _brushRight.Paint(ctx, CurrentView, DpiScale, new SizeD(viewport.Width, viewport.Height));
        // Painted last, over everything above: the badge is the one overlay that must never be hidden
        // by another, since it exists to correct what the picture itself is claiming.
        if (badge is { } caption)
            PaintCompareBadge(ctx, caption);
        ctx.RestoreState(state);
    }

    protected override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        var geometry = CompareGeometry;
        PaintViewportForeground(ctx, ViewportArea(contentArea, geometry));
        if (geometry.View == DevelopCompareView.Single)
            return;
        bool backslash = _workspace is not null && CompareBadge?.Invoke() is not null;
        ComparePainter.PaintChrome(ctx, contentArea, geometry, DpiScale, showAfter: !backslash);
    }

    // ── Test seam ──
    // OnPaintForeground is protected-internal on Control, so it is reachable from a derived type but not
    // from the test assembly; this is how a headless test drives the same paint a real window's render
    // pass drives, the way LayersTreeView.PaintForTest reaches OnPaintContent.

    internal void PaintForegroundForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintForeground(ctx, contentArea);

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    // The pump's own last step, for a headless test whose message loop never runs the pump's posted drain.
    internal bool ApplyFrameForTest(IFramePayload payload, RectI dirty) => ApplyFrame(payload, dirty);

    internal ViewportFramePump? PumpForTest => _pump;

    /// <summary>
    /// Keeps a CPU copy of every frame that becomes the shown picture and draws it where the drawing context cannot
    /// draw the retained bitmap: the offscreen capture contexts, which have no render target manager. Off by default,
    /// because the copy costs one frame of memory and one copy per shown frame. Turning it on asks for a full frame,
    /// so a copy arrives without waiting for an edit; turning it off drops the copy.
    /// </summary>
    internal bool KeepPresentedFrameCopy
    {
        get => _keepPresentedFrameCopy;
        set
        {
            if (_keepPresentedFrameCopy == value)
                return;
            _keepPresentedFrameCopy = value;
            if (value)
                _workspace?.Frames?.RequestFullFrame();
            else
            {
                _presentedCopy = null;
                _clipImage = null;
                _beforeImage = null;
            }
        }
    }

    /// <summary>
    /// True while the copy kept under <see cref="KeepPresentedFrameCopy"/> is of the current frame size, which is when
    /// <see cref="PaintPresentedCopy"/> draws it instead of asking for a new frame.
    /// </summary>
    internal bool HasPresentedFrameCopy => _presentedCopy is { } copy && copy.Size == _framePx;

    // A new array every time: DrawImageData may cache its upload against the array reference, so reusing one array
    // could show an older frame. A frame whose size is not the current spec's belongs to a superseded spec.
    private void CopyShownFrame(IFramePayload payload)
    {
        if (!_keepPresentedFrameCopy)
            return;
        var size = _framePx;
        int rowBytes = size.Width * 4;
        var pixels = payload.PixelsBgra;
        if (size.Width <= 0 || size.Height <= 0 || payload.Stride != rowBytes || pixels.Length < rowBytes * size.Height)
            return;
        _presentedCopy = (pixels[..(rowBytes * size.Height)].ToArray(), size);
    }

    /// <summary>
    /// The kept copy, drawn where <see cref="PaintViewportContent"/> blits the retained bitmap: the same destination,
    /// pan offset, clip and sampling. Draws nothing without a copy, or with one whose size is not the current spec's.
    /// </summary>
    private void PaintPresentedCopy(IDrawingContext ctx, Rectangle viewport, EditorDocument workspace)
    {
        if (_presentedCopy is not { } copy)
            return;
        // A copy from before a re-spec (a resize, a zoom, a panel that slid open) would be stretched into the new
        // viewport; the capture shows the checkerboard instead and asks for the current frame.
        if (copy.Size != _framePx)
        {
            workspace.Frames?.RequestFullFrame();
            return;
        }
        if (DocumentRect(viewport) is not { } document)
            return;
        var (offsetX, offsetY) = SnappedPanOffset();
        float x = viewport.X + offsetX;
        float y = viewport.Y + offsetY;
        var interpolation =
            workspace.View.Scale > CrispAboveScale ? BitmapInterpolation.NearestNeighbor : BitmapInterpolation.Linear;
        var clipping = ClippingImage();
        var clip = ctx.SaveState();
        ctx.SetClip(document.X, document.Y, document.Width, document.Height);
        // As DrawFrameWithClipping: the map takes the frame's place, the overlay is drawn over it.
        if (clipping is { } map && _clippingDisplay == ClippingDisplayMode.Map)
            ctx.DrawImageData(map.Pixels, map.Size.Width, map.Size.Height, x, y, viewport.Width, viewport.Height, interpolation);
        else
        {
            ctx.DrawImageData(
                copy.Pixels,
                copy.Size.Width,
                copy.Size.Height,
                x,
                y,
                viewport.Width,
                viewport.Height,
                interpolation
            );
            if (clipping is { } overlay)
                ctx.DrawImageData(
                    overlay.Pixels,
                    overlay.Size.Width,
                    overlay.Size.Height,
                    x,
                    y,
                    viewport.Width,
                    viewport.Height,
                    BitmapInterpolation.NearestNeighbor
                );
        }
        ctx.RestoreState(clip);
    }

    // The overlay or map as BGRA, built from LatestAnalysis's clip flags. A new array per analysis and display mode, so
    // DrawImageData's cache by array reference never shows an older picture; PublishAnalysis drops it.
    private (byte[] Pixels, SizeI Size)? ClippingImage()
    {
        if (_clippingDisplay is not (ClippingDisplayMode.Overlay or ClippingDisplayMode.Map))
            return null;
        if (LatestAnalysis is not { ClipFlags: { } flags } analysis || analysis.Width <= 0 || analysis.Height <= 0)
            return null;
        int count = analysis.Width * analysis.Height;
        if (flags.Length < count)
            return null;
        if (_clipImage is { } kept && _clipImageMode == _clippingDisplay)
            return kept;
        var pixels = new byte[count * 4];
        if (_clippingDisplay == ClippingDisplayMode.Map)
            ClippingPixels.Map(flags.AsSpan(0, count), pixels);
        else
            ClippingPixels.Overlay(flags.AsSpan(0, count), pixels);
        _clipImage = (pixels, new SizeI(analysis.Width, analysis.Height));
        _clipImageMode = _clippingDisplay;
        return _clipImage;
    }

    /// <summary>
    /// The grid, in DOCUMENT pixels, so it scrolls and zooms with the picture. Cell edges are drawn a
    /// shade stronger than their subdivisions, which is what lets a person count cells at a glance
    /// rather than reading every line as equally important.
    /// </summary>
    private void PaintGrid(IDrawingContext ctx, CanvasGrid grid)
    {
        var view = CurrentView;
        double dpi = DpiScale;
        var size = PhysicalSize;
        if (size.Width <= 0 || size.Height <= 0)
            return;
        float widthDip = (float)(size.Width / dpi);
        float heightDip = (float)(size.Height / dpi);

        foreach (
            var line in GridScale.Lines(view.DocumentOrigin.X, size.Width, view.Scale, grid.SpacingDocumentPx, grid.Subdivisions)
        )
        {
            float x = (float)(view.DocumentToScreen(new PointD(line.DocumentPosition, 0)).X / dpi);
            ctx.DrawLine(x, 0, x, heightDip, line.IsMajor ? GridMajorInk : GridMinorInk);
        }

        foreach (
            var line in GridScale.Lines(view.DocumentOrigin.Y, size.Height, view.Scale, grid.SpacingDocumentPx, grid.Subdivisions)
        )
        {
            float y = (float)(view.DocumentToScreen(new PointD(0, line.DocumentPosition)).Y / dpi);
            ctx.DrawLine(0, y, widthDip, y, line.IsMajor ? GridMajorInk : GridMinorInk);
        }
    }

    /// <summary>
    /// Spec §7.1: a one-device-pixel dark and light line pair on every document pixel boundary in view, filled rather than stroked and
    /// rounded to a whole device pixel, so no line straddles two.
    /// </summary>
    private void PaintPixelGrid(IDrawingContext ctx)
    {
        if (_workspace is not { } workspace)
            return;
        var size = PhysicalSize;
        if (size.Width <= 0 || size.Height <= 0)
            return;
        var view = CurrentView;
        var document = workspace.Surface.CanvasSize;
        double dpi = DpiScale;
        float line = (float)(1.0 / dpi);
        var first = view.ScreenToDocument(new PointD(0, 0));
        var last = view.ScreenToDocument(new PointD(size.Width, size.Height));
        int left = Math.Max(0, (int)Math.Floor(first.X));
        int right = Math.Min(document.Width, (int)Math.Ceiling(last.X));
        int top = Math.Max(0, (int)Math.Floor(first.Y));
        int bottom = Math.Min(document.Height, (int)Math.Ceiling(last.Y));
        if (right <= left || bottom <= top)
            return;

        float x0 = SnapToDevice(view.DocumentToScreen(new PointD(left, 0)).X, dpi);
        float x1 = SnapToDevice(view.DocumentToScreen(new PointD(right, 0)).X, dpi);
        float y0 = SnapToDevice(view.DocumentToScreen(new PointD(0, top)).Y, dpi);
        float y1 = SnapToDevice(view.DocumentToScreen(new PointD(0, bottom)).Y, dpi);
        // Each pair lies inside the pixel its boundary opens, so the picture's own right and bottom edges, which open
        // none of its pixels, get none: a pair there would lie on the surround.
        int lastColumn = right == document.Width ? right - 1 : right;
        int lastRow = bottom == document.Height ? bottom - 1 : bottom;
        for (int x = left; x <= lastColumn; x++)
        {
            float at = SnapToDevice(view.DocumentToScreen(new PointD(x, 0)).X, dpi);
            ctx.FillRectangle(at, y0, line, y1 - y0, PixelGridDarkInk);
            ctx.FillRectangle(at + line, y0, line, y1 - y0, PixelGridLightInk);
        }
        for (int y = top; y <= lastRow; y++)
        {
            float at = SnapToDevice(view.DocumentToScreen(new PointD(0, y)).Y, dpi);
            ctx.FillRectangle(x0, at, x1 - x0, line, PixelGridDarkInk);
            ctx.FillRectangle(x0, at + line, x1 - x0, line, PixelGridLightInk);
        }
    }

    /// <summary>A physical coordinate moved to its <see cref="DeviceEdge"/>, in DIPs.</summary>
    private static float SnapToDevice(double physical, double dpi) => (float)(DeviceEdge(physical) / dpi);

    /// <summary>
    /// The device pixel edge at which the engine's frame starts drawing whatever begins at <paramref name="physical"/>:
    /// each output pixel samples the document at its left edge, so the first one showing the picture is the first
    /// whole pixel at or past the picture's edge. Every edge drawn against the picture goes through here, so the
    /// frame's clip, the checkerboard and the pixel grid meet on one device pixel.
    /// </summary>
    private static double DeviceEdge(double physical) => Math.Ceiling(physical - DeviceEdgeTolerance);

    // Floating-point noise in the view arithmetic must not move an edge that sits on a pixel boundary one pixel on.
    private const double DeviceEdgeTolerance = 1e-6;

    /// <summary>
    /// <see cref="PendingPanOffset"/> in DIPs, measured between where the current view and the rendered view put the
    /// document's snapped corner, so a stale frame's picture starts on the checkerboard's device pixel.
    /// </summary>
    private (float X, float Y) SnappedPanOffset()
    {
        if (
            _workspace is not { } workspace
            || _renderedView is not { } rendered
            || workspace.View.TranslationFrom(rendered) is null
        )
            return (0f, 0f);
        double dpi = DpiScale;
        var now = workspace.View.DocumentToScreen(new PointD(0, 0));
        var then = rendered.DocumentToScreen(new PointD(0, 0));
        return ((float)((DeviceEdge(now.X) - DeviceEdge(then.X)) / dpi), (float)((DeviceEdge(now.Y) - DeviceEdge(then.Y)) / dpi));
    }

    /// <summary>
    /// Cyan, one device pixel wide, spanning the whole surface. Painted from
    /// <see cref="GuideOverlay.ForPaint"/> rather than from the document directly, so a guide being
    /// dragged is drawn where it is GOING rather than where it still is.
    /// </summary>
    private void PaintGuides(IDrawingContext ctx)
    {
        if (Guides is not { } layer)
            return;
        var view = CurrentView;
        double dpi = DpiScale;
        var size = PhysicalSize;
        if (size.Width <= 0 || size.Height <= 0)
            return;
        float widthDip = (float)(size.Width / dpi);
        float heightDip = (float)(size.Height / dpi);

        foreach (var guide in layer.ForPaint())
        {
            if (guide.Orientation == GuideOrientation.Horizontal)
            {
                float y = (float)(view.DocumentToScreen(new PointD(0, guide.Position)).Y / dpi);
                if (y < 0 || y > heightDip)
                    continue;
                ctx.DrawLine(0, y, widthDip, y, EditorMetrics.GuideInk);
            }
            else
            {
                float x = (float)(view.DocumentToScreen(new PointD(guide.Position, 0)).X / dpi);
                if (x < 0 || x > widthDip)
                    continue;
                ctx.DrawLine(x, 0, x, heightDip, EditorMetrics.GuideInk);
            }
        }
    }

    /// <summary>
    /// The compare badge, in the top-left of the content area. Painted last and over a translucent
    /// plate: the thing behind it is an arbitrary photograph, and a caption that vanishes into a light
    /// sky would be a worse lie than the one it exists to correct.
    /// </summary>
    private static void PaintCompareBadge(IDrawingContext ctx, string caption)
    {
        var tokens = Tokens;
        float fontSize = tokens.FontSizeSmall;
        float padX = tokens.SpacingSm;
        float padY = tokens.SpacingXs;
        float margin = tokens.SpacingMd;

        var (textW, textH) = ctx.MeasureText(caption, tokens.FontFamily, fontSize, 0);
        float w = textW + padX * 2;
        float h = textH + padY * 2;
        ctx.FillRoundedRect(margin, margin, w, h, tokens.RadiusSm, EditorMetrics.ReadoutPlate);
        ctx.DrawText(
            caption,
            tokens.FontFamily,
            fontSize,
            0,
            EditorMetrics.ReadoutText,
            margin + padX,
            margin + padY,
            textW,
            textH
        );
    }

    /// <summary>
    /// FR-SEL-06's boundary, drawn as a two-pass dashed stroke: black underneath, white on top with the
    /// pattern offset by half a period, so the ants stay visible over both light and dark photographs
    /// rather than disappearing into whichever one they match.
    ///
    /// <para>
    /// The <see cref="IPathBuilder"/> is built per paint under <c>using</c> rather than cached beside the
    /// geometry, for the reason <see cref="AntsModel"/>'s own remarks give: it is obtainable only from
    /// <see cref="IDrawingContext.CreatePath"/>, is device-backed, and does not survive device loss.
    /// </para>
    /// </summary>
    private void PaintAnts(IDrawingContext ctx)
    {
        var lines = AntsInDips(_ants, DpiScale);
        if (lines.Length == 0)
            return;

        using var path = ctx.CreatePath();
        foreach (var line in lines)
        {
            var points = line.Points;
            if (points.Length < 2)
                continue;
            path.MoveTo(points[0].X, points[0].Y);
            for (int i = 1; i < points.Length; i++)
                path.LineTo(points[i].X, points[i].Y);
            if (line.IsClosed)
                path.CloseFigure();
        }

        float half = _ants.PatternLength / 2f;
        ctx.StrokePath(
            path,
            EditorMetrics.AntsDark,
            1f,
            DashStyle.Dash(AntsModel.DashLength, AntsModel.GapLength, _ants.DashOffset)
        );
        ctx.StrokePath(
            path,
            EditorMetrics.AntsLight,
            1f,
            DashStyle.Dash(AntsModel.DashLength, AntsModel.GapLength, _ants.DashOffset + half)
        );
    }

    /// <summary>
    /// The ants' screen geometry converted from PHYSICAL device pixels into DIPs — the unit
    /// <see cref="IDrawingContext"/> draws in. Separated from <see cref="PaintAnts"/> so the conversion
    /// can be asserted without a drawing context: v0.5's brush outline shipped this exact division
    /// missing, which was invisible at 100% display scaling and 25–50% wrong at 125% and 150%.
    /// </summary>
    internal static ImmutableArray<AntsPolyline> AntsInDips(AntsModel model, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!model.HasGeometry)
            return [];
        // Window.DpiScale is never zero in practice; dividing by one anyway puts every vertex at
        // infinity and takes the frame down, which is a worse answer than drawing unscaled.
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        if (scale == 1.0)
            return model.Screen;

        var converted = ImmutableArray.CreateBuilder<AntsPolyline>(model.Screen.Length);
        foreach (var line in model.Screen)
        {
            var points = ImmutableArray.CreateBuilder<Vector2>(line.Points.Length);
            foreach (var p in line.Points)
                points.Add(new Vector2((float)(p.X / scale), (float)(p.Y / scale)));
            converted.Add(new AntsPolyline(points.MoveToImmutable(), line.IsClosed));
        }
        return converted.MoveToImmutable();
    }

    /// <summary>
    /// Re-projects the ants for the arriving frame's selection and starts or stops the FX-06 continuous
    /// tick with it. The tick is gated on there being geometry at all: a document with no selection must
    /// not repaint at the scheduler's 8 ms cadence for an animation with nothing to animate.
    /// </summary>
    private void SyncAnts(SelectionOutline? outline)
    {
        if (_ants.Sync(outline, CurrentView))
        {
            Invalidate();
            ChromeInvalidated?.Invoke(this, EventArgs.Empty);
        }

        RefreshFrameTicks();
    }

    /// <summary>
    /// Starts or stops the FX-06 continuous tick from its two askers: the marching ants, and a
    /// tool with an animation of its own. Called from <see cref="SyncAnts"/>, which runs per
    /// frame, and again on a tool change — a tool swap raises no frame of its own, so without
    /// that second call the type tool's caret would blink only over a document that also happened
    /// to have a selection up.
    /// </summary>
    internal void RefreshFrameTicks()
    {
        bool wanted = _ants.HasGeometry || Driver?.WantsFrameTicks == true;
        // Only on a transition. This is reached from InvalidateOverlay, which the brush already
        // calls on every hover move, and StartFrameTicks walks up for an owner window when it has
        // no cached one.
        if (wanted == _frameTicksWanted)
            return;
        _frameTicksWanted = wanted;
        if (wanted)
            StartFrameTicks();
        else
            StopFrameTicks();
    }

    private bool _frameTicksWanted;

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        // NOT gated on the ants: a tool can animate over a document with no selection at all.
        Driver?.OnFrameTick(deltaMs);
        if (!_ants.HasGeometry || !ExtrasVisible)
            return;
        _ants.OnTick(deltaMs);
        Invalidate();
    }

    protected override void OnDisposing()
    {
        if (_workspace is { } workspace)
            workspace.PropertyChanged -= OnWorkspacePropertyChanged;
        _compareCapture = null;
        Release();
    }

    /// <summary>
    /// Creates the frame source on first call and re-specs it afterwards, at this control's current
    /// physical size.
    /// </summary>
    private void RespecViewport()
    {
        if (_workspace is not { } workspace)
            return;
        var size = PhysicalSize;
        if (size.Width <= 0 || size.Height <= 0)
            return;
        _specViewport = size;

        // Subscribed BEFORE the re-spec, whenever the source already exists. EnsureFrames' Update path
        // calls ViewportView.Update, which requests a full frame and has RenderDirector schedule a render
        // on the worker pool, so a pump created only after EnsureFrames returns leaves a window in which
        // that render can land unheard. ViewportFrameSource.OnFrame (Ports/EngineAdapters.cs) disposes an
        // unheard frame straight back to the pool — the slot survives, this used to strand it and retire
        // the viewport — but the frame's CONTENT is still gone and another render would have to be asked
        // for, so the ordering here is what turns "recovered eventually" into "never dropped at all".
        // Reachable on every switch BACK to a document that has been on screen before, because detaching
        // the workspace disposes the pump while the workspace keeps its frame source.
        if (_pump is null && workspace.Frames is { } existing)
            _pump = new ViewportFramePump(existing, ApplyFrame, PublishAnalysis, _post)
            {
                Analysis = _analysis,
                AnalyseOnForTest = _analyseOnForTest,
            };

        var frames = workspace.EnsureFrames(size, MonitorProfileId.Default);
        _framePx = workspace.View.ToViewportSpec(size, MonitorProfileId.Default).OutputPixels;
        _specView = workspace.View;
        _pump ??= new ViewportFramePump(frames, ApplyFrame, PublishAnalysis, _post)
        {
            Analysis = _analysis,
            AnalyseOnForTest = _analyseOnForTest,
        };
        // After the pump exists, so a before frame the capture asks for has a pump to arrive through.
        _compareCapture?.Invalidate();
    }

    /// <summary>D28: the framework keeps no CPU shadow copy, so lost content has to be re-rendered.</summary>
    internal void OnBitmapContentLost() => _workspace?.Frames?.RequestFullFrame();

    // UI thread, via the pump.
    /// <summary>
    /// Uploads a frame's pixels. True when the frame is now the shown picture, so a measurement of it describes what
    /// is on screen; false when it was withheld or could not be uploaded.
    /// </summary>
    private bool ApplyFrame(IFramePayload payload, RectI dirty)
    {
        // Before the bitmap branch below: the selection outline is independent of whether these pixels
        // could be uploaded, and a frame that returns early for a superseded spec still carries the
        // current selection. Syncing after those returns would leave the ants a frame behind whenever
        // an upload was skipped.
        SyncAnts(payload.Selection);

        // A withheld frame is the before picture, or may be: it is neither uploaded nor published, and it does not
        // promote _renderedView, since the bitmap still holds the after picture the pan offset is measured from. A
        // measurement of it would describe the before picture, so it does not count as shown.
        if (_compareCapture is { } capture && capture.Withhold(payload, _framePx, _specView))
            return false;

        if (_bitmap is not { } bitmap)
        {
            // A frame can land before the first paint has allocated a bitmap (OnPaintContent is the
            // only place that happens). There is nothing to upload into yet, but the engine has still
            // rendered _specView, and that is the state PendingPanOffset needs once a bitmap and real
            // content do exist — _bitmapFilled, untouched here, is what keeps this from ever reaching
            // an actual draw before then, so this cannot promote a blit of undefined bitmap memory.
            // No bitmap yet: this frame is still the current picture.
            _renderedView = _specView;
            CopyShownFrame(payload);
            return true;
        }

        var pixels = payload.PixelsBgra;
        if (UploadRegion(dirty, payload.Stride, pixels.Length, new SizeI(bitmap.Width, bitmap.Height)) is not { } rows)
        {
            // A superseded spec's frame: its pixels are never shown.
            return false;
        }

        // Whole rows rather than the dirty rect's columns: CopyFromMemory reads the span as beginning
        // at the destination rect's first pixel and demands stride x height bytes behind it, which a
        // right-hand sub-rect on the frame's last row cannot supply. The extra columns are this
        // viewport's current pixels — FramePool tracks staleness per buffer — so uploading them is free
        // of consequence beyond the bandwidth.
        try
        {
            bitmap.CopyFromMemory(
                pixels[(rows.Y * payload.Stride)..],
                payload.Stride,
                0,
                rows.Y,
                payload.Stride / 4,
                rows.Height
            );
        }
        catch (DrawingBackendException)
        {
            // A failed ID2D1Bitmap::CopyFromMemory (RetainedBitmap.cs:122 — the type's only throw site).
            // This runs on the UI thread from the pump's drain, so an escape here leaves the message
            // loop, not just this upload. Skipping leaves the bitmap as it was and _bitmapFilled
            // untouched, so a never-filled bitmap still paints as checkerboard rather than garbage.
            // Counted as shown, as before; the next frame re-measures.
            return true;
        }

        _bitmapFilled = true;
        CopyShownFrame(payload);
        // Promoted here rather than at spec time: until pixels actually arrive, the bitmap still holds
        // the PREVIOUS view's content, and offsetting against the newer view would shift the wrong image.
        _renderedView = _specView;
        Invalidate();
        return true;
    }

    /// <summary>
    /// The part of <paramref name="dirty"/> a frame can actually supply, or null when the frame cannot
    /// be uploaded into the bitmap at all.
    ///
    /// <para>
    /// The dirt is clipped to the frame's own extent because <see cref="ViewportFramePump"/> unions the
    /// dirt of every payload it displaces, and those can come from a superseded spec with a larger
    /// output. On open, the first spec's full-viewport frame and the fitted spec's smaller one can both
    /// land before one drain, pairing the newest payload with dirt it has no pixels for. That pairing
    /// used to be refused outright, which discarded the new document's only full frame and left the
    /// canvas on its checkerboard. Every pixel of the newest payload is current (FramePool tracks
    /// staleness per buffer), so its whole extent is safe to upload.
    /// </para>
    /// </summary>
    internal static RectI? UploadRegion(RectI dirty, int stride, int pixelBytes, SizeI bitmap)
    {
        var rowPixels = stride / 4;
        if (rowPixels <= 0)
            return null;
        var rows = RectI.Intersect(dirty, new RectI(0, 0, rowPixels, pixelBytes / stride));
        if (rows.IsEmpty)
            return null;
        // A frame larger than the bitmap belongs to a superseded spec; the re-spec asked for a full one.
        if (rowPixels > bitmap.Width || rows.Bottom > bitmap.Height)
            return null;
        return rows;
    }

    /// <summary>
    /// Spec §7.1: the surround fills the viewport, then the checkerboard fills the document rectangle only; the frame
    /// blitted over it shows the checkerboard through transparent pixels. The squares stay anchored to the control,
    /// not the document, so the pattern does not swim as the picture pans.
    /// </summary>
    private void PaintBackdrop(IDrawingContext ctx, Rectangle area)
    {
        if (area.Width <= 0 || area.Height <= 0)
            return;
        var options = ViewOptions?.Invoke() ?? DefaultViewOptions;
        ctx.FillRectangle(area.X, area.Y, area.Width, area.Height, SurroundColor(options, Tokens));
        if (DocumentRect(area) is not { } document)
            return;
        var (baseTone, alternate) = CheckerColors(Tokens);
        PaintCheckerboard(ctx, area, document, CheckerSquarePx(options.CheckerSize) / DpiScale, baseTone, alternate);
    }

    /// <summary>
    /// The document's rectangle in DIPs, clipped to <paramref name="area"/>; null with no document or none of it in
    /// view. From the current view, which is where the pan offset puts the bitmap. Each edge is a
    /// <see cref="DeviceEdge"/>, so the frame's clip, the checkerboard and the surround hit test share it exactly.
    /// </summary>
    private (float X, float Y, float Width, float Height)? DocumentRect(Rectangle area)
    {
        if (_workspace is not { } workspace)
            return null;
        var view = workspace.View;
        var size = workspace.Surface.CanvasSize;
        double dpi = DpiScale;
        var topLeft = view.DocumentToScreen(new PointD(0, 0));
        var bottomRight = view.DocumentToScreen(new PointD(size.Width, size.Height));
        float left = MathF.Max(area.X, area.X + (float)(DeviceEdge(topLeft.X) / dpi));
        float top = MathF.Max(area.Y, area.Y + (float)(DeviceEdge(topLeft.Y) / dpi));
        float right = MathF.Min(area.X + area.Width, area.X + (float)(DeviceEdge(bottomRight.X) / dpi));
        float bottom = MathF.Min(area.Y + area.Height, area.Y + (float)(DeviceEdge(bottomRight.Y) / dpi));
        return right > left && bottom > top ? (left, top, right - left, bottom - top) : null;
    }

    /// <summary>
    /// The document's checkerboard, its squares anchored to <paramref name="area"/>'s corner. One fill: a context that
    /// can tile draws it as a pattern, any other square by square, in the pattern the canvas has always painted.
    /// </summary>
    internal static void PaintCheckerboard(
        IDrawingContext ctx,
        Rectangle area,
        (float X, float Y, float Width, float Height) document,
        float square,
        Color baseTone,
        Color alternate
    ) =>
        ctx.FillCheckerboard(
            document.X,
            document.Y,
            document.Width,
            document.Height,
            area.X,
            area.Y,
            square,
            baseTone,
            alternate
        );

    /// <summary>The surround for a setting (spec §7.1); Follow theme is the theme's sunken surface.</summary>
    internal static Color SurroundColor(ViewSettings view, ThemeTokens tokens) =>
        view.Surround switch
        {
            CanvasSurround.Black => new Color(0x00, 0x00, 0x00),
            CanvasSurround.DarkGrey => new Color(0x28, 0x28, 0x28),
            CanvasSurround.MediumGrey => new Color(0x80, 0x80, 0x80),
            CanvasSurround.LightGrey => new Color(0xC8, 0xC8, 0xC8),
            CanvasSurround.Custom => new Color(view.CustomSurroundR, view.CustomSurroundG, view.CustomSurroundB),
            _ => tokens.SurfaceSunken,
        };

    /// <summary>
    /// The checkerboard's two tones (spec §7.1): two adjacent surface steps of the theme, so its squares are dark in a
    /// dark theme and light in a light one, and never louder than the chrome around them.
    /// </summary>
    internal static (Color Base, Color Alternate) CheckerColors(ThemeTokens tokens) => (tokens.Surface3, tokens.Surface2);

    /// <summary>The checker square's side in device pixels (spec §7.1).</summary>
    internal static int CheckerSquarePx(CheckerSize size) =>
        size switch
        {
            CheckerSize.Small => 4, // metrics-exempt: device pixels, divided by DpiScale where it is painted
            CheckerSize.Large => 16, // metrics-exempt: device pixels, divided by DpiScale where it is painted
            _ => 8, // metrics-exempt: device pixels, divided by DpiScale where it is painted
        };

    private (int X, int Y)? _hoverLocal;

    private void Release()
    {
        ClearAnalysis();
        _hoverLocal = null;
        SetHover(null);
        _pump?.Dispose();
        _pump = null;
        _framePx = default;
        _specView = null;
        _renderedView = null;
        _presentedCopy = null;
        _clipImage = null;
        _beforeImage = null;
        _specViewport = default;
        ReleaseBitmap();
        ReleaseBeforeBitmap();
        ReleaseClippingBitmap();
    }

    private void ReleaseBitmap()
    {
        if (_bitmap is not { } bitmap)
            return;
        bitmap.ContentLost -= OnBitmapContentLost;
        bitmap.Dispose();
        _bitmap = null;
        _bitmapFilled = false;
    }

    private float DpiScale
    {
        get
        {
            for (var ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
                if (ancestor is Window window)
                    return window.DpiScale;
            return 1f;
        }
    }

    /// <summary>The engine viewport in physical pixels: the whole canvas, or the right pane side by side.</summary>
    private SizeI PhysicalSize => CompareGeometry.Viewport;

    /// <summary>
    /// Live keyboard state. The framework carries modifiers on wheel events but not on
    /// OnMouseDown/Move/Up, while CanvasPointerEvent's Modifiers field expects them for every event.
    /// Nothing in v0.2 reads that field — no tool is wired (D37) — but populating it truthfully now
    /// costs eight lines and avoids a trap where v0.5's brush controllers would silently observe no
    /// modifier ever held. Nested so the name does not compete with a future editing-modifier concept.
    /// </summary>
    internal static partial class Modifiers
    {
        private const int VkShift = 0x10;
        private const int VkControl = 0x11;
        private const int VkMenu = 0x12;
        private const short Down = unchecked((short)0x8000);

        internal static KeyModifiers Current
        {
            get
            {
                var mods = KeyModifiers.None;
                if ((GetKeyState(VkControl) & Down) != 0)
                    mods |= KeyModifiers.Ctrl;
                if ((GetKeyState(VkShift) & Down) != 0)
                    mods |= KeyModifiers.Shift;
                if ((GetKeyState(VkMenu) & Down) != 0)
                    mods |= KeyModifiers.Alt;
                return mods;
            }
        }

        /// <summary>The real Space key state, which the temporary-pan latch is reconciled against.</summary>
        internal static bool IsSpaceDown() => (GetKeyState(SpaceKeyCode) & Down) != 0;

        [LibraryImport("user32.dll")]
        private static partial short GetKeyState(int nVirtKey);
    }
}
