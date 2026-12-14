namespace Darkraise.Win32UI.Tests;

using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The view under test is 200 by 100 at a UI scale of 1, with no border, so its content box is its bounds. Its work
/// runs where the test says: at once unless a test queues it, and posts back at once.
/// </summary>
[Collection("ThemeManager")]
public class ModelViewTests
{
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkHome = 0x24;
    private const int VkF = 0x46;
    private const int VkPlus = 0xBB;
    private const int VkMinus = 0xBD;

    private static readonly ModelBounds Box = new(new Vector3(-1, 0, -1), new Vector3(1, 2, 1));

    public ModelViewTests() => ThemeManager.Initialize();

    internal static ModelView Make(FakeRenderer renderer, Queue<Action>? work = null)
    {
        var view = new ModelView
        {
            Width = 200,
            Height = 100,
            Renderer = renderer,
            RunForTest = work is null ? action => action() : work.Enqueue,
            PostForTest = action => action(),
            QualityForTest = (_, moving) => moving ? new RenderQuality(0.5f, 1) : new RenderQuality(1, 2),
        };
        view.IsVisualNode = true;
        view.ArrangeOverride(new Rectangle(0, 0, 200, 100));
        return view;
    }

    private static ModelView Shown(FakeRenderer renderer)
    {
        var view = Make(renderer);
        view.Model = new Model();
        return view;
    }

    internal static RecordingDrawingContext Paint(ModelView view)
    {
        var ctx = new RecordingDrawingContext();
        view.PaintContentForTest(ctx, view.LocalContentBox());
        return ctx;
    }

    internal static void Tick(ModelView view, float ms) => ((IFrameTickable)view).OnFrameTick(ms);

    private static void Drag(ModelView view, MouseButton button, int dx, int dy)
    {
        view.OnMouseDown(button, 100, 50);
        view.OnMouseMove(100 + dx, 50 + dy);
        view.OnMouseUp(button, 100 + dx, 50 + dy);
    }

    private static float Distance(ModelCamera camera) => Vector3.Distance(camera.Position, camera.Target);

    [Fact]
    public void WithoutAModel_TheViewShowsTheEmptyText_AndDrawsNothing()
    {
        var renderer = new FakeRenderer();
        var view = Make(renderer);
        view.EmptyText = "Select a model";

        RecordingDrawingContext ctx = Paint(view);

        Assert.Equal(ModelViewState.Empty, view.State);
        Assert.Contains(ctx.Texts, t => t.Text == "Select a model");
        Assert.Empty(ctx.Images);
        Assert.Empty(renderer.Renders);
    }

    [Fact]
    public void AModel_IsPreparedAndDrawnAtRestQuality_FillingTheView()
    {
        var renderer = new FakeRenderer();

        var view = Shown(renderer);

        Assert.Equal(ModelViewState.Ready, view.State);
        FakeRenderer.Call render = Assert.Single(renderer.Renders);
        Assert.Equal((200, 100, 2), (render.Width, render.Height, render.Options.Supersampling));
        RecordingDrawingContext.RecordedImage image = Assert.Single(Paint(view).Images);
        Assert.Equal((0f, 0f, 200f, 100f), (image.DestX, image.DestY, image.DestW, image.DestH));
    }

    [Fact]
    public void WhileTheModelIsPrepared_TheViewSaysSo()
    {
        var work = new Queue<Action>();
        var view = Make(new FakeRenderer(), work);

        view.Model = new Model();

        Assert.Equal(ModelViewState.Preparing, view.State);
        Assert.Contains(Paint(view).Texts, t => t.Text == "Preparing model…");
    }

    [Fact]
    public void AModelThatCannotBePrepared_ShowsTheReason()
    {
        var renderer = new FakeRenderer
        {
            PrepareFailure = new ModelLimitExceededException("The scene draws too many triangles."),
        };

        var view = Shown(renderer);

        Assert.Equal(ModelViewState.Failed, view.State);
        Assert.Equal("The scene draws too many triangles.", view.FailureText);
        Assert.Contains(Paint(view).Texts, t => t.Text == "The scene draws too many triangles.");
        Assert.Empty(renderer.Renders);
    }

    [Fact]
    public void ALeftDrag_OrbitsTheCamera_AboutTheTarget()
    {
        var view = Shown(new FakeRenderer());
        ModelCamera before = view.Camera;
        int changes = 0;
        view.ViewChanged += (_, _) => changes++;

        Drag(view, MouseButton.Left, 50, 0);

        Assert.NotEqual(before.Position, view.Camera.Position);
        Assert.Equal(before.Target, view.Camera.Target);
        Assert.Equal(Distance(before), Distance(view.Camera), 1e-3f);
        Assert.True(view.Camera.Position.X < before.Position.X, "dragging right turns the camera to the left");
        Assert.True(changes > 0);
    }

