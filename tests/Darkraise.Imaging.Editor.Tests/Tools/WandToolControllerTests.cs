using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class WandToolControllerTests
{
    private static (
        WandToolController Tool,
        FakeSelectionPort Port,
        WandOptionsViewModel Options,
        List<string> Reported
    ) New(LayerId? target = null)
    {
        var port = new FakeSelectionPort();
        var options = new WandOptionsViewModel();
        var reported = new List<string>();
        var tool = new WandToolController(
            ToolId.Wand,
            options,
            new SelectionModeState(),
            reported.Add
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => target,
                () => port
            )
        );
        return (tool, port, options, reported);
    }

    private static CanvasPointerEvent At(
        double x,
        double y,
        KeyModifiers modifiers = KeyModifiers.None
    ) => new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, 1);

    [Fact]
    public async Task AClickSendsThePointAndTheOptionsToThePort()
    {
        var (tool, port, options, _) = New(new LayerId(7));
        options.Tolerance = 48;
        options.Contiguous = false;

        tool.PointerDown(At(12, 34));
        tool.PointerUp(At(12, 34));
        await tool.LastOperation;

        var (point, spec, mode) = Assert.Single(port.Wands);
        Assert.Equal(new PointD(12, 34), point);
        Assert.Equal(48, spec.Tolerance);
        Assert.False(spec.Contiguous);
        Assert.Equal(new LayerId(7), spec.TargetLayer);
        Assert.Equal(SelectionCombineMode.Replace, mode);
    }

    [Fact]
    public async Task ShiftClickAdds()
    {
        var (tool, port, _, _) = New(new LayerId(1));

        tool.PointerDown(At(1, 1, KeyModifiers.Shift));
        tool.PointerUp(At(1, 1, KeyModifiers.Shift));
        await tool.LastOperation;

        Assert.Equal(SelectionCombineMode.Add, Assert.Single(port.Wands).Mode);
    }

    [Fact]
    public async Task TheModeIsLatchedOnTheWayDown()
    {
        var (tool, port, _, _) = New(new LayerId(1));

        tool.PointerDown(At(1, 1, KeyModifiers.Shift));
        tool.PointerUp(At(1, 1)); // modifier released before the button

        Assert.Equal(SelectionCombineMode.Add, Assert.Single(port.Wands).Mode);
        await tool.LastOperation;
    }

    [Fact]
    public async Task SampleAllLayersIsCarriedThrough()
    {
        var (tool, port, options, _) = New();
        options.SampleAllLayers = true;

        tool.PointerDown(At(0, 0));
        tool.PointerUp(At(0, 0));
        await tool.LastOperation;

        // With no layer selected this is the only combination WandSelectCommand accepts, so it must
        // reach the port intact rather than being dropped on the way.
        var spec = Assert.Single(port.Wands).Spec;
        Assert.True(spec.SampleAllLayers);
        Assert.Null(spec.TargetLayer);
    }

    [Fact]
    public async Task ARefusalIsReported()
    {
        var (tool, port, _, reported) = New();
        port.NextRefusal = "Select a layer, or turn on Sample All Layers.";

        tool.PointerDown(At(0, 0));
        tool.PointerUp(At(0, 0));
        await tool.LastOperation;

        Assert.Equal("Select a layer, or turn on Sample All Layers.", Assert.Single(reported));
    }

    [Fact]
    public void TheRightButtonIsNotAWandGesture()
    {
        var (tool, port, _, _) = New(new LayerId(1));

        tool.PointerUp(new CanvasPointerEvent(default, default, PointerButton.Right, default, 1));

        Assert.Empty(port.Wands);
    }

    [Fact]
    public void TheWandDrawsNoOverlayAndSoDoesNotRepaintOnMotion()
    {
        var (tool, _, _, _) = New();

        // Read through the interface: PaintsOverlay is a DEFAULT interface member, and the wand does
        // not override it — which is the point. CanvasControl gates its per-pointer-move invalidate on
        // this flag, so a wand that claimed an overlay would repaint the canvas on every hover sample.
        Assert.False(((IToolController)tool).PaintsOverlay);
    }
}
