using System.ComponentModel;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>How a transform gesture starts: Ctrl+T, or one of <c>Layer ▸ Transform</c>'s two quad modes.</summary>
public enum TransformStartMode
{
    Free,
    Distort,
    Perspective,
}

/// <summary>
/// Free Transform (FR-XFRM-05): a modal gesture entered with <c>Ctrl+T</c> rather than a rail tool,
/// which is where the requirement puts it.
///
/// <para>
/// It implements <see cref="IToolController"/> without being one of the rail's sixteen. That is not a
/// pun on the interface: while a transform is live it needs exactly what a tool needs — pointer events,
/// key presses and an overlay — and <see cref="CanvasControl"/> already routes all three. Handing it the
/// same shape means the canvas gains one nullable field rather than a second routing path.
/// </para>
/// </summary>
public sealed class FreeTransformController(
    Func<IDocumentTransformPort?> getTransform,
    Func<LayerId?> getTargetLayer,
    Func<IDocumentSelectionPort?> getSelection,
    Action<string>? report = null
) : IToolController, IGestureOptionsSource
{
    /// <summary>Whether Ctrl and Ctrl+Alt+Shift on a corner distort and pull perspective. The Distort and
    /// Perspective modes a menu command starts are not affected.</summary>
    public bool AllowQuadChords { get; init; } = true;

    /// <summary>Where a commit that failed is reported, for text that must stay on screen until read; falls back to the refusal sink.</summary>
    public Action<string>? ReportFailure { get; init; }

    /// <summary>The unit the move readout's X and Y are written in; pixels when the host supplies none.</summary>
    public Func<LengthUnits>? GetLengthUnits { get; init; }

    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;

    /// <summary>Grab radius for a handle, in SCREEN pixels; converted to document units per gesture.</summary>
    private const double GrabRadiusScreenPx = 8.0;

    /// <summary>How far a Perspective drag runs, in SCREEN pixels, before it chooses its axis.</summary>
    private const double PerspectiveAxisScreenPx = 4.0;

    private IGestureHandle? _gesture;
    private RectD _source;
    private TransformStartMode _mode;
    private bool _supportsPerspective;
    private bool _overSelection;
    private bool _reportedNoPerspective;
    private TransformHandleId _grabbed;
    private PointD _grabbedFrom;
    private QuadD _grabbedFrame;

    /// <summary>The press landed inside the frame and away from every handle: the drag moves the frame.</summary>
    private bool _movingInside;
    private PointD? _moveOffset;

    /// <summary>
    /// The axis the held Perspective drag chose, true for horizontal, null until it has run far enough to
    /// choose. Kept for the whole drag: deciding afresh on every move flipped the frame between two
    /// unrelated trapezoids whenever the pointer wobbled across 45 degrees.
    /// </summary>
    private bool? _perspectiveHorizontal;
    private Task? _pendingCommit;
    private TransformOptionsViewModel? _options;
    private bool _writingBack;
    private int _previewLevel;

    /// <summary>
    /// Every drag released so far, as one matrix in the document's frame.
    /// <see cref="IGestureHandle.UpdateMatrix"/> takes the total from the gesture's start, and
    /// <see cref="TransformHandles.MatrixFor"/> remembers nothing between calls, so a released drag has
    /// to be kept here — otherwise the second handle a person drags sends a matrix describing only
    /// itself, silently throwing the first drag away.
    /// </summary>
    private Matrix3x2D _settled = Matrix3x2D.Identity;

    /// <summary>
    /// The handle held now, in the SOURCE's own frame: the pointer is mapped back through
    /// <see cref="_settled"/> before <see cref="TransformHandles.MatrixFor"/> measures it, so an edge scales
    /// along the picture's own axis wherever earlier drags left it.
    /// </summary>
    private Matrix3x2D _live = Matrix3x2D.Identity;

    /// <summary>A rotation or a move held now, in the document's frame; a rotation turns about the frame's own centre.</summary>
    private Matrix3x2D _spin = Matrix3x2D.Identity;

    private bool _quadMode;
    private bool _quadSent;
    private QuadD _quad;

    /// <summary>
    /// <see cref="Matrix3x2D"/>'s <c>operator *</c> applies its right operand first
    /// ((a * b)·p == a·(b·p)): the held handle acts in source space, the released drags carry that into
    /// the document, and a held rotation turns the result.
    /// </summary>
    private Matrix3x2D Total => _spin * _settled * _live;

    public bool IsActive => _gesture is not null;

    /// <summary>True once the frame is a quad: after a Distort or Perspective drag, or from the start of either mode.</summary>
    public bool IsQuadMode => _quadMode;

    /// <summary>The frame where the picture is, in document space.</summary>
    public QuadD Frame => _quadMode ? _quad : TransformHandles.Apply(Total, TransformHandles.Corners(_source));

    /// <summary>
    /// Raised when the gesture stops being live — committed, cancelled, or torn down. The shell clears
    /// <c>CanvasControl.ActiveGesture</c> on it, which is what gives the rail's tool the canvas back. A
    /// controller that went inactive without saying so would leave every later click going to a
    /// transform that had already finished.
    /// </summary>
    public event Action? Ended;

    /// <summary>The untransformed bounds the gesture started from, valid only while <see cref="IsActive"/>.</summary>
    public RectD SourceBounds => _source;

    public ToolId Id => ToolId.Move;
    public CustomCursor? Cursor => null;
    public CursorType SystemCursor => CursorType.Cross;

    /// <summary>The numeric strip, live only while the gesture is (FR-XFRM-05).</summary>
    public ToolOptionsViewModel? Options => _options;

    /// <inheritdoc />
    public event EventHandler? OptionsChanged;

    /// <inheritdoc cref="MarqueeToolController.LastOperation"/>
    public Task LastOperation => _pendingCommit ?? Task.CompletedTask;

    public bool PaintsOverlay => IsActive;

    /// <summary>
    /// The angle while the rotate band is held, the extents as percentages of the source while a handle
    /// scales. Read from the options the drag has just written back, so the plate and the strip never
    /// disagree. Nothing in the four-corner modes, whose frame no longer has one width or angle.
    /// </summary>
    public CanvasReadout? Readout
    {
        get
        {
            if (IsActive && _movingInside)
                return _moveOffset is { } moved
                    ? CanvasReadout.ForOffset(moved.X, moved.Y, GetLengthUnits?.Invoke() ?? LengthUnits.Pixels)
                    : null;
            if (!IsActive || _options is not { } options || _quadMode || _grabbed is TransformHandleId.None)
                return null;
            if (_grabbed is TransformHandleId.Rotate)
                return new CanvasReadout([("Angle", CanvasReadout.FormatDegrees(options.AngleDegrees))]);
            return new CanvasReadout([
                ("W", PercentOf(options.Width, _source.Width)),
                ("H", PercentOf(options.Height, _source.Height)),
            ]);
        }
    }

    private static string PercentOf(double extent, double source) =>
        CanvasReadout.FormatPercent(source != 0 ? extent / source * 100.0 : 100.0, decimals: 1);

    /// <summary>The canvas's pyramid level at the gesture's start, for the engine's warm-up.</summary>
    public void SetPreviewLevel(int level) => _previewLevel = level;

    /// <summary>Whether <c>Edit ▸ Distort</c> and <c>Perspective</c> can start now.</summary>
    public bool CanStartPerspective() =>
        getTransform() is { } transform
        && getTargetLayer() is { } target
        && transform.SupportsPerspective(
            new TransformSpec { Target = target, SelectionPixels = getSelection()?.HasSelection ?? false }
        );

    public void Begin() => Begin(TransformStartMode.Free);

    /// <summary>
    /// Enter the gesture. While one is live, Distort or Perspective switches its mode in place, keeping
    /// what was already dragged, and Free is a no-op rather than an error: Document's generic
    /// BeginInteractive allows exactly one session at a time, so starting a second here could only ever
    /// be refused, and pressing Ctrl+T twice is something a person does.
    /// </summary>
    public void Begin(TransformStartMode mode)
    {
        if (IsActive)
        {
            if (mode == TransformStartMode.Free)
                return;
            if (_supportsPerspective)
                _mode = mode;
            else
                ExplainNoPerspective();
            return;
        }
        if (_pendingCommit is { IsCompleted: false })
        {
            report?.Invoke("Finishing the previous transform.");
            return;
        }
        _pendingCommit = null;

        if (getTransform() is not { } transform)
        {
            report?.Invoke("Open a picture to transform.");
            return;
        }
        if (getTargetLayer() is not { } target)
        {
            report?.Invoke("Select a layer to transform.");
            return;
        }

        var spec = new TransformSpec
        {
            Target = target,
            SelectionPixels = getSelection()?.HasSelection ?? false,
            StartAsPerspective = mode != TransformStartMode.Free,
            PreviewLevel = _previewLevel,
        };
        if (transform.TransformSourceBounds(spec) is not { } bounds)
        {
            report?.Invoke("There is nothing to transform on this layer.");
            return;
        }

        var start = transform.BeginTransform(spec);
        if (start.RefusalReason is { } reason)
        {
            report?.Invoke(reason);
            return;
        }
        _gesture = start.Handle;
        _supportsPerspective = start.SupportsPerspective;
        _overSelection = spec.SelectionPixels;
        _reportedNoPerspective = false;
        _mode = mode;
        _source = bounds;
        _grabbed = TransformHandleId.None;
        _settled = Matrix3x2D.Identity;
        _live = Matrix3x2D.Identity;
        _spin = Matrix3x2D.Identity;
        _quadMode = mode != TransformStartMode.Free;
        _quadSent = false;
        _quad = TransformHandles.Corners(bounds);
        _options = new TransformOptionsViewModel { IsNumericEntryEnabled = !_quadMode };
        _options.PropertyChanged += OnOptionsChanged;
        // The strip opens showing the layer's current position and size, not zeroes, so the numbers a
        // person edits start from where the picture actually is.
        WriteBack(Matrix3x2D.Identity);
        // Announced only after the write-back, so the strip is built over numbers that already describe
        // the layer rather than over the seven zeroes a fresh view-model starts at.
        OptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Activate(ToolContext context) { }

    public void Deactivate() => CancelGesture();

    public void PointerDown(in CanvasPointerEvent e)
    {
        if (!IsActive || e.Button != PointerButton.Left)
            return;
        _grabbedFrame = Frame;
        _grabbed = TransformHandles.HitTest(_grabbedFrame, e.Document, GrabRadius());
        _movingInside = _grabbed is TransformHandleId.None && TransformHandles.Contains(_grabbedFrame, e.Document);
        _moveOffset = null;
        _grabbedFrom = e.Document;
        _perspectiveHorizontal = null;
        _live = Matrix3x2D.Identity;
        _spin = Matrix3x2D.Identity;
    }

    public void PointerMove(in CanvasPointerEvent e)
    {
        if (!IsActive)
            return;
        var delta = new PointD(e.Document.X - _grabbedFrom.X, e.Document.Y - _grabbedFrom.Y);
        if (_movingInside)
        {
            _moveOffset = delta;
            if (_quadMode)
            {
                PushQuad(TransformHandles.Apply(Matrix3x2D.Translation(delta.X, delta.Y), _grabbedFrame));
                return;
            }
            _spin = Matrix3x2D.Translation(delta.X, delta.Y);
            Push(Total);
            return;
        }
        if (_grabbed is TransformHandleId.None)
            return;
        bool corner = TransformHandles.IsCorner(_grabbed);
        bool perspective =
            corner && (_mode == TransformStartMode.Perspective || (AllowQuadChords && IsPerspectiveChord(e.Modifiers)));
        bool distort =
            corner && !perspective && (_mode == TransformStartMode.Distort || (AllowQuadChords && IsDistortChord(e.Modifiers)));
        if ((perspective || distort) && !_supportsPerspective)
        {
            ExplainNoPerspective();
            perspective = distort = false;
        }

        if (perspective)
        {
            _perspectiveHorizontal ??= PerspectiveAxis(delta);
            if (_perspectiveHorizontal is { } horizontal)
                PushQuad(TransformHandles.Perspective(_grabbedFrame, _grabbed, delta, horizontal));
            return;
        }
        if (distort)
        {
            PushQuad(TransformHandles.Distort(_grabbedFrame, _grabbed, delta));
            return;
        }
        if (_quadMode)
        {
            PushQuad(TransformHandles.AffineDrag(_grabbedFrame, _grabbed, _grabbedFrom, e.Document, e.Modifiers));
            return;
        }

        if (_grabbed is TransformHandleId.Rotate)
        {
            _spin = TransformHandles.MatrixFor(
                TransformHandles.BoundsOf(_grabbedFrame),
                _grabbed,
                _grabbedFrom,
                e.Document,
                e.Modifiers
            );
        }
        else
        {
            if (!TryInvert(_settled, out var inverse))
                return;
            _live = TransformHandles.MatrixFor(
                _source,
                _grabbed,
                inverse.Transform(_grabbedFrom),
                inverse.Transform(e.Document),
                e.Modifiers
            );
        }
        Push(Total);
    }

    public void PointerUp(in CanvasPointerEvent e)
    {
        // The handle is released, but the gesture stays live: FR-XFRM-05 commits on Enter, not on
        // mouse-up, so a person can drag one handle, then another, then commit the lot as one step.
        // Banking the released drag here is what makes the next one add to it rather than replace it.
        if (!_quadMode)
            _settled = Total;
        _live = Matrix3x2D.Identity;
        _spin = Matrix3x2D.Identity;
        _grabbed = TransformHandleId.None;
        _movingInside = false;
    }

    public string HintFor(KeyModifiers modifiers) => ToolHints.Transform(modifiers);

    public bool HandleKey(in KeyChord chord)
    {
        if (!IsActive)
            return false;
        if (chord.KeyCode == VkReturn)
        {
            _ = Commit();
            return true;
        }
        if (chord is { KeyCode: VkEscape, Ctrl: false, Shift: false, Alt: false })
        {
            CancelGesture();
            return true;
        }
        return false;
    }

    /// <summary>The frame's four corners and eight handles, in DIPs. Null when no transform is live.</summary>
    public (IReadOnlyList<PointD> Frame, IReadOnlyList<PointD> Handles)? ChromeFor(CanvasViewState view, double dpiScale)
    {
        if (!IsActive)
            return null;
        double scale = dpiScale > 0 ? dpiScale : 1.0;
        PointD Dip(PointD document)
        {
            var screen = view.DocumentToScreen(document);
            return new PointD(screen.X / scale, screen.Y / scale);
        }
        var frame = Frame;
        var corners = new List<PointD>(4);
        foreach (var point in frame)
            corners.Add(Dip(point));
        var positions = TransformHandles.Positions(frame);
        var handles = new List<PointD>(TransformHandles.Scaling.Length);
        foreach (var id in TransformHandles.Scaling)
            handles.Add(Dip(positions[id]));
        return (corners, handles);
    }

    public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale)
    {
        if (ChromeFor(view, dpiScale) is not { } chrome)
            return;
        var (frame, handles) = chrome;
        var white = new Color(255, 255, 255);
        for (int i = 0; i < 4; i++)
        {
            var a = frame[i];
            var b = frame[(i + 1) % 4];
            CanvasChrome.DrawContrastLine(dc, (float)a.X, (float)a.Y, (float)b.X, (float)b.Y);
        }

        const float HandleSizeDip = 7f;
        foreach (var handle in handles)
        {
            float x = (float)(handle.X - (HandleSizeDip / 2));
            float y = (float)(handle.Y - (HandleSizeDip / 2));
            dc.FillRectangle(x, y, HandleSizeDip, HandleSizeDip, white);
            dc.DrawRectangle(x, y, HandleSizeDip, HandleSizeDip, new Color(0, 0, 0), 1f);
        }
    }

    private static bool IsDistortChord(KeyModifiers m) => m == KeyModifiers.Ctrl;

    private static bool IsPerspectiveChord(KeyModifiers m) => m == (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift);

    private static bool TryInvert(in Matrix3x2D settled, out Matrix3x2D inverse)
    {
        if (Math.Abs(settled.Determinant) < 1e-12)
        {
            inverse = Matrix3x2D.Identity;
            return false;
        }
        inverse = settled.Invert();
        return true;
    }

    private void ExplainNoPerspective()
    {
        if (_reportedNoPerspective)
            return;
        _reportedNoPerspective = true;
        report?.Invoke(
            _overSelection
                ? "Distort and Perspective work on a whole layer, not on a selection. Deselect to use them."
                : "Distort and Perspective work on raster layers and groups of them, not on this one."
        );
    }

    // A folded quad would tear the picture, and the engine drops it anyway; keeping the last valid frame
    // here keeps the frame and the picture in agreement.
    private void PushQuad(in QuadD quad)
    {
        if (!TransformGeometry.IsConvexQuad(quad))
            return;
        if (!_quadMode)
        {
            _quadMode = true;
            if (_options is not null)
                _options.IsNumericEntryEnabled = false;
            report?.Invoke("The numbers are off while the frame is a perspective shape.");
        }
        _quad = quad;
        _quadSent = true;
        _gesture?.UpdateCorners(quad);
    }

    private bool? PerspectiveAxis(PointD delta)
    {
        double threshold = PerspectiveAxisScreenPx / (_viewScale > 0 ? _viewScale : 1.0);
        if (Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) < threshold)
            return null;
        return Math.Abs(delta.X) >= Math.Abs(delta.Y);
    }

    private double GrabRadius()
    {
        // The grab radius is a SCREEN affordance — a person aims with the pointer, not with document
        // pixels — so it is divided by the zoom to reach document units. Without this, zooming in would
        // make the handles progressively harder to hit.
        double scale = _viewScale > 0 ? _viewScale : 1.0;
        return GrabRadiusScreenPx / scale;
    }

    private double _viewScale = 1.0;

    /// <summary>The canvas tells the gesture what zoom it is being driven at, for the grab radius.</summary>
    public void SetViewScale(double scale) => _viewScale = scale;

    internal double GrabRadiusForTest => GrabRadius();

    private void Push(in Matrix3x2D total)
    {
        _gesture?.UpdateMatrix(total);
        WriteBack(total);
    }

    /// <summary>
    /// Show a gesture's own numbers in the strip. The flag covers the WHOLE write-back rather than one
    /// property at a time, and <see cref="OnOptionsChanged"/> tests it at its own entry — the point where
    /// a typed value would start acting — because <see cref="TransformOptionsViewModel.ReadFrom"/> raises
    /// up to seven changes in a row. A handler that acted on the first of them would read six values
    /// still describing the previous matrix, compose that mixture, and push it into the gesture as
    /// though a person had asked for it.
    /// </summary>
    private void WriteBack(in Matrix3x2D total)
    {
        if (_options is null)
            return;
        _writingBack = true;
        try
        {
            _options.ReadFrom(_source, total);
        }
        finally
        {
            _writingBack = false;
        }
    }

    private void OnOptionsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_writingBack || !IsActive || _options is null || _quadMode)
            return;
        if (e.PropertyName == nameof(TransformOptionsViewModel.IsNumericEntryEnabled))
            return;
        // A typed value states the total, so it replaces every accumulator rather than adding to them,
        // and nothing is written back: the number is already on screen, in the field it was typed into.
        _settled = _options.Compose(_source);
        _live = Matrix3x2D.Identity;
        _spin = Matrix3x2D.Identity;
        _gesture?.UpdateMatrix(_settled);
    }

    private void ReleaseOptions()
    {
        if (_options is null)
            return;
        _options.PropertyChanged -= OnOptionsChanged;
        _options = null;
        OptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Enter, on request: applies the live transform and completes with whether the engine took it, the reason
    /// having been reported when it did not. True at once when no transform is live.
    /// </summary>
    public Task<bool> CommitLiveAsync() => IsActive ? Commit() : Task.FromResult(true);

    private Task<bool> Commit()
    {
        // A quad gesture no drag ever shaped has nothing to commit, and committing it would resample the
        // layer through an identity homography for nothing.
        if (_quadMode && !_quadSent)
        {
            CancelGesture();
            return Task.FromResult(true);
        }
        var gesture = _gesture;
        _gesture = null;
        _grabbed = TransformHandleId.None;
        _movingInside = false;
        ReleaseOptions();
        if (gesture is null)
            return Task.FromResult(true);
        var commit = CommitAsync(gesture);
        _pendingCommit = commit;
        Ended?.Invoke();
        return commit;
    }

    private async Task<bool> CommitAsync(IGestureHandle gesture)
    {
        try
        {
            var result = await gesture.CommitAsync();
            if (!result.Succeeded)
                (ReportFailure ?? report)?.Invoke(result.Failure?.Message ?? "The transform could not be applied.");
            return result.Succeeded;
        }
        catch (Exception ex)
        {
            (ReportFailure ?? report)?.Invoke(ex.Message);
            return false;
        }
        finally
        {
            gesture.Dispose();
        }
    }

    private void CancelGesture()
    {
        var gesture = _gesture;
        _gesture = null;
        _grabbed = TransformHandleId.None;
        _movingInside = false;
        ReleaseOptions();
        if (gesture is null)
            return;
        gesture.Cancel();
        gesture.Dispose();
        Ended?.Invoke();
    }
}
