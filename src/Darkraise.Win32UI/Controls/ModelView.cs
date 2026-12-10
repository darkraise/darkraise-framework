namespace Darkraise.Win32UI.Controls;

using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>What a <see cref="ModelView"/> shows.</summary>
public enum ModelViewState
{
    /// <summary>No model: the empty text.</summary>
    Empty,

    /// <summary>The model is being prepared for its renderer.</summary>
    Preparing,

    /// <summary>The model is drawn.</summary>
    Ready,

    /// <summary>The model could not be prepared or drawn: <see cref="ModelView.FailureText"/> says why.</summary>
    Failed,
}

/// <summary>
/// Shows one model through a turntable camera: a left drag orbits, a middle drag or a left drag with Shift pans, the
/// wheel zooms, a double click frames the model. It prepares the model and draws its frames off the UI thread, showing
/// the last finished frame meanwhile; while the camera moves a large model is drawn at a lower resolution, and the
/// view is drawn again at full resolution with supersampling once the camera stops.
/// </summary>
/// <remarks>
/// Keys while focused: the arrows orbit by 15°, Shift with an arrow pans, <c>+</c> and <c>-</c> zoom, <c>F</c> frames
/// the model keeping the direction, <c>Home</c> or <c>0</c> returns to the default view.
/// </remarks>
public class ModelView : Control, IFrameTickable
{
    private const int VkShift = 0x10;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int Vk0 = 0x30;
    private const int VkF = 0x46;
    private const int VkNumpad0 = 0x60;
    private const int VkAdd = 0x6B;
    private const int VkSubtract = 0x6D;
    private const int VkOemPlus = 0xBB;
    private const int VkOemMinus = 0xBD;

    private const int DefaultWidth = 320;
    private const int DefaultHeight = 240;

    // The camera counts as moving until this long after its last change.
    private const float SettleMs = 150f;
    private const float ZoomStep = 1.1f;
    private const float OrbitPerPixel = 0.01f;
    private const float KeyOrbit = 15 * MathF.PI / 180;
    private const float GizmoInset = 36f;
    private const float GizmoLength = 24f;

    private IModelRenderer _renderer = new SoftwareRenderer();
    private Model? _model;
    private Prepared? _prepared;
    private int _generation;
    private CancellationTokenSource? _preparing;
    private ModelViewState _state;
    private string _failureText = "";
    private string _emptyText = "";
    private ModelOrbit _orbit = ModelOrbit.Default(ModelBounds.Empty, 1f);
    private bool _viewPending;

    private RenderMode _mode;
    private bool _showGrid = true;
    private bool _showAxes = true;
    private Color? _backgroundColor;

    private bool _moving;
    private float _sinceMoveMs;
    private bool _rendering;
    private bool _renderAtRest;
    private bool _framePending;
    private CancellationTokenSource? _renderCancel;
    private byte[]? _frame;
    private int _frameWidth;
    private int _frameHeight;
    private bool _frameChanged;
    private bool _frameIsFull;
    private byte[]? _spare;

    private DragKind _drag;
    private int _dragX;
    private int _dragY;

    public ModelView()
    {
        UsesBoxModel = true;
        Focusable = true;
    }

    private enum DragKind
    {
        None,
        Orbit,
        Pan,
    }

    /// <summary>Raised when the camera changed.</summary>
    public event EventHandler? ViewChanged;

    /// <summary>Raised when a new frame is shown; <see cref="FrameIsFull"/> says whether it is a full one.</summary>
    public event EventHandler? FrameDrawn;

    /// <summary>
    /// Whether the frame shown was drawn with the camera at rest, at full resolution and supersampled, rather than
    /// to keep up with a moving camera.
    /// </summary>
    public bool FrameIsFull => _frame is not null && _frameIsFull;

    /// <summary>Raised when <see cref="State"/> changed.</summary>
    public event EventHandler? StateChanged;

