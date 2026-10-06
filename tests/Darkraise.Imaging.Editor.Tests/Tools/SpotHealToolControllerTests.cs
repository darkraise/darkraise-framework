using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// FR-TOOL-08's spot heal controller: what a click or drag hands the heal seam, and how long its mark
/// stays on the canvas.
/// </summary>
public sealed class SpotHealToolControllerTests
{
    private static readonly KeyChord Escape = new(0x1B, false, false, false);

    private static CanvasPointerEvent At(
        double x,
        double y,
        PointerButton button = PointerButton.Left
    ) => new(new PointD(x, y), new PointD(x, y), button, KeyModifiers.None, 1);

    private sealed class Harness
    {
        public List<SpotHealRequest> Requests { get; } = [];
        public List<TaskCompletionSource<bool>> Heals { get; } = [];
        public List<string> Reports { get; } = [];
        public int Invalidations { get; set; }
        public LayerId? Target { get; set; } = new LayerId(3);
        public SpotHealOptionsViewModel Options { get; } = new() { Size = 20, Hardness = 1 };
        public SpotHealToolController Tool { get; }

        public Harness()
        {
            Tool = new SpotHealToolController(ToolId.SpotHeal, Options, Reports.Add);
            Tool.Activate(
                new ToolContext(
                    () => new CanvasViewState(1.0, new PointD(0, 0)),
                    _ => { },
                    new ToolColorState(),
                    () => null,
                    () => Target,
                    Invalidate: () => Invalidations++,
                    HealSpot: request =>
                    {
                        Requests.Add(request);
                        var heal = new TaskCompletionSource<bool>();
                        Heals.Add(heal);
                        return heal.Task;
                    }
                )
            );
        }
    }

    [Fact]
    public void AClickHealsADiscAtThePointer()
    {
        var h = new Harness();
        h.Options.SampleAllLayers = true;
        h.Options.Hardness = 0.5;

        h.Tool.PointerDown(At(40, 60));
        h.Tool.PointerUp(At(40, 60));

        var request = Assert.Single(h.Requests);
        Assert.Equal(new LayerId(3), request.Target);
        Assert.Equal([new PointD(40, 60)], request.Path);
        Assert.Equal(10, request.Radius);
        Assert.Equal(0.5f, request.Hardness);
        Assert.True(request.SampleAllLayers);
    }

    [Fact]
    public void ADragHealsAlongItsPath_SkippingPointsUnderAPixelApart()
    {
        var h = new Harness();

        h.Tool.PointerDown(At(10, 10));
        h.Tool.PointerMove(At(10.4, 10));
        h.Tool.PointerMove(At(20, 10));
        h.Tool.PointerMove(At(30, 15));
        h.Tool.PointerUp(At(30, 15));

        Assert.Equal(
            [new PointD(10, 10), new PointD(20, 10), new PointD(30, 15)],
            Assert.Single(h.Requests).Path
        );
    }

    [Fact]
    public void WithNoTargetLayerTheToolSaysSoAndHealsNothing()
    {
        var h = new Harness { Target = null };

        h.Tool.PointerDown(At(10, 10));
        h.Tool.PointerUp(At(10, 10));

        Assert.Empty(h.Requests);
        Assert.Equal(SpotHealToolController.NoLayer, Assert.Single(h.Reports));
    }

    [Fact]
    public void EscapeDuringADragDropsTheStroke()
    {
        var h = new Harness();
        h.Tool.PointerDown(At(10, 10));
        h.Tool.PointerMove(At(20, 10));

        Assert.True(h.Tool.HandleKey(Escape));
        h.Tool.PointerUp(At(20, 10));

        Assert.Empty(h.Requests);
        Assert.False(h.Tool.IsStroking);
        Assert.Equal(1, h.Invalidations);
    }

    [Fact]
    public void EscapeWithNoStrokeIsNotTheTools()
    {
        var h = new Harness();

        Assert.False(h.Tool.HandleKey(Escape));
    }

    [Fact]
    public void ARightClickDoesNotHeal()
    {
        var h = new Harness();

        h.Tool.PointerDown(At(10, 10, PointerButton.Right));
        h.Tool.PointerUp(At(10, 10, PointerButton.Right));

        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task TheMarkStaysUntilItsHealEnds_LandedOrNot()
    {
        var h = new Harness();
        h.Tool.PointerDown(At(10, 10));
        h.Tool.PointerUp(At(10, 10));
        h.Tool.PointerDown(At(50, 50));
        h.Tool.PointerUp(At(50, 50));

        // The second stroke is accepted while the first is still pending: the runner queues them.
        Assert.Equal(2, h.Requests.Count);
        Assert.Equal(2, h.Tool.PendingCount);

        h.Heals[0].SetResult(true);
        await WaitUntil(() => h.Tool.PendingCount == 1);
        h.Heals[1].SetResult(false);
        await WaitUntil(() => h.Tool.PendingCount == 0);
        Assert.True(h.Invalidations >= 2);
    }

    [Fact]
    public void DeactivatingDropsTheLiveStroke()
    {
        var h = new Harness();
        h.Tool.PointerDown(At(10, 10));

        h.Tool.Deactivate();

        Assert.False(h.Tool.IsStroking);
        Assert.Null(h.Tool.HoverPoint);
    }

    [Fact]
    public void TheCursorRingShowsTheHealRadius_NotTheBrushRadius()
    {
        var h = new Harness();
        h.Options.Hardness = 0.5;
        h.Tool.PointerMove(At(100, 100));

        var outline = h.Tool.OutlineFor(new CanvasViewState(2.0, new PointD(0, 0)), 1.0);

        Assert.NotNull(outline);
        Assert.Equal(SpotHeal.HealRadius(10, 0.5f) * 2.0, outline.Value.RadiusPx, 6);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "timed out");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
}
