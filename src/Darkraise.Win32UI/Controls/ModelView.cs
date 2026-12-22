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
/// Shows one model through a turntable camera: a left or right drag orbits, a middle drag or a drag with Shift pans,
/// the wheel zooms, a double click frames the model. With a <see cref="Tool"/> other than
/// <see cref="ModelViewTool.Orbit"/> the left button belongs to the tool and the camera keeps the right and middle
/// buttons and the wheel. It prepares the model and draws its frames off the UI thread, showing
/// the last finished frame meanwhile; while the camera moves a large model is drawn at a lower resolution, and the
/// view is drawn again at full resolution with supersampling once the camera stops.
/// </summary>
/// <remarks>
/// <para>
/// Keys while focused: the arrows orbit by 15°, Shift with an arrow pans, <c>+</c> and <c>-</c> zoom, <c>F</c> frames
/// the model keeping the direction, <c>Home</c> or <c>0</c> returns to the default view. For a model with clips, Space
/// plays or pauses, and <c>,</c> and <c>.</c> step a frame back or forward.
/// </para>
/// <para>
/// A model with clips starts playing its first one, looping. Each frame is posed at the clip's time on its worker just
/// before it is drawn; the skeleton overlay follows the pose of the frame shown.
/// </para>
/// </remarks>
public partial class ModelView : Control, IFrameTickable
{
    /// <summary>The steps of a second <see cref="StepFrame"/> moves by.</summary>
    public const int StepsPerSecond = 30;

    private const int VkShift = 0x10;
    private const int VkOemComma = 0xBC;
    private const int VkOemPeriod = 0xBE;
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

    // A long stall (a breakpoint, a dragged window) moves the clip on by this much at most.
    private const float LongestTickMs = 250f;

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
    private RenderLighting _lighting = RenderLighting.Default;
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

    private int _clip = -1;
    private float _time;
    private bool _playing;
    private bool _loop = true;
    private float _speed = 1;
    private bool _showSkeleton;
    private bool _poseDirty;
    private Matrix4x4[] _poseLocal = [];
    private Matrix4x4[]? _spareWorld;
    private Matrix4x4[]? _shownWorld;
    private ModelCamera? _shownCamera;
    private int[] _joints = [];
    private (int Joint, int Parent)[] _bones = [];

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
        Handle,
        Brush,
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

