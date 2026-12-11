using System.ComponentModel;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Develop;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The crop rect gesture and its overlay (FR-XFRM-01, doc 08 §Crop tool) — the largest new interactive
/// surface since the selection tools. Follows <see cref="MarqueeToolController"/>'s shape, a canvas
/// gesture with an overlay, rather than inventing a second one: <see cref="Activate"/> seeds the state
/// from the document, <see cref="PointerDown"/>/<see cref="PointerMove"/>/<see cref="PointerUp"/> drive a
/// LIVE rect (unlike the marquee's commit-on-release selection, <see cref="CropRect"/> is the current
/// value at every point in the gesture, with nothing async behind it yet), and <see cref="PaintOverlay"/>
/// draws chrome in the same DIP space the marquee's ants already use.
///
/// <para>
/// Straighten and commit/cancel live in this same class rather than a sibling one, each adding disjoint
/// members alongside the rect gesture.
/// </para>
/// </summary>
public sealed class CropToolController : IToolController, IDisposable
{
    /// <summary>Grab radius for a handle, in SCREEN pixels; converted to document units per gesture, exactly as <see cref="FreeTransformController"/>'s own handles are.</summary>
    private const double GrabRadiusScreenPx = 8.0;

    // Same two virtual-key codes, same names, as FreeTransformController's own Enter/Escape.
    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;

    private readonly CropOptionsViewModel _options;
    private readonly Action<string>? _report;

    /// <summary>
    /// Marshals an <see cref="Action"/> onto the UI thread, the same <c>postToUi</c> the workspace
    /// already threads through the report sink
    /// (<c>message =&gt; postToUi(...)</c>) and the recent-colour settle point
    /// (<c>() =&gt; postToUi(() =&gt; colorModel!.CommitRecent())</c>). Null in every test, which is exactly
    /// right there: nothing in xUnit posts to a message loop, so running the action inline is the
    /// correct stand-in, not a shortcut.
    /// </summary>
    private readonly Action<Action>? _postToUi;

    private ToolContext? _context;
    private RectD? _rect;
    private CropGestureMode _mode = CropGestureMode.None;
    private bool _drewNew;
    private TransformHandleId _handle = TransformHandleId.None;
    private PointD _anchor;
    private RectD _gestureStartRect;
    private PointD _straightenCurrent;
    private double _rotateStartDegrees;
    private const double StraightenMinScreenPx = 4.0;
    private SizeI? _frameCanvas;

    public CropToolController(
        ToolId id,
        CropOptionsViewModel options,
        Action<string>? report = null,
        Action<Action>? postToUi = null
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        Id = id;
        _options = options;
        _report = report;
        _postToUi = postToUi;
        // Live, not gesture-scoped: FR-XFRM-01's "changing the preset re-fits the rect" must fire even
        // with no pointer gesture in progress, so this subscribes for the controller's whole lifetime.
        // The options belong to the session (ToolSelection) and outlive this controller, so Dispose
        // unsubscribes.
        _options.PropertyChanged += OnOptionsChanged;
    }

    /// <summary>Stops following the session's crop options.</summary>
    public void Dispose() => _options.PropertyChanged -= OnOptionsChanged;

    public ToolId Id { get; }
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;

    public ToolCursor? CursorFor(KeyModifiers modifiers, CanvasViewState view, double dpiScale) => ToolCursors.Crop;

    public ToolOptionsViewModel? Options => _options;

    /// <summary>The crop rectangle in document coordinates, or null when no document is open.</summary>
    public RectD? CropRect => _rect;

    /// <summary>
    /// The rotation, in degrees, that straightens the most recent line dragged while
    /// <see cref="CropOptionsViewModel.StraightenMode"/> is on: the negation of that line's own angle
    /// above horizontal, taken modulo 180° first so a horizon dragged in either direction agrees with
    /// itself — a horizon is a line, not a vector. Zero until the first straighten drag. Travels to
    /// <see cref="CropCommand"/> alongside <see cref="CropRect"/>, which this gesture never touches: the
    /// engine rotates about the rect's own centre, which is what keeps the rect fixed in document
    /// coordinates through the rotation.
    /// </summary>
    public double StraightenDegrees { get; private set; }