    /// <summary>The renderer that prepares and draws the model; another one prepares the model again.</summary>
    public IModelRenderer Renderer
    {
        get => _renderer;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_renderer, value))
                return;
            _renderer = value;
            Prepare();
        }
    }

    /// <summary>The model shown, or null; a new model is prepared and shown at the default view.</summary>
    public Model? Model
    {
        get => _model;
        set
        {
            _model = value;
            _viewPending = true;
            Prepare();
        }
    }

    public ModelViewState State => _state;

    /// <summary>Why the model could not be shown, while <see cref="State"/> is <see cref="ModelViewState.Failed"/>.</summary>
    public string FailureText => _failureText;

    /// <summary>The prepared model's triangle count, or 0.</summary>
    public long TriangleCount => _prepared?.Model.TriangleCount ?? 0;

    /// <summary>What the renderer left out while preparing the model, and why.</summary>
    public ModelLoadReport PreparedReport => _prepared?.Model.Report ?? ModelLoadReport.Empty;

    /// <summary>The camera the view draws with.</summary>
    public ModelCamera Camera => _orbit.Camera;

    /// <summary>How surfaces are drawn.</summary>
    public RenderMode Mode
    {
        get => _mode;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_mode == value)
                return;
            _mode = value;
            RequestFrame();
        }
    }

    /// <summary>Whether a grid with the X and Z axes is drawn on the floor under the model.</summary>
    public bool ShowGrid
    {
        get => _showGrid;
        set
        {
            if (_showGrid == value)
                return;
            _showGrid = value;
            RequestFrame();
        }
    }

    /// <summary>Whether the orientation gizmo is drawn in the bottom-left corner.</summary>
    public bool ShowAxes
    {
        get => _showAxes;
        set
        {
            if (_showAxes == value)
                return;
            _showAxes = value;
            Invalidate();
        }
    }

    /// <summary>The colour behind the model; null for the theme's sunken surface.</summary>
    public Color? BackgroundColor
    {
        get => _backgroundColor;
        set
        {
            if (_backgroundColor == value)
                return;
            _backgroundColor = value;
            RequestFrame();
            Invalidate();
        }
    }

    /// <summary>The text shown while there is no model.</summary>
    public string EmptyText
    {
        get => _emptyText;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_emptyText == value)
                return;
            _emptyText = value;
            Invalidate();
        }
    }

    /// <summary>Returns to the default view of the model.</summary>
    public void ResetView() => ChangeView(ModelOrbit.Default(PreparedBounds, Aspect));

    /// <summary>Frames the model, keeping the direction it is seen from.</summary>
    public void FrameModel() => ChangeView(_orbit.Framed(PreparedBounds, Aspect));

    // ── Test seams ──

    internal Action<Action>? RunForTest { get; set; }
    internal Action<Action>? PostForTest { get; set; }
    internal Func<long, bool, RenderQuality>? QualityForTest { get; set; }

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    internal static (float X, float Y) GizmoOriginForTest(Rectangle contentArea) => GizmoOrigin(contentArea);

    internal IReadOnlyList<(string Label, float X, float Y)> GizmoForTest(Rectangle contentArea) =>
        [.. GizmoAxes(contentArea).Select(axis => (axis.Label, axis.X, axis.Y))];

    // ── Preparing ──

    private sealed class Prepared(IModelRenderer renderer, IPreparedModel model)
    {
        public IModelRenderer Renderer { get; } = renderer;
        public IPreparedModel Model { get; } = model;
        public int Renders { get; set; }
        public bool Retired { get; set; }
    }

    private ModelBounds PreparedBounds => _prepared?.Model.Bounds ?? ModelBounds.Empty;

    private void Prepare()
    {
        int generation = ++_generation;
        _preparing?.Cancel();
        _preparing = null;
        Retire();
        if (_model is not { } model)
        {
            SetState(ModelViewState.Empty);
            return;
        }

        SetState(ModelViewState.Preparing);
        IModelRenderer renderer = _renderer;
        var cancel = new CancellationTokenSource();
        _preparing = cancel;
        Run(() =>
        {
            IPreparedModel? prepared = null;
            Exception? failure = null;
            try
            {
                prepared = renderer.Prepare(model, cancel.Token);
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            Post(() => FinishPreparing(generation, renderer, prepared, failure, cancel));
        });
    }

    private void FinishPreparing(
        int generation,
        IModelRenderer renderer,
        IPreparedModel? prepared,
        Exception? failure,
        CancellationTokenSource cancel
    )
    {
        cancel.Dispose();
        if (generation != _generation || IsDisposed)
        {
            prepared?.Dispose();
            return;
        }

        _preparing = null;
        if (prepared is null)
        {
            _failureText = failure?.Message ?? "";
            SetState(ModelViewState.Failed);
            return;
        }

        _prepared = new Prepared(renderer, prepared);
        if (_viewPending)
            _orbit = ModelOrbit.Default(prepared.Bounds, Aspect);
        else
            _orbit = _orbit with { Radius = ModelOrbit.Default(prepared.Bounds, Aspect).Radius };
        _viewPending = false;
        SetState(ModelViewState.Ready);
        RequestFrame();
    }

    // The prepared model is disposed now, or once the frame drawing it ends.
    private void Retire()
    {
        _renderCancel?.Cancel();
        _frame = null;
        _spare = null;
        if (_prepared is not { } prepared)
            return;
        _prepared = null;
        prepared.Retired = true;
        if (prepared.Renders == 0)
            prepared.Model.Dispose();
    }

    private void SetState(ModelViewState state)
    {
        if (_state == state && state != ModelViewState.Failed)
        {
            Invalidate();
            return;
        }

        _state = state;
        if (state != ModelViewState.Failed)
            _failureText = "";
        Invalidate();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Run(Action work)
    {
        if (RunForTest is { } run)
            run(work);
        else
            _ = Task.Run(work);
    }

    private void Post(Action action) => (PostForTest ?? MessageLoop.BeginInvoke)(action);

    // ── Frames ──

    private float UiScale => (OwnerWindow ?? FindOwnerWindow()) is { DpiScale: > 0f } window ? window.DpiScale : 1f;

    private float Aspect
    {
        get
        {
            Rectangle box = LocalContentBox();
            return box.Width > 0 && box.Height > 0 ? (float)box.Width / box.Height : 1f;
        }
    }

    private void RequestFrame()
    {
        if (_prepared is null)
            return;
        Rectangle box = LocalContentBox();
        if (box.Width <= 0 || box.Height <= 0)
            return;
        if (_rendering)
        {
            _framePending = true;
            // A full frame of a camera that has moved since is not worth finishing.
            if (_renderAtRest && _moving)
                _renderCancel?.Cancel();
            return;
        }

        StartFrame(box);
    }

    private void StartFrame(Rectangle box)
    {
        Prepared prepared = _prepared!;
        bool moving = _moving;
        RenderQuality quality = (QualityForTest ?? RenderQuality.For)(prepared.Model.TriangleCount, moving);
        float scale = UiScale * quality.ResolutionScale;
        int width = Math.Max(1, (int)MathF.Round(box.Width * scale));
        int height = Math.Max(1, (int)MathF.Round(box.Height * scale));
        byte[] pixels = _spare is { } spare && spare.Length == width * height * 4 ? spare : new byte[width * height * 4];
        _spare = null;
        ModelCamera camera = _orbit.Camera;
        RenderOptions options = Options(quality.Supersampling);
        var cancel = new CancellationTokenSource();
        _rendering = true;
        _renderAtRest = !moving;
        _renderCancel = cancel;
        prepared.Renders++;
        Run(() =>
        {
            Exception? failure = null;
            try
            {
                using PixelBuffer target = PixelBuffer.Wrap(pixels, width, height, PixelFormat.Bgra8, width * 4);
                prepared.Renderer.Render(prepared.Model, camera, target, options, cancel.Token);
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            Post(() => Drawn(prepared, pixels, width, height, !moving, failure, cancel));
        });
    }

    private void Drawn(
        Prepared prepared,
        byte[] pixels,
        int width,
        int height,
        bool full,
        Exception? failure,
        CancellationTokenSource cancel
    )
    {
        _rendering = false;
        prepared.Renders--;
        if (ReferenceEquals(_renderCancel, cancel))
            _renderCancel = null;
        cancel.Dispose();
        if (prepared.Retired)
        {
            if (prepared.Renders == 0)
                prepared.Model.Dispose();
        }
        else if (failure is OperationCanceledException)
        {
            _spare = pixels;
        }
        else if (failure is not null)
        {
            Retire();
            _failureText = failure.Message;
            SetState(ModelViewState.Failed);
            return;
        }
        else
        {
            _spare = _frame;
            _frame = pixels;
            _frameWidth = width;
            _frameHeight = height;
            _frameChanged = true;
            _frameIsFull = full;
            Invalidate();
            FrameDrawn?.Invoke(this, EventArgs.Empty);
        }

        if (_framePending && !IsDisposed)
        {
            _framePending = false;
            RequestFrame();
        }
    }

    private RenderOptions Options(int supersampling)
    {
        Color background = ResolveBackground();
        return new RenderOptions
        {
            Background = new RenderColor(background.R, background.G, background.B, 255),
            Mode = _mode,
            Supersampling = supersampling,
            WireColor = WireColor(_mode, background),
            Grid = _showGrid ? FloorGrid.For(PreparedBounds) : null,
        };
    }

    private Color ResolveBackground() => _backgroundColor ?? Tokens.SurfaceSunken;

    [ThemeExempt(
        "Edges are drawn on model content: a light line on a dark background, a dark one on a light background or over shaded surfaces."
    )]
    private static RenderColor WireColor(RenderMode mode, Color background)
    {
        if (mode == RenderMode.ShadedWireframe)
            return new RenderColor(20, 20, 20, 170);
        float luminance = ((0.2126f * background.R) + (0.7152f * background.G) + (0.0722f * background.B)) / 255f;
        return luminance > 0.5f ? new RenderColor(40, 40, 40, 255) : new RenderColor(220, 220, 220, 255);
    }

    // ── Camera ──

    private void ChangeView(ModelOrbit orbit)
    {
        if (_prepared is null)
            return;
        _orbit = orbit;
        MarkMoving();
        RequestFrame();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void MarkMoving()
    {
        _moving = true;
        _sinceMoveMs = 0;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!_moving)
        {
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
            return;
        }

        _sinceMoveMs += deltaMs;
        if (_sinceMoveMs < SettleMs)
            return;
        _moving = false;
        OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        RequestFrame();
    }

    private void Pan(float dx, float dy) => ChangeView(_orbit.Panned(dx, dy, LocalContentBox().Height));

    private void Zoom(bool closer) => ChangeView(_orbit.Zoomed(closer ? 1 / ZoomStep : ZoomStep));

    // ── Input ──

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (_prepared is null)
            return;
        _drag = button switch
        {
            MouseButton.Left => InputState.IsKeyDown(VkShift) ? DragKind.Pan : DragKind.Orbit,
            MouseButton.Middle => DragKind.Pan,
            _ => DragKind.None,
        };
        if (_drag == DragKind.None)
            return;
        _dragX = x;
        _dragY = y;
        Cursor = CursorType.SizeAll;
        // A release outside the control must still end the drag.
        if (IsVisualNode)
            CaptureMouse();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int dx = x - _dragX;
        int dy = y - _dragY;
        if (_drag == DragKind.None || (dx == 0 && dy == 0))
            return;
        _dragX = x;
        _dragY = y;
        if (_drag == DragKind.Orbit)
            ChangeView(_orbit.Orbited(-dx * OrbitPerPixel, dy * OrbitPerPixel));
        else
            Pan(dx, dy);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        EndDrag();
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        EndDrag();
    }

    private void EndDrag()
    {
        if (_drag == DragKind.None)
            return;
        if (IsVisualNode)
            ReleaseMouseCapture();
        _drag = DragKind.None;
        Cursor = CursorType.Arrow;
    }

    protected internal override void OnMouseDoubleClick(MouseButton button, int x, int y)
    {
        base.OnMouseDoubleClick(button, x, y);
        if (button == MouseButton.Left)
            FrameModel();
    }

    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        if (_prepared is null || e.Horizontal || e.Delta == 0)
            return false;
        ChangeView(_orbit.Zoomed(MathF.Pow(ZoomStep, -e.Delta / 120f)));
        return true;
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (_prepared is null)
            return base.OnKeyDown(keyCode);

        bool shift = InputState.IsKeyDown(VkShift);
        float panStep = LocalContentBox().Height / 10f;
        switch (keyCode)
        {
            case VkLeft:
                if (shift)
                    Pan(-panStep, 0);
                else
                    ChangeView(_orbit.Orbited(KeyOrbit, 0));
                return true;
            case VkRight:
                if (shift)
                    Pan(panStep, 0);
                else
                    ChangeView(_orbit.Orbited(-KeyOrbit, 0));
                return true;
            case VkUp:
                if (shift)
                    Pan(0, -panStep);
                else
                    ChangeView(_orbit.Orbited(0, -KeyOrbit));
                return true;
            case VkDown:
                if (shift)
                    Pan(0, panStep);
                else
                    ChangeView(_orbit.Orbited(0, KeyOrbit));
                return true;
            case VkOemPlus:
            case VkAdd:
                Zoom(closer: true);
                return true;
            case VkOemMinus:
            case VkSubtract:
                Zoom(closer: false);
                return true;
            case VkF:
                FrameModel();
                return true;
            case VkHome:
            case Vk0:
            case VkNumpad0:
                ResetView();
                return true;
            default:
                return base.OnKeyDown(keyCode);
        }
    }

    // ── Paint ──

    protected override BoxStyle ComputeBoxStyle() =>
        new() { ClipContent = true, FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, ResolveBackground());
        string? message = _state switch
        {
            ModelViewState.Empty => _emptyText,
            ModelViewState.Preparing => "Preparing model…",
            ModelViewState.Failed => _failureText,
            _ => null,
        };
        if (message is not null)
        {
            if (message.Length > 0)
                ThemeRenderer.DrawText(
                    ctx,
                    message,
                    _state == ModelViewState.Failed ? Tokens.Foreground : Tokens.ForegroundMuted,
                    contentArea.X,
                    contentArea.Y,
                    contentArea.Width,
                    contentArea.Height,
                    Tokens.FontSizeMd,
                    Tokens.FontWeightNormal,
                    hAlign: 1,
                    vAlign: 1,
                    wordWrap: true
                );
            return;
        }

        if (_frame is { } frame)
        {
            // The arrays are reused, and the drawing context caches an upload by the array's reference.
            if (_frameChanged)
            {
                ctx.RefreshImageData(frame, _frameWidth, _frameHeight, 0, 0, _frameWidth, _frameHeight);
                _frameChanged = false;
            }

            ctx.DrawImageData(
                frame,
                _frameWidth,
                _frameHeight,
                contentArea.X,
                contentArea.Y,
                contentArea.Width,
                contentArea.Height,
                BitmapInterpolation.Linear
            );
        }

        if (_showAxes)
            PaintGizmo(ctx, contentArea);
    }

    private static (float X, float Y) GizmoOrigin(Rectangle contentArea) =>
        (contentArea.X + GizmoInset, contentArea.Y + contentArea.Height - GizmoInset);

    // The axes as the camera sees them, the farthest first so the nearest is drawn over it.
    private IEnumerable<(string Label, float X, float Y, Color Color)> GizmoAxes(Rectangle contentArea)
    {
        (float x, float y) = GizmoOrigin(contentArea);
        Matrix4x4 view = _orbit.Camera.View;
        (Color xColor, Color yColor, Color zColor) = AxisColors();
        return new (string Label, Vector3 Axis, Color Color)[]
        {
            ("X", Vector3.UnitX, xColor),
            ("Y", Vector3.UnitY, yColor),
            ("Z", Vector3.UnitZ, zColor),
        }
            .Select(axis => (axis.Label, Seen: Vector3.TransformNormal(axis.Axis, view), axis.Color))
            .OrderBy(axis => axis.Seen.Z)
            .Select(axis => (axis.Label, x + (axis.Seen.X * GizmoLength), y - (axis.Seen.Y * GizmoLength), axis.Color));
    }

    private void PaintGizmo(IDrawingContext ctx, Rectangle contentArea)
    {
        (float x, float y) = GizmoOrigin(contentArea);
        float label = Tokens.FontSizeSm + 4f;
        foreach ((string text, float endX, float endY, Color color) in GizmoAxes(contentArea))
        {
            ctx.DrawLine(x, y, endX, endY, color, 2f);
            float labelX = x + ((endX - x) * 1.35f);
            float labelY = y + ((endY - y) * 1.35f);
            ThemeRenderer.DrawText(
                ctx,
                text,
                color,
                labelX - (label / 2),
                labelY - (label / 2),
                label,
                label,
                Tokens.FontSizeSm,
                Tokens.FontWeightBold,
                hAlign: 1,
                vAlign: 1
            );
        }
    }

    [ThemeExempt("The axes keep the colours every 3D tool gives them: X red, Y green, Z blue.")]
    private static (Color X, Color Y, Color Z) AxisColors() =>
        (new Color(230, 70, 70), new Color(90, 190, 70), new Color(70, 120, 240));

    // ── Focus, layout, theme ──

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    public override void ArrangeOverride(Rectangle bounds)
    {
        Rectangle before = LocalContentBox();
        base.ArrangeOverride(bounds);
        Rectangle after = LocalContentBox();
        if (_prepared is null || (before.Width == after.Width && before.Height == after.Height))
            return;
        MarkMoving();
        RequestFrame();
    }

    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth : Math.Min(DefaultWidth, available.Width),
            HasExplicitHeight ? AuthoredHeight : Math.Min(DefaultHeight, available.Height)
        );

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
        if (_backgroundColor is null)
            RequestFrame();
        Invalidate();
    }

    protected override void OnDisposing()
    {
        _generation++;
        _preparing?.Cancel();
        _preparing = null;
        Retire();
        OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        base.OnDisposing();
    }
}
