using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class CropFrameFollowsCanvasTests
{
    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

    [EditorFact]
    public async Task AHistoryMoveWithTheCropToolActive_RefitsTheFrameToTheNewCanvas()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(400, 300) };
        h.Documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        workspace.Tools.Select(ToolId.Crop);
        var crop = (CropToolController)workspace.Tools.Active;
        crop.PointerDown(At(50, 40));
        crop.PointerMove(At(150, 140));
        crop.PointerUp(At(150, 140));

        surface.CanvasSize = new SizeI(300, 400);
        surface.HistoryFeed.Publish(FakeHistoryFeed.SnapshotOf(0, "Rotate Canvas"));

        Assert.Equal(new RectD(0, 0, 300, 400), crop.CropRect);
    }
}
