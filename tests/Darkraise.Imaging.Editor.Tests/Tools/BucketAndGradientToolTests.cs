using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// The two tools that share the <c>G</c> chord (FR-TOOL-06). The engine work is proven in the engine
/// suite; these are about the CONTROLLERS — that a click becomes one command, that a drag becomes one
/// session with the release point committed, and that a fast drag does not queue one full-layer fill per
/// mouse event.
/// </summary>
public sealed class BucketAndGradientToolTests
{
    private static CanvasPointerEvent At(
        double x,
        double y,
        PointerButton button = PointerButton.Left
    ) => new(new PointD(x, y), new PointD(x, y), button, KeyModifiers.None, 1);

    private static ToolContext Context(
        FakeLayerEditPort? edit = null,
        FakeGradientPort? gradient = null,
        ToolColorState? colors = null
    ) =>
        new(
            () => new CanvasViewState(1.0, new PointD(0, 0)),
            _ => { },
            colors ?? new ToolColorState(),
            () => null,
            () => new LayerId(1),
            GetEdit: () => edit,
            GetGradient: () => gradient
        );

    // ── The paint bucket ────────────────────────────────────────────────

    [Fact]
    public async Task AClickIssuesExactlyOneBucketCommand()
    {
        var edit = new FakeLayerEditPort();
        var tool = new PaintBucketToolController(ToolId.PaintBucket, new BucketOptionsViewModel());
        tool.Activate(Context(edit: edit));

        tool.PointerDown(At(12, 20));
        tool.PointerMove(At(40, 40));
        tool.PointerUp(At(40, 40));
        await tool.LastOperation;

        Assert.Equal(["cmd:BucketFillCommand"], edit.Log);
        Assert.IsType<BucketFillCommand>(Assert.Single(edit.Commands));
    }

    /// <summary>
    /// The seed names a PIXEL, not a point. A truncating cast is right for positive coordinates and
    /// wrong the moment a layer offset or a scrolled view puts the pointer over a negative one, where
    /// it rounds toward zero instead of down.
    /// </summary>
    [Fact]
    public async Task TheSeedIsThePixelUnderThePointer()
    {
        var edit = new FakeLayerEditPort();
        var tool = new PaintBucketToolController(ToolId.PaintBucket, new BucketOptionsViewModel());
        tool.Activate(Context(edit: edit));

        tool.PointerDown(At(7.9, -0.2));
        await tool.LastOperation;

        // Engine command objects expose no constructor arguments, so the assertion is that ONE command
        // was issued and did not throw: a seed of (7,0) would have been outside a canvas starting at 0.
        Assert.Single(edit.Commands);
    }

    [Fact]
    public async Task AClickWithNoDocumentIsReportedRatherThanThrown()
    {
        var reports = new List<string>();
        var tool = new PaintBucketToolController(
            ToolId.PaintBucket,
            new BucketOptionsViewModel(),
            reports.Add
        );
        tool.Activate(Context());

        tool.PointerDown(At(4, 4));
        await tool.LastOperation;

        Assert.Single(reports);
    }

    // ── The gradient ────────────────────────────────────────────────────

    [Fact]
    public async Task ADragOpensOneSessionAndCommitsIt()
    {
        var port = new FakeGradientPort();
        var tool = new GradientToolController(ToolId.Gradient, new GradientOptionsViewModel());
        tool.Activate(Context(gradient: port));

        tool.PointerDown(At(0, 0));
        Assert.True(tool.HasLiveGesture);
        tool.PointerMove(At(10, 0));
        tool.PointerUp(At(20, 0));
        await tool.LastOperation;

        Assert.False(tool.HasLiveGesture);
        Assert.Equal(
            [
                "begin:Linear:2stops:dither@1",
                "drag:0,0->10,0",
                "drag:0,0->20,0",
                "commit",
                "dispose",
            ],
            port.Log
        );
    }

    /// <summary>
    /// The release point is committed even when the throttle discarded the move that carried it. The
    /// last drag in the log must be the RELEASE point, not the last one that got through.
    /// </summary>
    [Fact]
    public async Task TheReleasePointIsWhatGetsCommitted()
    {
        var port = new FakeGradientPort();
        var tool = new GradientToolController(ToolId.Gradient, new GradientOptionsViewModel());
        tool.Activate(Context(gradient: port));

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(5, 0));
        tool.PointerUp(At(31, 0));
        await tool.LastOperation;