    /// <inheritdoc cref="MarqueeToolController.LastOperation"/>
    public Task LastOperation { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Whether the rect no longer covers the whole canvas. This is the actual invariant
    /// <see cref="PointerDown"/>'s "inside moves it" rule needs, not "has some gesture happened": a
    /// history flag would stay false across <see cref="Refit"/> re-fitting the rect for a preset change
    /// with no pointer ever moving, so a person picking 16:9 and then dragging inside the resulting
    /// smaller frame would have that drag read as "outside the untouched default," replacing the frame
    /// they just chose with a fresh one from the press point instead of moving it. Stating it as "does
    /// the rect still cover everything" answers correctly regardless of what produced the current rect —
    /// a draw, a resize, a move, or a refit.
    /// </summary>
    public bool HasGesture => _rect is { } rect && CanvasSize() is { } canvas && !CoversWholeCanvas(rect, canvas);

    public bool PaintsOverlay => _rect is not null;

    /// <summary>The rect's size while one is being drawn or resized; a move or a straighten changes no size.</summary>
    public CanvasReadout? Readout =>
        (_mode is CropGestureMode.Resize || (_mode is CropGestureMode.DrawNew && _drewNew)) && _rect is { } rect
            ? CanvasReadout.ForSize(rect.Width, rect.Height, LengthUnits.Of(_context))
            : null;

    public void Activate(ToolContext context)
    {
        _context = context;
        var size = context.GetCanvasSize?.Invoke();
        // Unconditionally the whole canvas — never the current aspect preset's fit — so pressing Enter
        // immediately after activating is a no-op rather than a mystery.
        _rect = size is { } s ? new RectD(0, 0, s.Width, s.Height) : null;
        _frameCanvas = size;
        _mode = CropGestureMode.None;
        _handle = TransformHandleId.None;
        // A straighten angle measured against the PREVIOUS document has no meaning against this one;
        // leaving it non-zero would have CropCommand rotate a freshly opened picture by an angle nobody
        // dragged on it.
        StraightenDegrees = 0.0;
    }

    public void Deactivate()
    {
        _rect = null;
        _mode = CropGestureMode.None;
        _handle = TransformHandleId.None;
        StraightenDegrees = 0.0;
        // Before _context is dropped, and for MarqueeToolController.Deactivate's reason: a tool switch
        // repaints nothing by itself, so the frame and its dimming just cleared above would stay over
        // the picture under whichever tool becomes active next.
        _context?.Invalidate?.Invoke();
        _context = null;
    }

    /// <summary>
    /// Puts the frame back over the whole canvas as it is now, abandoning any gesture and straighten angle. The
    /// workspace calls it whenever the history moves while this tool is active (spec §3.7), so Enter never crops a
    /// region sized for a canvas an undo, Image Size or Rotate Canvas has since replaced.
    /// </summary>
    public void ResetFrame()
    {
        _mode = CropGestureMode.None;
        _handle = TransformHandleId.None;
        StraightenDegrees = 0.0;
        _frameCanvas = CanvasSize();
        _rect = _frameCanvas is { } size ? new RectD(0, 0, size.Width, size.Height) : null;
        _context?.Invalidate?.Invoke();
    }

    /// <summary>True, after resetting, when the canvas is no longer the size the frame was built for.</summary>
    private bool ResetIfCanvasMoved()
    {
        if (CanvasSize() == _frameCanvas)
            return false;
        ResetFrame();
        return true;
    }

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _context is null)
            return;
        ResetIfCanvasMoved();

        if (_options.StraightenMode)
        {
            // A horizon line, not a rect edit: CropRect is left completely alone. The two travel to
            // CropCommand together, which rotates about the rect's OWN centre — that only keeps the rect
            // fixed in document coordinates if this gesture never touches it.
            _mode = CropGestureMode.Straighten;
            _anchor = e.Document;
            _straightenCurrent = e.Document;
            _rotateStartDegrees = StraightenDegrees;
            return;
        }

        if (_rect is not { } rect)
        {
            _report?.Invoke("Open a picture to crop.");
            return;
        }

        // Hit-test order matters: the eight handles sit ON the rect's boundary, so they must be tried
        // before "inside" or a corner drag would be read as a move.
        var handle = TransformHandles.HitTest(rect, e.Document, ToleranceDoc());
        // TransformHandles' rotate band (just outside a corner) is Free Transform's concept, not crop's —
        // crop has exactly three outcomes (handle, move, draw-new), never a rotate.
        if (handle == TransformHandleId.Rotate)
            handle = TransformHandleId.None;

