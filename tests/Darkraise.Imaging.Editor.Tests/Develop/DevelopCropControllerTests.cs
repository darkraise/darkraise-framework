using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Develop;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Develop;

using Color = Darkraise.Win32UI.Graphics.Color;

public sealed class DevelopCropControllerTests
{
    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

    private static (DevelopCropController Tool, DevelopPanelViewModel Model, FakeDevelopPort Port) Open()
    {
        var port = new FakeDevelopPort();
        var model = new DevelopPanelViewModel(port);
        model.CropMode = true;
        model.SetCrop(0, new RectD(200, 250, 200, 120));
        var tool = new DevelopCropController(model, () => new CanvasViewState(1.0, new PointD(0, 0)));
        return (tool, model, port);
    }

    private static void Drag(DevelopCropController tool, PointD from, PointD to)
    {
        tool.PointerDown(At(from.X, from.Y));
        tool.PointerMove(At(to.X, to.Y));
        tool.PointerUp(At(to.X, to.Y));
    }

    [Fact]
    public void DraggingInside_MovesTheFrame()
    {
        var (tool, model, _) = Open();
        Drag(tool, new PointD(300, 300), new PointD(320, 290));
        Assert.Equal(new RectD(220, 240, 200, 120), model.Crop.Frame);
    }

    [Fact]
    public void DraggingACornerHandle_ResizesFromTheOppositeCorner()
    {
        var (tool, model, _) = Open();
        Drag(tool, new PointD(400, 370), new PointD(430, 390));
        Assert.Equal(new RectD(200, 250, 230, 140), model.Crop.Frame);
    }

    [Fact]
    public void DraggingOutside_TurnsThePhotograph_AndKeepsTheFrameInside()
    {
        var (tool, model, _) = Open();
        Drag(tool, new PointD(500, 310), new PointD(500, 340));
        Assert.True(model.Crop.AngleDegrees > 0);
        Assert.True(CropFrameMath.FrameInside(model.OrientedSize, model.Crop.AngleDegrees, model.Crop.Frame));
    }

    [Fact]
    public void TheLevelTool_SetsTheAngle_AndTurnsItselfOff()
    {
        var (tool, model, _) = Open();
        model.Straightening = true;
        double rad = 4 * Math.PI / 180;
        Drag(tool, new PointD(100, 300), new PointD(100 + 200 * Math.Cos(rad), 300 + 200 * Math.Sin(rad)));
        Assert.Equal(-4, model.Crop.AngleDegrees, 6);
        Assert.False(model.Straightening);
    }

    [Fact]
    public void EnterApplies_AndEscapeCancels()
    {
        var (tool, model, port) = Open();
        Assert.True(tool.HandleKey(new KeyChord(0x0D, false, false, false)));
        Assert.False(model.CropMode);

        model.CropMode = true;
        model.CropAngle = 6;
        Assert.True(tool.HandleKey(new KeyChord(0x1B, false, false, false)));
        Assert.False(model.CropMode);
        Assert.Equal(0, port.CropPosts[^1].Crop.AngleDegrees);
    }

    [Fact]
    public void AFramePartlyOutside_IsShrunkInByTheFirstGesture()
    {
        var port = new FakeDevelopPort { Crop = new Darkraise.Imaging.Develop.DevelopCrop(0, new RectD(20, 100, 300, 200)) };
        var model = new DevelopPanelViewModel(port);
        model.CropMode = true;
        var tool = new DevelopCropController(model, () => new CanvasViewState(1.0, new PointD(0, 0)));
        Drag(tool, new PointD(170, 200), new PointD(175, 200));
        Assert.True(CropFrameMath.FrameInside(model.OrientedSize, 0, model.Crop.Frame));
    }

    [Fact]
    public void EscapeMidDrag_EndsTheGesture()
    {
        var (tool, model, _) = Open();
        tool.PointerDown(At(300, 300));
        tool.PointerMove(At(320, 290));
        Assert.True(tool.HandleKey(new KeyChord(0x1B, false, false, false)));
        var cancelled = model.Crop;
        tool.PointerMove(At(340, 280));
        tool.PointerUp(At(340, 280));
        Assert.False(model.CropMode);
        Assert.Equal(cancelled, model.Crop);
    }

    [Fact]
    public void TheOverlay_BacksTheFrameWithADarkStroke()
    {
        var (tool, _, _) = Open();
        var dc = new RecordingDrawingContext();
        tool.PaintOverlay(dc, new CanvasViewState(1.0, new PointD(0, 0)), 1.0);

        int backing = dc.Outlines.FindIndex(o => o.Color == CanvasChrome.Backing);
        int white = dc.Outlines.FindIndex(o => o.Color == new Color(255, 255, 255));
        Assert.InRange(backing, 0, white - 1);
        Assert.Equal(
            (dc.Outlines[backing].X, dc.Outlines[backing].Y, dc.Outlines[backing].W, dc.Outlines[backing].H),
            (dc.Outlines[white].X, dc.Outlines[white].Y, dc.Outlines[white].W, dc.Outlines[white].H)
        );
        Assert.True(dc.Outlines[backing].Thickness > dc.Outlines[white].Thickness);
    }