    [Fact]
    public void AMiddleDrag_PansTheTarget()
    {
        var view = Shown(new FakeRenderer());
        ModelCamera before = view.Camera;

        Drag(view, MouseButton.Middle, 20, 0);

        Assert.NotEqual(before.Target, view.Camera.Target);
        Assert.Equal(before.Position - before.Target, view.Camera.Position - view.Camera.Target);
    }

    [Fact]
    public void TheWheel_MovesTheCameraByATenthANotch()
    {
        var view = Shown(new FakeRenderer());
        float before = Distance(view.Camera);

        view.OnMouseWheel(new MouseWheelInput(120, false, KeyModifiers.None, 100, 50));

        Assert.Equal(before / 1.1f, Distance(view.Camera), 1e-3f);
    }

    [Fact]
    public void TheKeys_TurnAndZoomTheCamera()
    {
        var view = Shown(new FakeRenderer());
        ModelCamera start = view.Camera;

        view.OnKeyDown(VkPlus);
        Assert.Equal(Distance(start) / 1.1f, Distance(view.Camera), 1e-3f);
        view.OnKeyDown(VkMinus);
        Assert.Equal(Distance(start), Distance(view.Camera), 1e-3f);

        view.OnKeyDown(VkLeft);
        Vector3 a = Vector3.Normalize(new Vector3(start.Position.X - start.Target.X, 0, start.Position.Z - start.Target.Z));
        Vector3 b = Vector3.Normalize(
            new Vector3(view.Camera.Position.X - start.Target.X, 0, view.Camera.Position.Z - start.Target.Z)
        );
        Assert.Equal(15f, MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1)) * 180 / MathF.PI, 0.01f);

        float height = view.Camera.Position.Y;
        view.OnKeyDown(VkUp);
        Assert.True(view.Camera.Position.Y < height, "Up lowers the camera, as dragging up does");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FrameAndReset_ReturnToTheFramingDistance_KeepingOrDroppingTheDirection(bool reset)
    {
        var view = Shown(new FakeRenderer());
        ModelCamera start = view.Camera;
        Drag(view, MouseButton.Left, 40, 10);
        Drag(view, MouseButton.Middle, 30, 0);
        view.OnKeyDown(VkPlus);
        Vector3 direction = Vector3.Normalize(view.Camera.Position - view.Camera.Target);

        view.OnKeyDown(reset ? VkHome : VkF);

        Assert.Equal(start.Target, view.Camera.Target);
        Assert.Equal(Distance(start), Distance(view.Camera), 1e-3f);
        Vector3 now = Vector3.Normalize(view.Camera.Position - view.Camera.Target);
        Vector3 expected = reset ? Vector3.Normalize(start.Position - start.Target) : direction;
        Assert.True(Vector3.Distance(expected, now) < 1e-4f, $"{now} for {expected}");
    }

    [Fact]
    public void ADoubleClick_FramesTheModel()
    {
        var view = Shown(new FakeRenderer());
        float framing = Distance(view.Camera);
        view.OnKeyDown(VkPlus);

        view.OnMouseDoubleClick(MouseButton.Left, 100, 50);

        Assert.Equal(framing, Distance(view.Camera), 1e-3f);
    }

    [Fact]
    public void InMotion_FramesUseTheMovingQuality_AndAFullFrameFollows150msAfterTheLastMove()
    {
        var renderer = new FakeRenderer();
        var view = Shown(renderer);

        Drag(view, MouseButton.Left, 10, 0);
        FakeRenderer.Call moving = renderer.Renders[^1];
        Assert.Equal((100, 50, 1), (moving.Width, moving.Height, moving.Options.Supersampling));
        RecordingDrawingContext.RecordedImage stretched = Assert.Single(Paint(view).Images);
        Assert.Equal((100, 50, 200f, 100f), (stretched.PixelWidth, stretched.PixelHeight, stretched.DestW, stretched.DestH));

        int count = renderer.Renders.Count;
        Tick(view, 100);
        Assert.Equal(count, renderer.Renders.Count);
        Tick(view, 60);

        FakeRenderer.Call rest = Assert.Single(renderer.Renders.Skip(count));
        Assert.Equal((200, 100, 2), (rest.Width, rest.Height, rest.Options.Supersampling));
        Assert.Equal(moving.Camera, rest.Camera);
    }

    [Fact]
    public void EachFrameShown_IsAnnounced_SayingWhetherItIsAFullOne()
    {
        var view = Make(new FakeRenderer());
        var full = new List<bool>();
        view.FrameDrawn += (_, _) => full.Add(view.FrameIsFull);

        view.Model = new Model();
        Drag(view, MouseButton.Left, 10, 0);
        Tick(view, 200);

        Assert.Equal([true, false, true], full);
    }

    [Fact]
    public void WhileAFrameIsDrawn_OnlyTheNewestCameraIsDrawnNext()
    {
        var work = new Queue<Action>();
        var renderer = new FakeRenderer();
        var view = Make(renderer, work);
        view.Model = new Model();
        work.Dequeue()();
        Assert.Single(work);

        Drag(view, MouseButton.Left, 10, 0);
        Drag(view, MouseButton.Left, 10, 0);
        Drag(view, MouseButton.Left, 10, 0);
        Assert.Single(work);

        work.Dequeue()();
        Action next = Assert.Single(work);
        next();

        Assert.Equal(2, renderer.Renders.Count);
        Assert.Equal(view.Camera, renderer.Renders[^1].Camera);
    }

    [Fact]
    public void TheModeGridAndBackground_ReachTheRenderer()
    {
        var renderer = new FakeRenderer();
        var view = Shown(renderer);
        RenderOptions first = renderer.Renders[^1].Options;
        Color sunken = ThemeManager.Current.SurfaceSunken;
        Assert.Equal(new RenderColor(sunken.R, sunken.G, sunken.B, 255), first.Background);
        Assert.Equal(FloorGrid.For(Box), first.Grid);
        Assert.Equal(RenderMode.Shaded, first.Mode);

        view.Mode = RenderMode.Wireframe;
        view.ShowGrid = false;
        view.BackgroundColor = new Color(10, 20, 30);

        RenderOptions last = renderer.Renders[^1].Options;
        Assert.Equal(RenderMode.Wireframe, last.Mode);
        Assert.Null(last.Grid);
        Assert.Equal(new RenderColor(10, 20, 30, 255), last.Background);
        Assert.True(last.WireColor.R > 128, "a light wire on a dark background");
        view.BackgroundColor = new Color(240, 240, 240);
        Assert.True(renderer.Renders[^1].Options.WireColor.R < 128, "a dark wire on a light background");
    }

    [Fact]
    public void ANewModel_IsShownAtTheDefaultView_AndTheOldOneIsDisposed()
    {
        var renderer = new FakeRenderer();
        var view = Shown(renderer);
        ModelCamera start = view.Camera;
        Drag(view, MouseButton.Left, 40, 10);

        view.Model = new Model();

        Assert.True(renderer.Prepared[0].Disposed);
        Assert.False(renderer.Prepared[1].Disposed);
        Assert.Equal(start, view.Camera);
    }

    [Fact]
    public void AnotherRenderer_PreparesTheModelAgain_AndDrawsIt()
    {
        var first = new FakeRenderer();
        var view = Shown(first);
        var second = new FakeRenderer();

        view.Renderer = second;

        Assert.True(first.Prepared[0].Disposed);
        Assert.Single(second.Prepared);
        Assert.Single(second.Renders);
    }

    [Fact]
    public void AnotherRenderer_KeepsTheCamera()
    {
        var view = Shown(new FakeRenderer());
        Drag(view, MouseButton.Left, 40, 10);
        view.OnMouseWheel(new MouseWheelInput(240, false, KeyModifiers.None, 100, 50));
        ModelCamera camera = view.Camera;

        var second = new FakeRenderer();
        view.Renderer = second;

        Assert.Equal(camera, view.Camera);
        Assert.Equal(camera, second.Renders[^1].Camera);
    }

    [Fact]
    public void AnotherRenderer_WhileTheModelIsFirstPrepared_StillFramesTheModel()
    {
        ModelCamera framed = Shown(new FakeRenderer()).Camera;
        var work = new Queue<Action>();
        var view = Make(new FakeRenderer(), work);
        view.Model = new Model();

        view.Renderer = new FakeRenderer();
        while (work.TryDequeue(out Action? next))
            next();

        Assert.Equal(framed, view.Camera);
    }

    [Fact]
    public void Disposing_DisposesThePreparedModel()
    {
        var renderer = new FakeRenderer();
        var view = Shown(renderer);

        view.Dispose();

        Assert.True(renderer.Prepared[0].Disposed);
    }

    [Fact]
    public void Resizing_KeepsTheCamera_AndDrawsAtTheNewSize()
    {
        var renderer = new FakeRenderer();
        var view = Shown(renderer);
        Drag(view, MouseButton.Left, 40, 10);
        ModelCamera camera = view.Camera;

        view.ArrangeOverride(new Rectangle(0, 0, 300, 120));
        Tick(view, 200);

        Assert.Equal(camera, view.Camera);
        Assert.Equal((300, 120), (renderer.Renders[^1].Width, renderer.Renders[^1].Height));
    }

    [Fact]
    public void TheGizmo_ShowsTheAxesAsTheCameraSeesThem_AndCanBeHidden()
    {
        var view = Shown(new FakeRenderer());

        (float X, float Y) origin = ModelView.GizmoOriginForTest(view.LocalContentBox());
        var ends = view.GizmoForTest(view.LocalContentBox()).ToDictionary(end => end.Label);

        Assert.Equal(origin.X, ends["Y"].X, 0.5f);
        Assert.True(ends["Y"].Y < origin.Y - 10, "Y points up");
        Assert.True(ends["X"].X > origin.X + 10, "X points right in the default view");
        Assert.Contains(Paint(view).Texts, t => t.Text == "Y");

        view.ShowAxes = false;
        Assert.DoesNotContain(Paint(view).Texts, t => t.Text == "Y");
    }

    [Fact]
    public void KeyboardFocus_ShowsTheFocusRing()
    {
        var view = Shown(new FakeRenderer());
        Assert.Null(view.CurrentBoxStyle.FocusRing);

        view.IsFocusVisible = true;

        Assert.Equal(FocusRing.Default(ThemeManager.Current), view.CurrentBoxStyle.FocusRing);
    }

    internal sealed class FakeRenderer : IModelRenderer
    {
        public readonly record struct Call(int Width, int Height, ModelCamera Camera, RenderOptions Options);

        public List<Call> Renders { get; } = [];

        public List<FakePrepared> Prepared { get; } = [];

        /// <summary>"pose" and "render", in the order the prepared models saw them.</summary>
        public List<string> Events { get; } = [];

        public Exception? PrepareFailure { get; init; }

        public IPreparedModel Prepare(Model model, CancellationToken cancellationToken = default)
        {
            if (PrepareFailure is { } failure)
                throw failure;
            var prepared = new FakePrepared(Events);
            Prepared.Add(prepared);
            return prepared;
        }

        public void Render(
            IPreparedModel model,
            ModelCamera camera,
            PixelBuffer target,
            RenderOptions options,
            CancellationToken cancellationToken = default
        )
        {
            Assert.False(((FakePrepared)model).Disposed);
            Events.Add("render");
            Renders.Add(new Call(target.Width, target.Height, camera, options));
        }
    }

    internal sealed class FakePrepared(List<string> events) : IPreparedModel
    {
        /// <summary>The world transforms of each pose, in order.</summary>
        public List<System.Numerics.Matrix4x4[]> Poses { get; } = [];

        public ModelBounds Bounds => Box;

        public long TriangleCount => 12;

        public ModelLoadReport Report => ModelLoadReport.Empty;

        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;

        public void Pose(ReadOnlySpan<System.Numerics.Matrix4x4> world)
        {
            Assert.False(Disposed);
            events.Add("pose");
            Poses.Add(world.ToArray());
        }

        public void Pose(ReadOnlySpan<System.Numerics.Matrix4x4> world, ModelMorphWeights? morphs) => Pose(world);
    }
}

/// <summary>Shift turns a left drag into a pan; the key state is process-wide, hence the collection.</summary>
[Collection("LiveInputState")]
public class ModelViewShiftTests
{
    [Fact]
    public void ALeftDragWithShift_PansTheTarget()
    {
        var view = new ModelView
        {
            Width = 200,
            Height = 100,
            Renderer = new ModelViewTests.FakeRenderer(),
            RunForTest = action => action(),
            PostForTest = action => action(),
        };
        view.IsVisualNode = true;
        view.ArrangeOverride(new Rectangle(0, 0, 200, 100));
        view.Model = new Model();
        ModelCamera before = view.Camera;

        InputState.KeyDownOverrideForTest = key => key == 0x10;
        try
        {
            view.OnMouseDown(MouseButton.Left, 100, 50);
            view.OnMouseMove(120, 50);
            view.OnMouseUp(MouseButton.Left, 120, 50);
        }
        finally
        {
            InputState.KeyDownOverrideForTest = null;
        }

        Assert.NotEqual(before.Target, view.Camera.Target);
        Assert.Equal(before.Position - before.Target, view.Camera.Position - view.Camera.Target);
    }
}
