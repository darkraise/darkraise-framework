using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public class EyedropperToolControllerTests
{
    private static (
        EyedropperToolController Tool,
        RecordingPaintPort Port,
        ToolColorState Colors
    ) Dropper()
    {
        var port = new RecordingPaintPort();
        var colors = new ToolColorState();
        var tool = new EyedropperToolController();
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                colors,
                () => port,
                () => null
            )
        );
        return (tool, port, colors);
    }

    private static CanvasPointerEvent At(
        double x,
        double y,
        KeyModifiers mods = KeyModifiers.None
    ) => new(new PointD(x, y), new PointD(x, y), PointerButton.Left, mods, 1);

    [Fact]
    public void ClickingSamplesIntoTheForeground()
    {
        var (tool, port, colors) = Dropper();
        port.SampleNext = new ColorRgba(12, 34, 56, 255);

        tool.PointerDown(At(40, 60));

        Assert.Equal(new ColorRgba(12, 34, 56, 255), colors.Foreground);
        Assert.Equal(new PointD(40, 60), port.LastSamplePoint);
    }

    [Fact]
    public void AltClickingSamplesIntoTheBackground()
    {
        var (tool, port, colors) = Dropper();
        port.SampleNext = new ColorRgba(9, 9, 9, 255);
        var before = colors.Foreground;

        tool.PointerDown(At(40, 60, KeyModifiers.Alt));

        Assert.Equal(new ColorRgba(9, 9, 9, 255), colors.Background);
        Assert.Equal(before, colors.Foreground);
    }

    [Fact]
    public void SamplingOffCanvasChangesNothing()
    {
        var (tool, port, colors) = Dropper();
        port.SampleNext = null;
        var beforeForeground = colors.Foreground;
        var beforeBackground = colors.Background;

        tool.PointerDown(At(-5, -5));

        Assert.Equal(beforeForeground, colors.Foreground);
        Assert.Equal(beforeBackground, colors.Background);
    }

    [Fact]
    public void DraggingKeepsSampling()
    {
        var (tool, port, colors) = Dropper();
        port.SampleNext = new ColorRgba(1, 2, 3, 255);
        tool.PointerDown(At(10, 10));
        port.SampleNext = new ColorRgba(4, 5, 6, 255);

        tool.PointerMove(At(20, 20));

        Assert.Equal(new ColorRgba(4, 5, 6, 255), colors.Foreground);
    }

    [Fact]
    public void ReleasingAnotherButtonDoesNotEndTheDrag()
    {
        var (tool, port, colors) = Dropper();
        port.SampleNext = new ColorRgba(1, 2, 3, 255);
        tool.PointerDown(At(10, 10));

        tool.PointerUp(At(10, 10, mods: KeyModifiers.None) with { Button = PointerButton.Right });
        port.SampleNext = new ColorRgba(7, 8, 9, 255);
        tool.PointerMove(At(20, 20));

        Assert.Equal(new ColorRgba(7, 8, 9, 255), colors.Foreground);
    }
}