    [Fact]
    public void TheOverlay_DimsAroundTheFrame()
    {
        var (tool, _, _) = Open();
        var dc = new RecordingDrawingContext();
        tool.PaintOverlay(dc, new CanvasViewState(1.0, new PointD(0, 0)), 1.0);
        Assert.Equal(4, dc.Fills.Count(f => f.Color == new Color(0, 0, 0, 128)));
    }

    [Fact]
    public void AClickWithNoMove_BringsAFramePartlyOutsideIn()
    {
        var port = new FakeDevelopPort { Crop = new Darkraise.Imaging.Develop.DevelopCrop(0, new RectD(20, 100, 300, 200)) };
        var model = new DevelopPanelViewModel(port);
        model.CropMode = true;
        var tool = new DevelopCropController(model, () => new CanvasViewState(1.0, new PointD(0, 0)));

        tool.PointerDown(At(170, 200));
        tool.PointerUp(At(170, 200));

        Assert.True(CropFrameMath.FrameInside(model.OrientedSize, 0, model.Crop.Frame));
    }

    [Fact]
    public void ARightButtonDrag_ChangesNothing()
    {
        var (tool, model, port) = Open();
        var before = model.Crop;
        int posts = port.CropPosts.Count;

        tool.PointerDown(
            new CanvasPointerEvent(new PointD(300, 300), new PointD(300, 300), PointerButton.Right, KeyModifiers.None, 1)
        );
        tool.PointerMove(At(320, 290));
        tool.PointerUp(At(320, 290));

        Assert.Equal(before, model.Crop);
        Assert.Equal(posts, port.CropPosts.Count);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void AModifiedEnter_IsLeftToTheShell(bool ctrl, bool shift, bool alt)
    {
        var (tool, model, _) = Open();
        Assert.False(tool.HandleKey(new KeyChord(0x0D, ctrl, shift, alt)));
        Assert.True(model.CropMode);
    }

    [Fact]
    public void ALockedSquare_KeepsItsRatio_WhenAnEdgeIsDragged()
    {
        var (tool, model, _) = Open();
        model.CropAspectLocked = true;
        model.CropAspect = AspectPreset.Square;
        Assert.Equal(new RectD(240, 250, 120, 120), model.Crop.Frame);

        Drag(tool, new PointD(360, 310), new PointD(390, 310));

        Assert.Equal(new RectD(240, 235, 150, 150), model.Crop.Frame);
    }

    [Fact]
    public void TheLevelTool_DrawsItsLine_FromThePressToThePointer()
    {
        var (tool, model, _) = Open();
        model.Straightening = true;
        tool.PointerDown(At(100, 300));
        tool.PointerMove(At(300, 320));
        var view = new CanvasViewState(2.0, new PointD(10, 20));
        var dc = new RecordingDrawingContext();

        tool.PaintOverlay(dc, view, 1.0);

        var from = CropFrameOverlay.ProjectPoint(new PointD(100, 300), view, 1.0);
        var to = CropFrameOverlay.ProjectPoint(new PointD(300, 320), view, 1.0);
        Assert.Contains(
            dc.Lines,
            l => l.X1 == (float)from.X && l.Y1 == (float)from.Y && l.X2 == (float)to.X && l.Y2 == (float)to.Y
        );
    }

    [Fact]
    public void A13_A37_EachFrameReleaseIsOneUndoStep_AndUndoKeepsCropMode()
    {
        var (tool, model, _) = Open();
        model.EndGesture();
        Drag(tool, new PointD(300, 300), new PointD(320, 290));
        var afterFirst = model.Crop;
        Drag(tool, new PointD(320, 290), new PointD(340, 280));
        Assert.NotEqual(afterFirst, model.Crop);

        Assert.True(model.RestoreApplied());

        Assert.Equal(afterFirst, model.Crop);
        Assert.True(model.CropMode);
    }

    [Fact]
    public void APlainStraightenClick_PostsNothing_AndKeepsTheToggle()
    {
        var (tool, model, port) = Open();
        model.Straightening = true;
        var crop = model.Crop;
        int posts = port.CropPosts.Count;

        tool.PointerDown(At(300, 300));
        tool.PointerUp(At(300, 300));

        Assert.Equal(posts, port.CropPosts.Count);
        Assert.Equal(crop, model.Crop);
        Assert.True(model.Straightening);
    }
}