        if (handle != TransformHandleId.None)
        {
            _mode = CropGestureMode.Resize;
            _handle = handle;
            _gestureStartRect = rect;
            return;
        }

        if (HasGesture && Contains(rect, e.Document))
        {
            _mode = CropGestureMode.Move;
            _anchor = e.Document;
            _gestureStartRect = rect;
            return;
        }

        // Outside a frame someone has set, a drag turns it, as Develop's crop does (D140); a frame that still
        // covers the canvas has no outside on the canvas, so a press there draws a new one.
        if (HasGesture)
        {
            _mode = CropGestureMode.Rotate;
            _anchor = e.Document;
            _gestureStartRect = rect;
            _rotateStartDegrees = StraightenDegrees;
            return;
        }

        _drewNew = false;
        _mode = CropGestureMode.DrawNew;
        _anchor = e.Document;
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (_mode == CropGestureMode.None || CanvasSize() is not { } canvas)
            return;

        switch (_mode)
        {
            case CropGestureMode.DrawNew:
                _rect = DrawNewRect(_anchor, e.Document, EffectiveRatio(), canvas);
                _drewNew = true;
                break;
            case CropGestureMode.Move:
                _rect = ClampMove(MoveRect(_gestureStartRect, _anchor, e.Document), canvas);
                break;
            case CropGestureMode.Resize:
                _rect = ResizeRect(_gestureStartRect, _handle, e.Document, EffectiveRatio(), canvas);
                break;
            case CropGestureMode.Straighten:
                _straightenCurrent = e.Document;
                // A press that has not travelled is a click, and a click levels nothing (A27).
                StraightenDegrees =
                    Distance(_anchor, e.Document) * ViewScale() < StraightenMinScreenPx
                        ? _rotateStartDegrees
                        : StraightenAngleDegrees(_anchor, _straightenCurrent);
                break;
            case CropGestureMode.Rotate:
                var centre = new PointD(
                    _gestureStartRect.X + (_gestureStartRect.Width / 2),
                    _gestureStartRect.Y + (_gestureStartRect.Height / 2)
                );
                StraightenDegrees = CropFrameMath.DragAngle(_rotateStartDegrees, centre, _anchor, e.Document);
                break;
        }
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        if (e.Button != PointerButton.Left || _mode == CropGestureMode.None)
            return;
        // Re-applies the same math the last PointerMove already used, so an Up that arrives at a
        // different point than the preceding Move (a coalesced or synthetic event) still lands correctly.
        PointerMove(e);
        _mode = CropGestureMode.None;
        _handle = TransformHandleId.None;
        // The canvas invalidates on the moves IT dispatches, not on the re-run above, so a rect
        // finalized at a different point than the last painted move would stay drawn where it no
        // longer is — the same release-time repaint MarqueeToolController.PointerUp already makes.
        _context?.Invalidate?.Invoke();
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.For(Id, modifiers);

    /// <summary>
    /// Enter commits the current rect (plus any straighten angle) through <see cref="CropCommand"/>;
    /// Escape is two-stage — out of straighten mode first, and only on a SEPARATE, later press (with
    /// straighten already off) out of the rect gesture itself. Both mirror
    /// <see cref="LassoToolController.HandleKey"/>'s own discipline of claiming a key only when there is
    /// actually something live to act on, rather than swallowing it unconditionally.
    /// </summary>
    public bool HandleKey(in KeyChord chord)
    {
        if (chord is not { Ctrl: false, Shift: false, Alt: false })
            return false;
        return chord.KeyCode switch
        {
            VkEscape => HandleEscape(),
            VkReturn => HandleEnter(),
            _ => false,
        };
    }

