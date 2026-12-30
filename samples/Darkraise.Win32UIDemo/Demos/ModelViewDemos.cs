namespace Darkraise.Win32UIDemo.Demos;

using System.Globalization;
using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Rendering;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ModelViewDemos
{
    private const string EmptyText = "Select a model to view.";
    private const string NoDirect3D = "Direct3D 11 is not available on this machine; the software renderer draws.";

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "ModelView",
            IconKind.Rotate3d,
            () =>
                Page(
                    "ModelView",
                    "Shows a 3D model. A drag orbits, a middle drag or Shift with a drag pans, the wheel zooms and a double "
                        + "click frames the model; the arrows orbit, + and - zoom, F frames and Home resets the view.",
                    new ModelViewPage()
                )
        );
    }

    private const string PlaygroundCode = """
        var view = View.ModelView()
            .Model(model)                       // prepared off the UI thread
            .EmptyText("Select a model to view.")
            .Height(336)
            .Build();

        // Null without a Direct3D 11 device; dispose it once the view is gone.
        Direct3DRenderer? direct3D = Direct3DRenderer.TryCreate();
        view.Renderer = direct3D ?? (IModelRenderer)new SoftwareRenderer(); // a swap keeps the camera

        mode.SelectionChanged += index => view.Mode = (RenderMode)index;
        grid.CheckedChanged += show => view.ShowGrid = show;
        frame.Click += view.FrameModel;
        reset.Click += view.ResetView;
        """;

    private const string PlaybackCode = """
        var view = View.ModelView().Model(model).ShowSkeleton().Build(); // the first clip plays, looping

        view.PlaybackChanged += (_, _) => ShowTime(view.Time, view.Duration, view.IsPlaying);
        clips.SelectionChanged += index => view.ClipIndex = index;   // starts the clip at 0
        play.Click += () => view.IsPlaying = !view.IsPlaying;        // Space
        next.Click += () => view.StepFrame(1);                       // . and , step 1/30 s
        loop.IsOnChanged += on => view.Loop = on;
        speed.SelectionChanged += index => view.Speed = Speeds[index];
        time.ValueChanged += value => { view.IsPlaying = false; view.Time = (float)value; };
        """;

    private const string OptionsCode = """
        View.ModelView().Model(model).Mode(RenderMode.Wireframe)
        View.ModelView().Model(model).Mode(RenderMode.Normals)
        View.ModelView().Model(model).Mode(RenderMode.UvChecker)
        View.ModelView().Model(model).ShowGrid(false).ShowAxes(false)
        View.ModelView().Model(model).Background(new Color(30, 40, 60))
        View.ModelView().EmptyText("Select a model to view.")
        """;

    private static readonly string[] ModeNames = ["Shaded", "Unlit", "Wireframe", "Wire + shaded", "Normals", "UV checker"];

    private static readonly RenderMode[] Modes =
    [
        RenderMode.Shaded,
        RenderMode.Unlit,
        RenderMode.Wireframe,
        RenderMode.ShadedWireframe,
        RenderMode.Normals,
        RenderMode.UvChecker,
    ];

    /// <summary>A sphere, a box and a torus side by side on the floor, in a plastic, a steel and a gold.</summary>
    private static Model Sample()
    {
        MeshPrimitive[] primitives = [Sphere(32, 16), Box(), Torus(48, 24, 0.3f)];
        Vector3[] offsets = [new(-2.4f, 1, 0), new(0, 1, 0), new(2.4f, 0.3f, 0)];
        return new Model
        {
            Meshes = [.. primitives.Select((primitive, i) => new ModelMesh { Primitives = [WithMaterial(primitive, i)] })],
            Materials =
            [
                new ModelMaterial
                {
                    BaseColorFactor = new Vector4(0.75f, 0.12f, 0.1f, 1),
                    MetallicFactor = 0,
                    RoughnessFactor = 0.45f,
                },
                new ModelMaterial
                {
                    BaseColorFactor = new Vector4(0.7f, 0.72f, 0.75f, 1),
                    MetallicFactor = 1,
                    RoughnessFactor = 0.35f,
                },
                new ModelMaterial
                {
                    BaseColorFactor = new Vector4(1, 0.77f, 0.34f, 1),
                    MetallicFactor = 1,
                    RoughnessFactor = 0.25f,
                },
            ],
            Nodes =
            [
                .. offsets.Select(
                    (offset, i) => new ModelNode { Mesh = i, LocalTransform = Matrix4x4.CreateTranslation(offset) }
                ),
            ],
        };
    }

    /// <summary>One triangle with no normals and no UVs: the modes that need them still draw.</summary>
    private static Model Bare() =>
        new()
        {
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = new[] { new Vector3(-1, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1.6f, 0) },
                            Indices = new uint[] { 0, 1, 2 },
                        },
                    ],
                },
            ],
            Nodes = [new ModelNode { Mesh = 0 }],
        };

    private static MeshPrimitive WithMaterial(MeshPrimitive primitive, int material) =>
        new()
        {
            Positions = primitive.Positions,
            Normals = primitive.Normals,
            TexCoords = primitive.TexCoords,
            Indices = primitive.Indices,
            Material = material,
        };

    private static MeshPrimitive Sphere(int segments, int rings) =>
        Surface(
            segments,
            rings,
            (u, v) =>
            {
                float theta = u * 2 * MathF.PI;
                float phi = v * MathF.PI;
                var normal = new Vector3(MathF.Sin(phi) * MathF.Sin(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(theta));
                return (normal, normal);
            }
        );

    private static MeshPrimitive Torus(int segments, int rings, float tube)
    {
        const float Ring = 0.8f;
        return Surface(
            segments,
            rings,
            (u, v) =>
            {
                float theta = u * 2 * MathF.PI;
                float phi = v * 2 * MathF.PI;
                var around = new Vector3(MathF.Sin(theta), 0, MathF.Cos(theta));
                Vector3 normal = (around * MathF.Cos(phi)) + (Vector3.UnitY * MathF.Sin(phi));
                return ((around * Ring) + (normal * tube), normal);
            }
        );
    }

    // A grid of (segments + 1) × (rings + 1) vertices over UV, counter-clockwise from outside.
    private static MeshPrimitive Surface(int segments, int rings, Func<float, float, (Vector3 Position, Vector3 Normal)> at)
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        for (int ring = 0; ring <= rings; ring++)
        {
            for (int segment = 0; segment <= segments; segment++)
            {
                float u = segment / (float)segments;
                float v = ring / (float)rings;
                (Vector3 position, Vector3 normal) = at(u, v);
                positions.Add(position);
                normals.Add(normal);
                uvs.Add(new Vector2(u, v));
            }
        }

        var indices = new List<uint>();
        for (int ring = 0; ring < rings; ring++)
        {
            for (int segment = 0; segment < segments; segment++)
            {
                uint a = (uint)((ring * (segments + 1)) + segment);
                uint b = a + 1;
                uint c = a + (uint)segments + 1;
                uint d = c + 1;
                indices.AddRange([a, c, b, b, c, d]);
            }
        }

        return new MeshPrimitive
        {
            Positions = positions.ToArray(),
            Normals = normals.ToArray(),
            TexCoords = [uvs.ToArray()],
            Indices = indices.ToArray(),
        };
    }

    // Four vertices per face so each face has its own normal and the whole of UV space.
    private static MeshPrimitive Box()
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<uint>();
        foreach (
            Vector3 normal in new[]
            {
                Vector3.UnitX,
                -Vector3.UnitX,
                Vector3.UnitY,
                -Vector3.UnitY,
                Vector3.UnitZ,
                -Vector3.UnitZ,
            }
        )
        {
            Vector3 up = MathF.Abs(normal.Y) > 0.5f ? Vector3.UnitZ : Vector3.UnitY;
            Vector3 right = Vector3.Cross(up, normal);
            uint first = (uint)positions.Count;
            foreach ((float x, float y) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
            {
                positions.Add((normal + (right * x) + (up * y)) * 0.9f);
                normals.Add(normal);
                uvs.Add(new Vector2((x + 1) / 2, (1 - y) / 2));
            }

            indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }

        return new MeshPrimitive
        {
            Positions = positions.ToArray(),
            Normals = normals.ToArray(),
            TexCoords = [uvs.ToArray()],
            Indices = indices.ToArray(),
        };
    }

    private static Control LabelOver(string caption, Control control)
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        stack.Add(
            new Label
            {
                Text = caption,
                FontSizeKind = FontSize.Sm,
                TextColor = ThemeColor.Muted,
            }
        );
        stack.Add(control);
        return stack;
    }

    private static Control Wrap(params Control[] items)
    {
        int spacing = ThemeManager.Current.SpacingMd;
        var wrap = new LPC.WrapPanel { HSpacing = spacing, VSpacing = spacing };
        foreach (var item in items)
            wrap.Add(item);
        return wrap;
    }

    private static ModelViewBuilder Small(Model? model) => View.ModelView().Model(model).Width(240).Height(160);

    /// <summary>The page's playground view is what <c>tools/capture.sh --state</c> drives: one capture per state.</summary>
    private sealed class ModelViewPage : LPC.StackPanel, ICaptureStates
    {
        // Short enough to stand whole in the demo's page area at 800 by 600.
        private const int PlaygroundHeight = 336;

        private static readonly TimeSpan FrameWait = TimeSpan.FromSeconds(10);

        private readonly Model _sample = Sample();
        private readonly ModelView _view;
        private readonly SoftwareRenderer _software = new();
        private readonly Direct3DRenderer? _direct3D = Direct3DRenderer.TryCreate();
        private readonly SegmentedControl _renderer = new();
        private readonly Label _rendererNote = new()
        {
            Text = NoDirect3D,
            TextColor = ThemeColor.Muted,
            Wrap = true,
        };

        // Boxes, not segments: four models and six modes in a row are wider than the page's column at 800 by 600.
        private readonly ComboBox _model = new();
        private readonly ComboBox _mode = new();
        private readonly SegmentedControl _background = new();
        private readonly CheckBox _grid = new() { Text = "Show grid", IsChecked = true };
        private readonly CheckBox _axes = new() { Text = "Show axes", IsChecked = true };
        private readonly Label _status = new() { TextColor = ThemeColor.Muted, Wrap = true };

        private static readonly float[] Speeds = [0.25f, 0.5f, 1f, 2f];
        private readonly Model _tentacle = AnimatedModels.Tentacle();
        private readonly Model _worstAnimated = AnimatedModels.WorstCase();
        private readonly Model _morphing = AnimatedModels.Morphing();
        private readonly ModelView _playback;
        private readonly SegmentedControl _animatedModel = new();

        // Each control of the playback rows fits the page's narrowest column, at 800 by 600: the clip box at the
        // ComboBox's own width (at most 200), and the small speeds and the time slider at 200.
        private readonly ComboBox _clip = new();
        private readonly Button _play;
        private readonly Tooltip _playTip;
        private readonly Tooltip _clipTip;
        private readonly Toggle _loop = new() { Icon = IconKind.Repeat, IsOn = true };
        private readonly SegmentedControl _speed = new() { SizeVariant = FontSize.Sm, Width = 200 };
        private readonly Slider _timeSlider = new() { Width = 200, Step = 1.0 / ModelView.StepsPerSecond };
        private readonly Label _time = new() { TextColor = ThemeColor.Muted };
        private readonly CheckBox _skeleton = new() { Text = "Show skeleton" };
        private Model? _clipsOf;
        private bool _syncing;

        public ModelViewPage()
        {
            Gap = LPC.StackGap.Lg;

            _view = View.ModelView().EmptyText(EmptyText).Height(PlaygroundHeight).Build();
            _view.StateChanged += (_, _) => ShowStatus();
            _view.FrameDrawn += (_, _) => ShowStatus();

            foreach (string name in new[] { "Software", "Direct3D 11" })
                _renderer.Items.Add(name);
            foreach (string name in new[] { "Sample", "Bare triangle", "Too large", "None" })
                _model.Items.Add(name);
            foreach (string name in ModeNames)
                _mode.Items.Add(name);
            foreach (string name in new[] { "Theme", "Dark", "Light" })
                _background.Items.Add(name);

            _renderer.SelectionChanged += _ =>
            {
                if (_model.SelectedIndex is 0 or 1)
                    _view.Renderer = ChosenRenderer();
                _playback?.Renderer = ChosenRenderer();
            };
            _model.SelectionChanged += ShowModel;
            _mode.SelectionChanged += index => _view.Mode = Modes[index];
            _background.SelectionChanged += index =>
                _view.BackgroundColor = index switch
                {
                    1 => new Color(24, 28, 36),
                    2 => new Color(236, 238, 242),
                    _ => null,
                };
            _grid.CheckedChanged += show => _view.ShowGrid = show;
            _axes.CheckedChanged += show => _view.ShowAxes = show;

            Button frame = View.Button("Frame").Variant(ButtonVariant.Outline).OnClick(_view.FrameModel).Build();
            Button reset = View.Button("Reset view").Variant(ButtonVariant.Outline).OnClick(_view.ResetView).Build();

            _renderer.SelectedIndex = 0;
            ShowAvailability(_direct3D is not null);
            _model.SelectedIndex = 0;
            _mode.SelectedIndex = 0;
            _background.SelectedIndex = 0;
            ShowModel(0);

            Add(
                Section(
                    "Playground",
                    PlaygroundCode,
                    // The note sits beside the switch, and the row wraps where the page is narrow.
                    Wrap(_renderer, _rendererNote, _model, _mode, frame, reset),
                    Wrap(_background, _grid, _axes, _status),
                    _view
                )
            );
            _playback = View.ModelView().Height(PlaygroundHeight).Build();
            _playback.PlaybackChanged += (_, _) => ShowPlayback();
            foreach (string name in new[] { "Tentacle", "Worst case" })
                _animatedModel.Items.Add(name);
            foreach (string name in new[] { "0.25×", "0.5×", "1×", "2×" })
                _speed.Items.Add(name);
            _animatedModel.SelectionChanged += index => _playback.Model = index == 1 ? _worstAnimated : _tentacle;
            _clip.SelectionChanged += index =>
            {
                if (!_syncing && index >= 0)
                    _playback.ClipIndex = index;
            };
            Button previous = TipButton(IconKind.StepBack, "Previous frame (,)", () => _playback.StepFrame(-1));
            _play = TipButton(IconKind.Pause, "", () => _playback.IsPlaying = !_playback.IsPlaying);
            _playTip = View.Tooltip(_play, "Pause (Space)");
            // The clip box cuts a long name at its width: the tip says the whole of it.
            _clipTip = View.Tooltip(_clip, "Clip");
            Button next = TipButton(IconKind.StepForward, "Next frame (.)", () => _playback.StepFrame(1));
            View.Tooltip(_loop, "Loop");
            _loop.IsOnChanged += on =>
            {
                if (!_syncing)
                    _playback.Loop = on;
            };
            _speed.SelectionChanged += index =>
            {
                if (!_syncing && index >= 0)
                    _playback.Speed = Speeds[index];
            };
            _timeSlider.ValueChanged += value =>
            {
                if (_syncing)
                    return;
                // Scrubbing pauses, so the pose stays where it is dragged to.
                _playback.IsPlaying = false;
                _playback.Time = (float)value;
            };
            _skeleton.CheckedChanged += show => _playback.ShowSkeleton = show;
            _playback.Renderer = ChosenRenderer();
            _animatedModel.SelectedIndex = 0;
            _playback.Model = _tentacle;

            Add(
                Section(
                    "Playback",
                    PlaybackCode,
                    Wrap(_animatedModel, _clip, _skeleton),
                    Wrap(previous, _play, next, _loop, _speed, _timeSlider, _time),
                    _playback
                )
            );
            Add(
                Section(
                    "Options and states",
                    OptionsCode,
                    Wrap(
                        LabelOver("Wireframe", Small(_sample).Mode(RenderMode.Wireframe).Build()),
                        LabelOver("Normals", Small(_sample).Mode(RenderMode.Normals).Build()),
                        LabelOver("UV checker", Small(_sample).Mode(RenderMode.UvChecker).Build()),
                        LabelOver("No grid or axes", Small(_sample).ShowGrid(false).ShowAxes(false).Build()),
                        LabelOver("Background", Small(_sample).Background(new Color(30, 40, 60)).Build()),
                        LabelOver("Empty", Small(null).EmptyText(EmptyText).Build())
                    )
                )
            );
        }

        public IReadOnlyList<string> States { get; } =
        [
            "shaded",
            "unlit",
            "wireframe",
            "wire-shaded",
            "normals",
            "uv-checker",
            "no-grid",
            "background",
            "empty",
            "failed",
            "worst-case",
            "direct3d",
            "direct3d-wireframe",
            "direct3d-uv",
            "direct3d-too-large",
            "no-direct3d",
            "animated",
            "skeleton",
            "direct3d-skeleton",
            "animated-worst-case",
            "editing",
        ];

        private static Button TipButton(IconKind icon, string tip, Action action)
        {
            Button button = View.Button("").Variant(ButtonVariant.Ghost).OnClick(action).Build();
            button.Icon = icon;
            if (tip.Length > 0)
                View.Tooltip(button, tip);
            return button;
        }

        private void ShowPlayback()
        {
            _syncing = true;
            try
            {
                if (!ReferenceEquals(_clipsOf, _playback.Model))
                {
                    _clipsOf = _playback.Model;
                    _clip.SelectedIndex = -1;
                    _clip.Items.Clear();
                    for (int i = 0; i < _playback.Clips.Count; i++)
                        _clip.Items.Add(_playback.Clips[i].Name ?? $"Clip {i}");
                }

                _clip.SelectedIndex = _playback.ClipIndex;
                _clipTip.Text = _clip.SelectedItem is { } clipName ? clipName : "Clip";
                _play.Icon = _playback.IsPlaying ? IconKind.Pause : IconKind.Play;
                _playTip.Text = _playback.IsPlaying ? "Pause (Space)" : "Play (Space)";
                _loop.IsOn = _playback.Loop;
                _speed.SelectedIndex = Array.IndexOf(Speeds, _playback.Speed);
                _timeSlider.Max = _playback.Duration;
                _timeSlider.Value = _playback.Time;
                _time.Text = string.Create(CultureInfo.InvariantCulture, $"{_playback.Time:N2} / {_playback.Duration:N2} s");
            }
            finally
            {
                _syncing = false;
            }
        }

        // The playback view starts afresh, so the first frame it shows is the one the state asks for.
        private void EnterPlayback(string state)
        {
            bool worst = state == "animated-worst-case";
            _playback.Model = null;
            _animatedModel.SelectedIndex = worst ? 1 : 0;
            bool editing = state == "editing";
            _playback.Model =
                worst ? _worstAnimated
                : editing ? _morphing
                : _tentacle;
            _playback.MorphWeights = editing ? new Dictionary<string, float> { ["Bulge"] = 1f } : null;
            _playback.NodeOverrides = editing
                ? new Dictionary<int, NodeTransform>
                {
                    // The sixth joint leans: everything above it follows.
                    [5] = new NodeTransform(
                        new Vector3(0, 0.5f, 0),
                        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.6f),
                        Vector3.One
                    ),
                }
                : null;
            _playback.Markers = editing
                ?
                [
                    new ModelMarker(new Vector3(0, 4, 0), "Rest tip", null),
                    new ModelMarker(new Vector3(0.65f, 2, 0), "Bulge", new Color(255, 200, 60)),
                ]
                : [];
            _playback.Tool = editing ? ModelViewTool.Move : ModelViewTool.Orbit;
            _playback.SelectedNode = editing ? 5 : -1;
            if (editing)
            {
                _playback.ClipIndex = -1;
                _skeleton.IsChecked = true;
                return;
            }

            (int clip, float time) = state switch
            {
                "direct3d-skeleton" => (1, 1.5f),
                "animated-worst-case" => (1, 1800f),
                _ => (0, 0.6f),
            };
            _playback.ClipIndex = clip;
            _playback.IsPlaying = false;
            _playback.Time = time;
            _skeleton.IsChecked = state != "animated";
        }

        public async Task EnterAsync(string state)
        {
            bool playback = state is "animated" or "skeleton" or "direct3d-skeleton" or "animated-worst-case" or "editing";
            ModelView watched = playback ? _playback : _view;
            // Settled when a full frame is shown, or when the view shows a message instead. Empty counts only for the
            // empty state: the playback view passes through it while EnterPlayback swaps its model, and settling there
            // captured the first pass before its frame arrived.
            bool emptyExpected = state == "empty";
            var settled = new TaskCompletionSource();
            void OnFrame(object? sender, EventArgs e)
            {
                if (watched.FrameIsFull)
                    settled.TrySetResult();
            }

            void OnState(object? sender, EventArgs e)
            {
                if (watched.State is ModelViewState.Failed || (emptyExpected && watched.State is ModelViewState.Empty))
                    settled.TrySetResult();
            }

            watched.FrameDrawn += OnFrame;
            watched.StateChanged += OnState;
            try
            {
                _grid.IsChecked = true;
                _axes.IsChecked = true;
                _background.SelectedIndex = 0;
                _mode.SelectedIndex = 0;
                ShowAvailability(state != "no-direct3d" && _direct3D is not null);
                _renderer.SelectedIndex = state.StartsWith("direct3d", StringComparison.Ordinal) || state == "worst-case" ? 1 : 0;
                int model = state switch
                {
                    "empty" => 3,
                    "failed" or "direct3d-too-large" => 2,
                    "worst-case" => 1,
                    _ => 0,
                };
                if (_model.SelectedIndex != model)
                    _model.SelectedIndex = model;
                ShowModel(model);
                if (playback)
                    EnterPlayback(state);

                switch (state)
                {
                    case "unlit":
                        _mode.SelectedIndex = 1;
                        break;
                    case "wireframe":
                        _mode.SelectedIndex = 2;
                        break;
                    case "wire-shaded":
                        _mode.SelectedIndex = 3;
                        break;
                    case "normals":
                    case "worst-case":
                        _mode.SelectedIndex = 4;
                        break;
                    case "direct3d-wireframe":
                        _mode.SelectedIndex = 2;
                        break;
                    case "uv-checker":
                    case "direct3d-uv":
                        _mode.SelectedIndex = 5;
                        break;
                    case "no-grid":
                        _grid.IsChecked = false;
                        _axes.IsChecked = false;
                        break;
                    case "background":
                        _background.SelectedIndex = 2;
                        break;
                }

                for (Control? ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
                {
                    if (ancestor is ScrollViewer page)
                    {
                        page.ScrollIntoView(
                            state == "no-direct3d" ? _renderer
                            : playback ? _playback
                            : _view
                        );
                        // The playback controls stay in view above the model, also where they wrap, and so does the
                        // playground's status line above its view.
                        if (playback)
                            page.ScrollIntoView(_animatedModel);
                        else if (state != "no-direct3d")
                            page.ScrollIntoView(_status);
                        break;
                    }
                }

                await Task.WhenAny(settled.Task, Task.Delay(FrameWait));
            }
            finally
            {
                watched.FrameDrawn -= OnFrame;
                watched.StateChanged -= OnState;
            }
        }

        private void ShowModel(int index)
        {
            switch (index)
            {
                case 0:
                    _view.Renderer = ChosenRenderer();
                    _view.Model = _sample;
                    break;
                case 1:
                    _view.Renderer = ChosenRenderer();
                    _view.Model = Bare();
                    break;
                case 2:
                    _view.Renderer = new SoftwareRenderer { MaxTriangles = 1_000 };
                    _view.Model = _sample;
                    break;
                default:
                    _view.Model = null;
                    break;
            }
        }

        private IModelRenderer ChosenRenderer() =>
            _renderer.SelectedIndex == 1 && _renderer.Enabled && _direct3D is { } direct3D ? direct3D : _software;

        // Without a device the switch stays on Software and says why; "no-direct3d" shows this on any machine.
        private void ShowAvailability(bool available)
        {
            if (!available)
                _renderer.SelectedIndex = 0;
            _renderer.Enabled = available;
            _rendererNote.Visible = !available;
        }

        protected override void OnDisposing()
        {
            // The view, a child, is disposed first, so no frame is drawn with the renderer after this.
            _direct3D?.Dispose();
            base.OnDisposing();
        }

        private void ShowStatus() =>
            _status.Text = _view.State switch
            {
                ModelViewState.Ready =>
                    $"{_view.TriangleCount:N0} {(_view.TriangleCount == 1 ? "triangle" : "triangles")}  ·  {(_view.Renderer is Direct3DRenderer ? "Direct3D 11" : "Software")}"
                        + $"  ·  {(_view.FrameIsFull ? "full frame" : "moving")}",
                ModelViewState.Preparing => "Preparing",
                ModelViewState.Failed => "Failed",
                _ => "No model",
            };
    }
}