    /// <summary>
    /// Raised when <see cref="ClipIndex"/>, <see cref="Time"/>, <see cref="IsPlaying"/>, <see cref="Loop"/> or
    /// <see cref="Speed"/> changed.
    /// </summary>
    public event EventHandler? PlaybackChanged;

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
            _replacing = false;
            StartPlayback(value);
            Prepare();
        }
    }

    /// <summary>
    /// Shows an edited version of the model in the shown one's place: the camera stays where it is, and the clip, the
    /// time, playing or paused, the loop and the speed are kept when the new model still has that clip. For an editor
    /// that swaps the model after each change; <see cref="Model"/> starts over.
    /// </summary>
    /// <param name="model">The model to show.</param>
    public void ReplaceModel(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (_model is null)
        {
            Model = model;
            return;
        }

        // The model shown stays until the new one is prepared: the view keeps its frame and takes input meanwhile.
        _replacing = _prepared is not null;
        (int clip, float time, bool playing, bool loop, float speed) = (_clip, _time, _playing, _loop, _speed);
        // A model that had no clip chose none: the new model's first clip plays, as on a model shown first.
        bool hadClips = _model.Animations.Count > 0;
        _model = model;
        StartPlayback(model);
        if (hadClips && clip < model.Animations.Count)
        {
            _clip = clip;
            _time = Math.Min(time, Duration);
            _loop = loop;
            _speed = speed;
            _playing = playing && CanPlay;
            if (_playing)
                RegisterTick();
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }

        Prepare();
    }

    /// <summary>The model's animation clips.</summary>
    public IReadOnlyList<ModelAnimation> Clips => _model?.Animations ?? [];

    /// <summary>
    /// The clip played, or -1 for none (the model's own pose). Choosing a clip starts it at 0, playing or paused as
    /// before; a clip of no length does not play.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below -1 or not a clip's index.</exception>
    public int ClipIndex
    {
        get => _clip;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, -1);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, Clips.Count);
            _clip = value;
            _time = 0;
            if (!CanPlay)
                _playing = false;
            PoseChanged();
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The length of the clip in seconds, or 0 without one.</summary>
    public float Duration => _clip >= 0 ? Clips[_clip].Duration : 0;

    /// <summary>The time in the clip, in seconds, held within 0 and <see cref="Duration"/>. Setting it does not pause.</summary>
    public float Time
    {
        get => _time;
        set
        {
            if (float.IsNaN(value) || !SetTime(value))
                return;
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Whether the clip plays. Playing again from the end starts at 0; a clip of no length, or no clip, never plays.
    /// </summary>
    public bool IsPlaying
    {
        get => _playing;
        set
        {
            if (_playing == value || (value && !CanPlay))
                return;
            _playing = value;
            if (value)
            {
                if (_time >= Duration)
                    SetTime(0);
                RegisterTick();
            }
            else
            {
                // A paused view is drawn again at full quality.
                RequestFrame();
            }

            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether playing past the end starts the clip again; otherwise it stops at the end.</summary>
    public bool Loop
    {
        get => _loop;
        set
        {
            if (_loop == value)
                return;
            _loop = value;
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>How fast the clip plays: 1 is its own speed.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a positive number.</exception>
    public float Speed
    {
        get => _speed;
        set
        {
            if (!float.IsFinite(value) || value <= 0)
                throw new ArgumentOutOfRangeException(nameof(value), value, "The speed must be a positive number.");
            if (_speed == value)
                return;
            _speed = value;
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether the model has a skeleton: the joints of a skin.</summary>
    public bool HasSkeleton => _joints.Length > 0;

    /// <summary>Whether the skeleton is drawn over the model: a line per bone and a dot per joint.</summary>
    public bool ShowSkeleton
    {
        get => _showSkeleton;
        set
        {
            if (_showSkeleton == value)
                return;
            _showSkeleton = value;
            Invalidate();
        }
    }

    /// <summary>Pauses and moves <paramref name="delta"/> steps of 1/<see cref="StepsPerSecond"/> s, held within the clip.</summary>
    public void StepFrame(int delta)
    {
        if (_clip < 0)
            return;
        bool paused = _playing;
        _playing = false;
        bool moved = SetTime(_time + ((float)delta / StepsPerSecond));
        if (paused && !moved)
            RequestFrame();
        if (paused || moved)
            PlaybackChanged?.Invoke(this, EventArgs.Empty);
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

    /// <summary>
    /// The lights the model is drawn under in the shaded modes; <see cref="RenderLighting.Default"/> at first. Shadows
    /// are drawn only when the view draws with Direct3D.
    /// </summary>
    public RenderLighting Lighting
    {
        get => _lighting;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_lighting.Equals(value))
                return;
            _lighting = value;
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

    internal (
        IReadOnlyList<(float X1, float Y1, float X2, float Y2)> Bones,
        IReadOnlyList<(float X, float Y)> Joints
    ) SkeletonForTest(Rectangle contentArea)
    {
        var bones = new List<(float, float, float, float)>();
        var joints = new List<(float, float)>();
        ProjectSkeleton(contentArea, (x1, y1, x2, y2) => bones.Add((x1, y1, x2, y2)), (x, y) => joints.Add((x, y)));
        return (bones, joints);
    }

    // ── Playback ──

    private bool CanPlay => Duration > 0;

    private bool Posable => _model is { } model && (model.Skins.Count > 0 || model.Animations.Count > 0 || _hasMorphs);

    private void StartPlayback(Model? model)
    {
        _clip = model is { Animations.Count: > 0 } ? 0 : -1;
        _time = 0;
        _loop = true;
        _speed = 1;
        _loopRange = null;
        _playing = CanPlay;
        _poseDirty = false;
        _shownWorld = null;
        _spareWorld = null;
        ModelReplaced(model);

        int nodes = model?.Nodes.Count ?? 0;
        _joints = model is null
            ? []
            : [.. model.Skins.SelectMany(skin => skin.Joints).Where(joint => (uint)joint < (uint)nodes).Distinct()];
        var isJoint = new HashSet<int>(_joints);
        _bones =
        [
            .. _joints
                .Where(joint => isJoint.Contains(model!.Nodes[joint].Parent))
                .Select(joint => (joint, model!.Nodes[joint].Parent)),
        ];

        if (_playing)
            RegisterTick();
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    // True when the time changed.
    private bool SetTime(float time)
    {
        time = Math.Clamp(time, 0, Duration);
        if (time == _time)
            return false;
        _time = time;
        PoseChanged();
        return true;
    }

    private void PoseChanged()
    {
        PoseInvalidated();
        if (!Posable)
            return;
        _poseDirty = true;
        RequestFrame();
    }

    private void Advance(float seconds)
    {
        float duration = Duration;
        float time = _time + seconds;
        // A loop range plays its part of the clip on repeat.
        if (_loop && _loopRange is { } range && range.End - range.Start > 1e-3f && time >= range.End)
        {
            time = range.Start + ((time - range.Start) % (range.End - range.Start));
        }
        else if (time >= duration)
        {
            if (_loop)
            {
                time %= duration;
            }
            else
            {
                time = duration;
                _playing = false;
            }
        }

        _time = time;
        PoseChanged();
        PlaybackChanged?.Invoke(this, EventArgs.Empty);
    }

    // The world transforms of the pose at the clip's time, in an array no frame is drawing or showing.
    private Matrix4x4[] PoseWorld(Model model)
    {
        int nodes = model.Nodes.Count;
        Matrix4x4[] world = _spareWorld is { } spare && spare.Length == nodes ? spare : new Matrix4x4[nodes];
        _spareWorld = null;
        SampleLocal(model);
        ModelPose.World(model, _poseLocal, world);
        if (_simulation is { } simulation)
        {
            // Secondary motion moves on by the real time since it last did, whatever the clip's speed.
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            float seconds =
                _simulatedAt == 0 ? 0 : (float)System.Diagnostics.Stopwatch.GetElapsedTime(_simulatedAt, now).TotalSeconds;
            _simulatedAt = now;
            simulation.Apply(model, _poseLocal, world, seconds);
        }

        return world;
    }

    private (float Start, float End)? _loopRange;

    /// <summary>The part of the clip that plays on repeat while <see cref="Loop"/> is on, in seconds; null for the whole clip.</summary>
    public (float Start, float End)? LoopRange
    {
        get => _loopRange;
        set => _loopRange = value is { } range && range.End > range.Start ? range : null;
    }

    private IPoseSimulation? _simulation;
    private long _simulatedAt;

    /// <summary>
    /// Secondary motion applied to each drawn pose after the clip and the overrides (spring bones); null for none.
    /// While it is <see cref="IPoseSimulation.Active"/> the view keeps drawing, even with the clip paused.
    /// </summary>
    public IPoseSimulation? Simulation
    {
        get => _simulation;
        set
        {
            _simulation = value;
            _simulatedAt = 0;
            if (value is not null && _prepared is not null)
            {
                _poseDirty = Posable;
                RegisterTick();
                RequestFrame();
            }
        }
    }

    private void RegisterTick() => (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);

    // ── Preparing ──

    private sealed class Prepared(IModelRenderer renderer, IPreparedModel model)
    {
        public IModelRenderer Renderer { get; } = renderer;
        public IPreparedModel Model { get; } = model;
        public int Renders { get; set; }
        public bool Retired { get; set; }
    }

    private ModelBounds PreparedBounds => _prepared?.Model.Bounds ?? ModelBounds.Empty;

    // A prepared model of the last model is still shown while its replacement is prepared; it is drawn no more, for the
    // pose is the new model's.
    private bool _replacing;

    private void Prepare()
    {
        int generation = ++_generation;
        _preparing?.Cancel();
        _preparing = null;
        if (!_replacing)
            Retire();
        if (_model is not { } model)
        {
            _replacing = false;
            Retire();
            SetState(ModelViewState.Empty);
            return;
        }

        if (!_replacing)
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
        if (_replacing)
        {
            // The last frame stays up until the new model's first one is drawn.
            (byte[]? frame, int width, int height, bool full) = (_frame, _frameWidth, _frameHeight, _frameIsFull);
            _replacing = false;
            Retire();
            if (prepared is not null)
                (_frame, _frameWidth, _frameHeight, _frameIsFull) = (frame, width, height, full);
        }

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
        if (_pendingLook is { } look)
        {
            _pendingLook = null;
            _orbit = Looking(look.View, look.Target, look.Radius);
        }

        _poseDirty = Posable;
        SetState(ModelViewState.Ready);
        if (_playing)
            RegisterTick();
        RequestFrame();
    }

    // The prepared model is disposed now, or once the frame drawing it ends.
    private void Retire()
    {
        _renderCancel?.Cancel();
        _frame = null;
        _spare = null;
        _shownWorld = null;
        _shownCamera = null;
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
        if (_prepared is null || _replacing)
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

    /// <summary>
    /// What the last frame cost, in ms, whatever paces the frames: posing on the UI thread, and the worker's drawing (the
    /// pose's upload, the renderer, reading the picture back). Frames can come no faster than their sum allows.
    /// </summary>
    public (double PoseMs, double DrawMs) FrameCost { get; private set; }

    private void StartFrame(Rectangle box)
    {
        Prepared prepared = _prepared!;
        // A playing clip is drawn as a moving camera is: fast frames, and a full one once paused.
        bool moving = _moving || _playing;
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
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        Matrix4x4[]? world = _poseDirty && _model is { } model ? PoseWorld(model) : null;
        // Filled here, while no frame is drawn: the worker reads the weights, and nothing writes them until it is done.
        ModelMorphWeights? morphs = world is not null ? PoseMorphs(_model!) : null;
        _poseDirty = false;
        prepared.Renders++;
        double poseMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Run(() =>
        {
            long drawing = System.Diagnostics.Stopwatch.GetTimestamp();
            Exception? failure = null;
            try
            {
                // Posed here, between frames: no other frame of this model is being drawn.
                if (world is not null && morphs is not null)
                    prepared.Model.Pose(world, morphs);
                else if (world is not null)
                    prepared.Model.Pose(world);
                using PixelBuffer target = PixelBuffer.Wrap(pixels, width, height, PixelFormat.Bgra8, width * 4);
                prepared.Renderer.Render(prepared.Model, camera, target, options, cancel.Token);
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            double drawMs = System.Diagnostics.Stopwatch.GetElapsedTime(drawing).TotalMilliseconds;
            Post(() =>
            {
                FrameCost = (poseMs, drawMs);
                Drawn(prepared, pixels, width, height, !moving, world, camera, failure, cancel);
            });
        });
    }

    private void Drawn(
        Prepared prepared,
        byte[] pixels,
        int width,
        int height,
        bool full,
        Matrix4x4[]? world,
        ModelCamera camera,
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
        else if (_replacing)
        {
            // A frame of the model being replaced, posed by its own nodes: not shown over the new one.
            _spare = pixels;
        }
        else if (failure is OperationCanceledException)
        {
            _spare = pixels;
            if (world is not null)
            {
                // The model may hold this pose while the frame shown has another: pose the next frame again.
                _spareWorld = world;
                _poseDirty = true;
            }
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
            if (world is not null)
            {
                _spareWorld = _shownWorld;
                _shownWorld = world;
            }

            _shownCamera = camera;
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
            Lighting = _lighting,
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
        if (_moving)
        {
            _sinceMoveMs += deltaMs;
            if (_sinceMoveMs >= SettleMs)
            {
                _moving = false;
                RequestFrame();
            }
        }

        // A hidden view holds its time until it is shown again, whether it or the page it is on was hidden.
        bool shown = IsShownInWindow;
        if (_playing && _prepared is not null && shown)
            Advance(Math.Min(deltaMs, LongestTickMs) / 1000f * _speed);
        else if (_simulation is { Active: true } && _prepared is not null && shown)
            PoseChanged();

        if (!_moving && !_playing && _simulation is not { Active: true })
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    private void Pan(float dx, float dy) => ChangeView(_orbit.Panned(dx, dy, LocalContentBox().Height));

    private void Zoom(bool closer) => ChangeView(_orbit.Zoomed(closer ? 1 / ZoomStep : ZoomStep));

    // ── Input ──

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (_prepared is null)
            return;
        if (_drag != DragKind.None)
            return;
        if (button == MouseButton.Left && _tool != ModelViewTool.Orbit)
        {
            _dragX = x;
            _dragY = y;
            ToolDown(x, y);
            if (_drag != DragKind.None && IsVisualNode)
                CaptureMouse();
            return;
        }

        _drag = button switch
        {
            MouseButton.Left or MouseButton.Right => InputState.IsKeyDown(VkShift) ? DragKind.Pan : DragKind.Orbit,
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
        if (_drag is DragKind.None or DragKind.Handle or DragKind.Brush)
        {
            ToolMove(x, y);
            return;
        }

        if (dx == 0 && dy == 0)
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
        if (_drag is DragKind.Handle or DragKind.Brush)
        {
            if (button != MouseButton.Left)
                return;
            ToolUp(x, y);
        }

        EndDrag();
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        if (_drag is DragKind.Handle or DragKind.Brush)
            ToolUp(null, null);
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
        if (button == MouseButton.Left && _tool == ModelViewTool.Orbit)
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

        if (_clip >= 0)
        {
            switch (keyCode)
            {
                case VkSpace:
                    IsPlaying = !IsPlaying;
                    return true;
                case VkOemPeriod:
                    StepFrame(1);
                    return true;
                case VkOemComma:
                    StepFrame(-1);
                    return true;
            }
        }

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

        if (_showSkeleton)
            PaintSkeleton(ctx, contentArea);
        PaintEditing(ctx, contentArea);
        if (_showAxes)
            PaintGizmo(ctx, contentArea);
    }

    private void PaintSkeleton(IDrawingContext ctx, Rectangle contentArea)
    {
        (Color bone, Color halo, float radius) = SkeletonLook();
        ProjectSkeleton(
            contentArea,
            (x1, y1, x2, y2) =>
            {
                ctx.DrawLine(x1, y1, x2, y2, halo, 4f);
                ctx.DrawLine(x1, y1, x2, y2, bone, 2f);
            },
            (x, y) =>
            {
                float outer = radius + 1.5f;
                ctx.FillEllipse(x - outer, y - outer, outer * 2, outer * 2, halo);
                ctx.FillEllipse(x - radius, y - radius, radius * 2, radius * 2, bone);
            }
        );
    }

    // The bones and joints of the frame shown, in the content area's coordinates; a point behind the camera is left out.
    private void ProjectSkeleton(Rectangle contentArea, Action<float, float, float, float> bone, Action<float, float> joint)
    {
        if (_shownWorld is not { } world || _shownCamera is not { } camera || contentArea.Width <= 0 || contentArea.Height <= 0)
            return;
        Matrix4x4 viewProjection = camera.View * camera.Projection((float)contentArea.Width / contentArea.Height);
        foreach ((int child, int parent) in _bones)
        {
            if (
                Project(world[parent].Translation, out float x1, out float y1)
                && Project(world[child].Translation, out float x2, out float y2)
            )
                bone(x1, y1, x2, y2);
        }

        foreach (int node in _joints)
        {
            if (Project(world[node].Translation, out float x, out float y))
                joint(x, y);
        }

        bool Project(Vector3 point, out float x, out float y)
        {
            Vector4 clip = Vector4.Transform(new Vector4(point, 1), viewProjection);
            x = contentArea.X + ((clip.X / clip.W) + 1) * 0.5f * contentArea.Width;
            y = contentArea.Y + (1 - (clip.Y / clip.W)) * 0.5f * contentArea.Height;
            return clip.W > 1e-5f;
        }
    }

    [ThemeExempt(
        "The skeleton lies on model content: an amber line with a dark halo reads over any surface colour, and its joint dots are sized as marks on the model, not as UI."
    )]
    private static (Color Bone, Color Halo, float JointRadius) SkeletonLook() =>
        (new Color(255, 186, 56), new Color(0, 0, 0, 150), 3f);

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