    private bool HandleEscape()
    {
        if (_options.StraightenMode)
        {
            _options.StraightenMode = false;
            // A live straighten drag (button still down) is interrupted here too, not just the option:
            // PointerMove switches on _mode, not on StraightenMode, so leaving _mode at Straighten would
            // have the very next move keep overwriting StraightenDegrees after Escape just said "stop."
            if (_mode == CropGestureMode.Straighten)
                _mode = CropGestureMode.None;
            // A key press, not a pointer move: CanvasControl only invalidates a tool's overlay on the
            // latter, so the straighten line just cleared above would stay on screen otherwise.
            _context?.Invalidate?.Invoke();
            return true;
        }
        // StraightenDegrees is checked here too, not just _mode/HasGesture: dragging a horizon never
        // touches CropRect (by design — see StraightenDegrees' own doc comment), so the everyday
        // straighten-then-release sequence leaves _mode back at None and the rect still covering the
        // whole canvas. Without this, a SECOND Escape (straighten already off) would see nothing live
        // and decline, leaving a nonzero angle with no way to abandon it short of committing and undoing.
        if (_mode == CropGestureMode.None && !HasGesture && StraightenDegrees == 0.0)
            return false;

        _mode = CropGestureMode.None;
        _handle = TransformHandleId.None;
        StraightenDegrees = 0.0;
        if (CanvasSize() is { } size)
            _rect = new RectD(0, 0, size.Width, size.Height);
        // Same reasoning as the branch above: the rect (and the dimming that comes with it) just reset
        // from a key press, which the canvas would not otherwise repaint for.
        _context?.Invalidate?.Invoke();
        return true;
    }

    /// <summary>
    /// A zero-area rect — <see cref="MarqueeToolController"/>'s own mis-click, a press and release with
    /// no drag between them — issues nothing: <see cref="CropCommand"/> would only refuse it anyway (its
    /// own EmptyTarget check on the snapped rect), so this short-circuits before ever reaching
    /// <see cref="ToolContext.GetEdit"/>.
    /// </summary>
    private bool HandleEnter()
    {
        // A frame from before the canvas changed size describes a region that no longer exists.
        if (ResetIfCanvasMoved())
            return true;
        if (_rect is not { } rect || rect.Width <= 0 || rect.Height <= 0)
            return false;
        if (_context?.GetEdit?.Invoke() is not { } edit)
            return false;

        var command = new CropCommand(rect, StraightenDegrees, _options.DeleteCroppedPixels, ResampleFilter.Bicubic);
        LastOperation = CommitAsync(edit, command);
        return true;
    }

    /// <summary>
    /// A refusal comes back as <see cref="CommandResult.Failure"/> — <see cref="ILayerEditPort.ExecuteAsync"/>'s
    /// own contract for a REJECTED command — never a thrown exception, so there is no exception handling
    /// for that path specifically. The write itself can still fault (an unexpected exception, or
    /// cancellation racing the write gate), which is a different failure and does need a catch: without
    /// one it would surface only at <see cref="TaskScheduler.UnobservedTaskException"/> on a later GC —
    /// logged, never shown — exactly the hazard <see cref="MarqueeToolController"/>'s own
    /// <c>ApplyAsync</c> (and <see cref="LassoToolController"/>'s, and <see cref="WandToolController"/>'s)
    /// already guard against.
    /// </summary>
    private async Task CommitAsync(ILayerEditPort edit, CropCommand command)
    {
        try
        {
            var result = await edit.ExecuteAsync(command);
            if (!result.Succeeded)
            {
                _report?.Invoke(result.Failure?.Message ?? "The crop could not be applied.");
                return;
            }

            // The state below is posted rather than written inline, because which thread this
            // continuation lands on must not matter: in the shipped app it already resumes on the UI
            // thread — the framework installs a SynchronizationContext over MessageLoop.BeginInvoke at
            // boot, measured by GuiVerify's ui-thread-context check — but the headless suite drives
            // commits with neither loop nor context, landing here on a pool thread while
            // PaintOverlay/RectFor/HasGesture read _rect on the UI thread. Posting (the same route
            // ShellWindowBuilder's report sink and recent-colour settle point take) is correct in both.
            if (_postToUi is { } post)
                post(ResetAfterCommit);
            else
                ResetAfterCommit();
        }
        catch (Exception ex)
        {
            _report?.Invoke(ex.Message);
        }
    }

    /// <summary>
    /// Stay active on the JUST-CROPPED document rather than freeze on the pre-crop rect: CanvasSize() is
    /// read live, never cached, and by now already reports the new, smaller canvas — leaving the old
    /// rect in place would offer a crop sized for a canvas that no longer exists on the very next Enter.
    /// </summary>
    // This runs from a posted continuation, so the post-crop recomposite may already have painted a
    // frame carrying the OLD rect over the new, smaller canvas; nothing would repaint it away.
    private void ResetAfterCommit() => ResetFrame();

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        if (RectFor(view, dpiScale) is not { } rect || CanvasSize() is not { } canvasSize)
            return;
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        var canvas = CropFrameOverlay.Project(new RectD(0, 0, canvasSize.Width, canvasSize.Height), view, scale);

        CropFrameOverlay.Paint(dc, canvas, rect);