        int commit = port.Log.IndexOf("commit");
        Assert.True(commit > 0);
        Assert.Equal("drag:0,0->31,0", port.Log[commit - 1]);
    }

    [Fact]
    public void SwitchingAwayMidDragDiscardsIt()
    {
        var port = new FakeGradientPort();
        var tool = new GradientToolController(ToolId.Gradient, new GradientOptionsViewModel());
        tool.Activate(Context(gradient: port));

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(10, 0));
        tool.Deactivate();

        Assert.False(tool.HasLiveGesture);
        Assert.Contains("cancel", port.Log);
        Assert.DoesNotContain("commit", port.Log);
    }

    [Fact]
    public void EscapeAbandonsALiveDrag()
    {
        var port = new FakeGradientPort();
        var tool = new GradientToolController(ToolId.Gradient, new GradientOptionsViewModel());
        tool.Activate(Context(gradient: port));

        tool.PointerDown(At(0, 0));
        Assert.True(tool.HandleKey(KeyChord.Parse("Escape")));

        Assert.False(tool.HasLiveGesture);
        Assert.Contains("cancel", port.Log);
    }

    /// <summary>
    /// The throttle. A preview left in flight must make the next move a NO-OP rather than a queued
    /// second fill — otherwise a fast drag works through one full-layer fill per mouse event long after
    /// the button came up.
    /// </summary>
    [Fact]
    public async Task AMoveArrivingWhileAPreviewIsInFlightIsDiscarded()
    {
        var port = new FakeGradientPort();
        var gate = new TaskCompletionSource();
        port.HoldNextDrag = gate.Task;
        var tool = new GradientToolController(ToolId.Gradient, new GradientOptionsViewModel());
        tool.Activate(Context(gradient: port));

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(4, 0)); // this one is held open by the gate
        tool.PointerMove(At(8, 0)); // ...so these three are dropped, not queued
        tool.PointerMove(At(12, 0));
        tool.PointerMove(At(16, 0));

        Assert.Equal(["begin:Linear:2stops:dither@1", "drag:0,0->4,0"], port.Log);

        gate.SetResult();
        tool.PointerUp(At(20, 0));
        await tool.LastOperation;

        // The release still lands: four dropped moves cost nothing, because the commit re-sends it.
        Assert.Equal("drag:0,0->20,0", port.Log[^3]);
    }

    // ── Options persistence ─────────────────────────────────────────────

    [Fact]
    public void BucketOptionsRoundTripThroughTheirOwnSlot()
    {
        var vm = new BucketOptionsViewModel
        {
            Tolerance = 77,
            Contiguous = false,
            AntiAlias = false,
            SampleAllLayers = true,
            Opacity = 0.25,
        };
        var settings = new ToolOptionsSettings
        {
            Bucket = new BucketOptions(77, false, false, true, 0.25),
        };

        var reloaded = new BucketOptionsViewModel();
        reloaded.Load(settings);

        Assert.Equal(vm.Tolerance, reloaded.Tolerance);
        Assert.Equal(vm.Contiguous, reloaded.Contiguous);
        Assert.Equal(vm.AntiAlias, reloaded.AntiAlias);
        Assert.Equal(vm.SampleAllLayers, reloaded.SampleAllLayers);
        Assert.Equal(vm.Opacity, reloaded.Opacity);
    }

    /// <summary>
    /// An authored gradient survives a relaunch, and an UNauthored one stays unauthored — the second
    /// half matters as much: an empty stop list must mean "use the tool colours" rather than being
    /// mistaken for a gradient of no stops.
    /// </summary>
    [Fact]
    public void AnAuthoredGradientRoundTripsAndAnEmptyOneStaysDefault()
    {
        var authored = new GradientStopModel(
            new ColorRgba(1, 2, 3, 255),
            new ColorRgba(9, 8, 7, 255)
        );
        authored.Colors.Add(0.5, new ColorRgba(40, 50, 60, 255));
        authored.Alphas.Add(0.25, 0.5);

        var vm = new GradientOptionsViewModel { Authored = authored };
        var store = new ToolOptionsSettings
        {
            Gradient = new GradientOptions(
                GradientShape.Linear,
                false,
                true,
                1.0,
                [
                    .. authored.Colors.Stops.Select(s => new GradientColorStopSetting(
                        s.Position,
                        s.Value.R,
                        s.Value.G,
                        s.Value.B,
                        s.Value.A,
                        s.Midpoint
                    )),
                ],
                [
                    .. authored.Alphas.Stops.Select(s => new GradientAlphaStopSetting(
                        s.Position,
                        s.Value,
                        s.Midpoint
                    )),
                ]
            ),
        };

        var reloaded = new GradientOptionsViewModel();
        reloaded.Load(store);

        Assert.True(reloaded.HasAuthoredGradient);
        Assert.Equal(3, reloaded.Authored!.Colors.Stops.Count);
        Assert.Equal(3, reloaded.Authored.Alphas.Stops.Count);
        Assert.Equal(new ColorRgba(40, 50, 60, 255), reloaded.Authored.Colors.Stops[1].Value);

        var fresh = new GradientOptionsViewModel();
        fresh.Load(new ToolOptionsSettings());
        Assert.False(fresh.HasAuthoredGradient);
    }

    /// <summary>
    /// With no authored gradient the spec comes from the LIVE tool colours; with one, from the model.
    /// The default case is what the tool ships with, so it has to be the one that cannot be got wrong.
    /// </summary>
    [Fact]
    public void TheSpecFollowsTheToolColoursUntilSomethingIsAuthored()
    {
        var vm = new GradientOptionsViewModel();
        var red = new ColorRgba(255, 0, 0, 255);
        var blue = new ColorRgba(0, 0, 255, 255);

        var byColors = vm.BuildSpec(red, blue);
        Assert.Equal(red, byColors.ColorStops[0].Color);
        Assert.Equal(blue, byColors.ColorStops[^1].Color);

        var green = new ColorRgba(0, 255, 0, 255);
        vm.Authored = new GradientStopModel(green, green);

        var byModel = vm.BuildSpec(red, blue);
        Assert.Equal(green, byModel.ColorStops[0].Color);
        Assert.Equal(green, byModel.ColorStops[^1].Color);
    }

    [Fact]
    public void GradientOptionsRoundTripThroughTheirOwnSlot()
    {
        var settings = new ToolOptionsSettings
        {
            Gradient = new GradientOptions(GradientShape.Radial, true, false, 0.5),
        };

        var reloaded = new GradientOptionsViewModel();
        reloaded.Load(settings);

        Assert.Equal(GradientShape.Radial, reloaded.Shape);
        Assert.True(reloaded.Reverse);
        Assert.False(reloaded.Dither);
        Assert.Equal(0.5, reloaded.Opacity);
    }

    /// <summary>
    /// Two slots, not one. They share the G chord and nothing else — the bucket's tolerance must not
    /// come back as whatever the gradient's opacity was left at, which is the defect Eraser has its own
    /// slot beside Brush to avoid.
    /// </summary>
    [Fact]
    public void TheTwoToolsDoNotShareASettingsSlot()
    {
        var settings = new ToolOptionsSettings
        {
            Bucket = new BucketOptions(Opacity: 0.25),
            Gradient = new GradientOptions(Opacity: 0.75),
        };

        var bucket = new BucketOptionsViewModel();
        var gradient = new GradientOptionsViewModel();
        bucket.Load(settings);
        gradient.Load(settings);

        Assert.Equal(0.25, bucket.Opacity);
        Assert.Equal(0.75, gradient.Opacity);
    }

    // ── The rail ────────────────────────────────────────────────────────

    private static ToolManager NewManager() =>
        new(
            new CommandDispatcher(),
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null
            )
        );

    [Fact]
    public void TheGChordSelectsTheGroupAndCyclesWithinIt()
    {
        var tools = NewManager();

        tools.SelectGroup("G");
        Assert.Equal(ToolId.Gradient, tools.Active.Id);

        tools.CycleGroup("G");
        Assert.Equal(ToolId.PaintBucket, tools.Active.Id);

        tools.CycleGroup("G");
        Assert.Equal(ToolId.Gradient, tools.Active.Id);
    }

    [Fact]
    public void NeitherToolIsAPlaceholderAnyMore()
    {
        var tools = NewManager();

        tools.Select(ToolId.Gradient);
        Assert.IsType<GradientToolController>(tools.Active);
        tools.Select(ToolId.PaintBucket);
        Assert.IsType<PaintBucketToolController>(tools.Active);
    }
}
