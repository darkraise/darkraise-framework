using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public class ToolManagerControllerTests
{
    private static ToolManager NewManager() =>
        new(new CommandDispatcher(), ToolContextTests.EmptyContext());

    [Fact]
    public void TheBrushSlotHoldsARealBrushController()
    {
        var manager = NewManager();
        manager.Select(ToolId.Brush);

        var brush = Assert.IsType<BrushToolController>(manager.Active);
        Assert.Equal(ToolId.Brush, brush.Id);
    }

    [Fact]
    public void TheEraserSlotHoldsARealController()
    {
        var manager = NewManager();
        manager.Select(ToolId.Eraser);

        Assert.IsType<BrushToolController>(manager.Active);
        Assert.Equal(ToolId.Eraser, manager.Active.Id);
    }

    [Fact]
    public void TheEyedropperSlotHoldsARealController()
    {
        var manager = NewManager();
        manager.Select(ToolId.Eyedropper);

        Assert.IsType<EyedropperToolController>(manager.Active);
        Assert.Equal(ToolId.Eyedropper, manager.Active.Id);
    }

    [Fact]
    public void TheBrushOffersItsOptions()
    {
        var manager = NewManager();
        manager.Select(ToolId.Brush);

        Assert.IsType<BrushOptionsViewModel>(manager.Active.Options);
    }

    [Fact]
    public void EachBrushKeepsItsOwnOptions()
    {
        // FR-UI-04 persists option values PER TOOL: one shared view-model would make the eraser
        // inherit whatever size the brush was left at.
        var manager = NewManager();
        manager.Select(ToolId.Brush);
        var brushOptions = Assert.IsType<BrushOptionsViewModel>(manager.Active.Options);
        brushOptions.Size = 123;

        manager.Select(ToolId.Eraser);
        var eraserOptions = Assert.IsType<BrushOptionsViewModel>(manager.Active.Options);

        Assert.NotSame(brushOptions, eraserOptions);
        Assert.NotEqual(123, eraserOptions.Size);
    }

    // Quick Mask was the last rail slot built as a PlaceholderToolController; v0.34 made it a document mode
    // rather than a tool, so every slot left on the rail has a real controller behind it.
    [Fact]
    public void EveryRailToolHasARealController()
    {
        var manager = NewManager();
        foreach (var group in manager.Rail)
        foreach (var id in group.Variants)
        {
            manager.Select(id);
            Assert.IsNotType<PlaceholderToolController>(manager.Active);
        }
    }

    [Fact]
    public void TheManagersReportSinkReachesTheBrush()
    {
        var port = new RecordingPaintPort { Refuse = "This layer is locked." };
        var reported = new List<string>();
        var manager = new ToolManager(
            new CommandDispatcher(),
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => port,
                () => new LayerId(1)
            ),
            reported.Add
        );
        manager.Select(ToolId.Brush);

        manager.Active.PointerDown(
            new CanvasPointerEvent(
                new PointD(5, 5),
                new PointD(5, 5),
                PointerButton.Left,
                KeyModifiers.None,
                1
            )
        );

        Assert.Equal(["This layer is locked."], reported);
    }
}