        if (StraightenLineFor(view, dpiScale) is { } line)
            CropFrameOverlay.DrawStraightenLine(dc, line.Start, line.End);
    }

    /// <summary>
    /// The crop rect in DIPs — the unit <see cref="IDrawingContext"/> draws in — or null when no
    /// document is open. Kept separate from <see cref="PaintOverlay"/> so the projection can be asserted
    /// without a drawing context, exactly as <see cref="MarqueeToolController.BandFor"/> is.
    /// </summary>
    public RectD? RectFor(CanvasViewState view, double dpiScale)
    {
        if (_rect is not { } rect)
            return null;
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        return CropFrameOverlay.Project(rect, view, scale);
    }

    /// <summary>
    /// The straighten line's two endpoints in DIPs, or null when no straighten drag is live. Kept
    /// separate from <see cref="PaintOverlay"/> for the same reason <see cref="RectFor"/> is.
    /// </summary>
    public (PointD Start, PointD End)? StraightenLineFor(CanvasViewState view, double dpiScale)
    {
        if (_mode != CropGestureMode.Straighten)
            return null;
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        return (
            CropFrameOverlay.ProjectPoint(_anchor, view, scale),
            CropFrameOverlay.ProjectPoint(_straightenCurrent, view, scale)
        );
    }

    /// <summary>
    /// Read through <see cref="_context"/> on every call rather than cached at <see cref="Activate"/>:
    /// the canvas can change size on the SAME document — the crop commit and the resize commands both do
    /// this — with no re-activation to refresh a cached copy. Only the initial rect's seed value is a
    /// one-time read; every later use (clamping, <see cref="AspectPreset.Original"/>'s ratio, the
    /// overlay's dim region) must see the CURRENT canvas, not the one that was current when this tool was
    /// last activated.
    /// </summary>
    private SizeI? CanvasSize() => _context?.GetCanvasSize?.Invoke();

    private double ToleranceDoc()
    {
        double scale = _context?.GetView().Scale ?? 1.0;
        return GrabRadiusScreenPx / (scale > 0 ? scale : 1.0);
    }

    /// <summary>
    /// <see cref="AspectPreset.Original"/> resolves against the ACTIVE document's own ratio —
    /// <see cref="CropOptionsViewModel.RatioFor"/> cannot do this itself, by its own design (it has no
    /// idea which document is open), so this controller is where that resolution belongs.
    /// </summary>
    private double? EffectiveRatio()
    {
        if (_options.Preset == AspectPreset.Original)
            return CanvasSize() is { Height: > 0 } size ? Oriented((double)size.Width / size.Height) : null;
        return _options.RatioFor(_options.Preset);
    }

    private double Oriented(double ratio) => _options.Portrait ? 1 / ratio : ratio;

    private void OnOptionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (
            e.PropertyName
            is not (
                nameof(CropOptionsViewModel.Preset)
                or nameof(CropOptionsViewModel.Portrait)
                or nameof(CropOptionsViewModel.CustomWidth)
                or nameof(CropOptionsViewModel.CustomHeight)
            )
        )
            return;
        Refit();
    }

    private void Refit()
    {
        if (_rect is not { } rect || CanvasSize() is not { } canvas)
            return;
        if (EffectiveRatio() is not { } ratio || ratio <= 0)
            return;
        _rect = FitToRatio(rect, ratio, canvas);
        // The options bar's own combo box drives this, not a canvas pointer move, so nothing else would
        // repaint the rect that just changed.
        _context?.Invalidate?.Invoke();
    }

    private double ViewScale() => _context?.GetView().Scale is { } scale and > 0 ? scale : 1.0;

    private static double Distance(PointD a, PointD b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));

    private static bool Contains(RectD rect, PointD p) =>
        p.X >= rect.X && p.X <= rect.X + rect.Width && p.Y >= rect.Y && p.Y <= rect.Y + rect.Height;

    private static bool CoversWholeCanvas(RectD rect, SizeI canvas) =>
        rect.X <= 0 && rect.Y <= 0 && rect.X + rect.Width >= canvas.Width && rect.Y + rect.Height >= canvas.Height;

    private static bool IsCorner(TransformHandleId handle) =>
        handle
            is TransformHandleId.TopLeft
                or TransformHandleId.TopRight
                or TransformHandleId.BottomRight
                or TransformHandleId.BottomLeft;

    // ---- pure gesture geometry, kept static so every case is assertable without a drawing context ----

    private static RectD DrawNewRect(PointD anchor, PointD current, double? ratio, SizeI canvas)
    {
        double dx = current.X - anchor.X;
        double dy = current.Y - anchor.Y;
        if (ratio is not { } r || r <= 0)
            return ClampToCanvas(
                new RectD(Math.Min(anchor.X, anchor.X + dx), Math.Min(anchor.Y, anchor.Y + dy), Math.Abs(dx), Math.Abs(dy)),
                canvas
            );

        var (w, h) = FitSize(Math.Abs(dx), Math.Abs(dy), r);
        // The anchor sits at whichever corner of the result the drag's own direction puts it at: 1 (the
        // far edge) when the drag ran negative on that axis, 0 (this edge) otherwise.
        double normX = dx < 0 ? 1.0 : 0.0;
        double normY = dy < 0 ? 1.0 : 0.0;
        return ClampRatioPreserving(anchor, normX, normY, w, h, canvas);
    }

    /// <summary>
    /// The sign convention this whole task turns on: a person drags ALONG something that should be
    /// horizontal, so the correction is the NEGATION of the line's own angle above horizontal (get this
    /// backwards and the picture tilts twice as far the wrong way). <paramref name="anchor"/> and
    /// <paramref name="current"/> are document points, Y DOWN, so <see cref="Math.Atan2(double, double)"/>
    /// on the raw (dy, dx) already matches this class's own coordinate convention — no flip needed. The
    /// angle is folded modulo 180° BEFORE negating (<see cref="NormalizeLineAngleDegrees"/>) because a
    /// horizon is a line, not a vector: dragging it the other way must give the same correction.
    /// </summary>
    private static double StraightenAngleDegrees(PointD anchor, PointD current)
    {
        double dx = current.X - anchor.X;
        double dy = current.Y - anchor.Y;
        double degrees = Math.Atan2(dy, dx) * (180.0 / Math.PI);
        return -NormalizeLineAngleDegrees(degrees);
    }

    /// <summary>
    /// Folds an angle from <see cref="Math.Atan2(double, double)"/>'s (-180°, 180°] range into
    /// (-90°, 90°]: a line looks identical rotated by a further 180°, so its two opposite drag directions
    /// — which land 180° apart before this runs — must normalise to the SAME representative angle.
    /// </summary>
    private static double NormalizeLineAngleDegrees(double degrees)
    {
        double normalized = degrees % 180.0;
        if (normalized > 90.0)
            normalized -= 180.0;
        else if (normalized <= -90.0)
            normalized += 180.0;
        return normalized;
    }

    private static RectD MoveRect(RectD start, PointD anchor, PointD current) =>
        new(start.X + (current.X - anchor.X), start.Y + (current.Y - anchor.Y), start.Width, start.Height);

    private static RectD ResizeRect(RectD old, TransformHandleId handle, PointD to, double? ratio, SizeI canvas)
    {
        var raw = UnconstrainedResize(old, handle, to);
        if (ratio is not { } r || r <= 0)
            return ClampToCanvas(raw, canvas);
        return IsCorner(handle)
            ? ResizeCornerToRatio(old, handle, raw, r, canvas)
            : ResizeEdgeToRatio(old, handle, raw, r, canvas);
    }

    /// <summary>
    /// Per-handle edge arithmetic that mirrors what <see cref="TransformHandles.MatrixFor"/> would
    /// produce for the same drag (pin the opposite corner or edge, move only what the handle touches),
    /// expressed directly on rect edges rather than through an affine matrix: a crop rect never rotates
    /// or skews, so there is nothing a general transform buys here that plain min/max arithmetic does not
    /// already give, more simply.
    /// </summary>
    private static RectD UnconstrainedResize(RectD old, TransformHandleId handle, PointD to)
    {
        double x0 = old.X,
            y0 = old.Y,
            x1 = old.X + old.Width,
            y1 = old.Y + old.Height;
        var (ex0, ey0, ex1, ey1) = handle switch
        {
            TransformHandleId.TopLeft => (to.X, to.Y, x1, y1),
            TransformHandleId.Top => (x0, to.Y, x1, y1),
            TransformHandleId.TopRight => (x0, to.Y, to.X, y1),
            TransformHandleId.Right => (x0, y0, to.X, y1),
            TransformHandleId.BottomRight => (x0, y0, to.X, to.Y),
            TransformHandleId.Bottom => (x0, y0, x1, to.Y),
            TransformHandleId.BottomLeft => (to.X, y0, x1, to.Y),
            TransformHandleId.Left => (to.X, y0, x1, y1),
            _ => (x0, y0, x1, y1),
        };
        return FromEdges(ex0, ey0, ex1, ey1);
    }

    /// <summary>
    /// A corner drives both axes at once, so there is no single "the other axis is free" answer the way
    /// an edge has; this takes whichever of the raw drag's two axes implies the larger rect (the same
    /// "larger extent wins" rule <see cref="MarqueeToolController.RectFor"/> uses for Shift's 1:1 case,
    /// generalised from a square to <paramref name="ratio"/>), then clamps about the corner OPPOSITE the
    /// one dragged — the point a scale from this handle always holds fixed.
    /// </summary>
    private static RectD ResizeCornerToRatio(RectD old, TransformHandleId handle, RectD raw, double ratio, SizeI canvas)
    {
        var (w, h) = FitSize(raw.Width, raw.Height, ratio);
        double oldX0 = old.X,
            oldY0 = old.Y,
            oldX1 = old.X + old.Width,
            oldY1 = old.Y + old.Height;
        return handle switch
        {
            TransformHandleId.TopLeft => ClampRatioPreserving(new PointD(oldX1, oldY1), 1, 1, w, h, canvas),
            TransformHandleId.TopRight => ClampRatioPreserving(new PointD(oldX0, oldY1), 0, 1, w, h, canvas),
            TransformHandleId.BottomRight => ClampRatioPreserving(new PointD(oldX0, oldY0), 0, 0, w, h, canvas),
            TransformHandleId.BottomLeft => ClampRatioPreserving(new PointD(oldX1, oldY0), 1, 0, w, h, canvas),
            _ => raw,
        };
    }

    /// <summary>
    /// An edge handle drives exactly one axis (<see cref="TransformHandles.MatrixFor"/>'s own comment:
    /// "leaving the factor at 1 is what makes an edge handle scale one axis only"); with a ratio active,
    /// the driven axis is taken verbatim from the drag and the FREE axis — the one this handle never
    /// touches — is derived from it, centred on the old rect's own mid-line since nothing in the gesture
    /// says which side it should grow toward.
    /// </summary>
    private static RectD ResizeEdgeToRatio(RectD old, TransformHandleId handle, RectD raw, double ratio, SizeI canvas)
    {
        double cx = old.X + (old.Width / 2);
        double cy = old.Y + (old.Height / 2);
        switch (handle)
        {
            case TransformHandleId.Top:
            {
                double h = raw.Height,
                    w = h * ratio;
                return ClampRatioPreserving(new PointD(cx, old.Y + old.Height), 0.5, 1, w, h, canvas);
            }
            case TransformHandleId.Bottom:
            {
                double h = raw.Height,
                    w = h * ratio;
                return ClampRatioPreserving(new PointD(cx, old.Y), 0.5, 0, w, h, canvas);
            }
            case TransformHandleId.Left:
            {
                double w = raw.Width,
                    h = w / ratio;
                return ClampRatioPreserving(new PointD(old.X + old.Width, cy), 1, 0.5, w, h, canvas);
            }
            case TransformHandleId.Right:
            {
                double w = raw.Width,
                    h = w / ratio;
                return ClampRatioPreserving(new PointD(old.X, cy), 0, 0.5, w, h, canvas);
            }
            default:
                return raw;
        }
    }

    /// <summary>Re-fits <paramref name="rect"/> to <paramref name="ratio"/> about its OWN centre: the largest same-ratio rect that fits inside it. Still routed through <see cref="ClampRatioPreserving"/> (centred, norm 0.5/0.5) rather than assumed safe, even though a rect already inside the canvas cannot be pushed back out by shrinking toward its own centre — one clamp path for every ratio-constrained rect, rather than a second one this call site alone would need to be trusted not to need.</summary>
    private static RectD FitToRatio(RectD rect, double ratio, SizeI canvas)
    {
        double cx = rect.X + (rect.Width / 2);
        double cy = rect.Y + (rect.Height / 2);
        var (w, h) = ratio > rect.Width / rect.Height ? (rect.Width, rect.Width / ratio) : (rect.Height * ratio, rect.Height);
        return ClampRatioPreserving(new PointD(cx, cy), 0.5, 0.5, w, h, canvas);
    }

    /// <summary>The larger of the two candidate sizes wins, so the result always contains at least one of the raw drag's own axes — see the callers' remarks for why that matters for a corner.</summary>
    private static (double W, double H) FitSize(double w, double h, double ratio) =>
        w >= h * ratio ? (w, w / ratio) : (h * ratio, h);

    private static RectD FromEdges(double x0, double y0, double x1, double y1) =>
        new(Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0), Math.Abs(y1 - y0));

    /// <summary>Trims to fit the canvas, which is the right clamp for a RATIO-FREE rect whose width and height may change independently (an unconstrained draw or resize) — never for a ratio-constrained one, where intersecting changes width and height independently and breaks whatever ratio a preset enforced. <see cref="ClampRatioPreserving"/> is that case; <see cref="ClampMove"/> is the third, for a rect whose size must not change at all.</summary>
    private static RectD ClampToCanvas(RectD rect, SizeI canvas)
    {
        double x0 = Math.Max(rect.X, 0);
        double y0 = Math.Max(rect.Y, 0);
        double x1 = Math.Min(rect.X + rect.Width, canvas.Width);
        double y1 = Math.Min(rect.Y + rect.Height, canvas.Height);
        return new RectD(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
    }

    /// <summary>
    /// Clamps POSITION only, preserving size: sliding a rect against the canvas edge should stop it
    /// there, not shrink it, which is what <see cref="ClampToCanvas"/>'s intersection would do instead.
    /// </summary>
    private static RectD ClampMove(RectD rect, SizeI canvas)
    {
        double w = Math.Min(rect.Width, canvas.Width);
        double h = Math.Min(rect.Height, canvas.Height);
        double x = Math.Clamp(rect.X, 0, canvas.Width - w);
        double y = Math.Clamp(rect.Y, 0, canvas.Height - h);
        return new RectD(x, y, w, h);
    }

    /// <summary>
    /// Shrinks (never grows) a <paramref name="w"/>×<paramref name="h"/> rect to fit the canvas, keeping
    /// <paramref name="pivot"/> at its normalised position (<paramref name="normX"/>, <paramref name="normY"/>)
    /// within the rect — 0 pins that edge to the pivot, 1 pins the OPPOSITE edge to it, 0.5 centres the
    /// pivot and lets the rect grow equally both ways — and scaling BOTH dimensions by the SAME factor,
    /// which is what keeps the width/height ratio intact. <see cref="ClampToCanvas"/>'s plain intersection
    /// cannot do this: it trims width and height independently, so a ratio-locked rect that reaches a
    /// canvas edge comes out a different shape than the preset asked for — and since a fresh rect starts
    /// flush against every edge (the whole-canvas default), reaching one is the everyday case here, not a
    /// rare one.
    /// </summary>
    private static RectD ClampRatioPreserving(PointD pivot, double normX, double normY, double w, double h, SizeI canvas)
    {
        double maxW = MaxExtentFromPivot(normX, pivot.X, canvas.Width);
        double maxH = MaxExtentFromPivot(normY, pivot.Y, canvas.Height);
        double scale = 1.0;
        if (w > 0 && maxW < w)
            scale = Math.Min(scale, maxW / w);
        if (h > 0 && maxH < h)
            scale = Math.Min(scale, maxH / h);
        scale = Math.Max(0, scale);
        w *= scale;
        h *= scale;
        return new RectD(pivot.X - (normX * w), pivot.Y - (normY * h), w, h);
    }

    /// <summary>
    /// How far a rect may extend from <paramref name="pivot"/> on one axis before it runs off the canvas,
    /// given where the pivot sits within the rect on that axis: 0 pins the near edge (room to grow is
    /// everything on the far side), 1 pins the far edge (room is everything on the near side), and
    /// anything between — in practice only 0.5, a centred pivot — has room in BOTH directions at once, so
    /// the tighter of the two sides governs and the usable span is twice that.
    /// </summary>
    private static double MaxExtentFromPivot(double norm, double pivot, double canvasExtent)
    {
        if (norm <= 0.0)
            return Math.Max(0, canvasExtent - pivot);
        if (norm >= 1.0)
            return Math.Max(0, pivot);
        return Math.Max(0, 2 * Math.Min(pivot, canvasExtent - pivot));
    }

    private enum CropGestureMode
    {
        None,
        DrawNew,
        Move,
        Resize,
        Straighten,
        Rotate,
    }
}
