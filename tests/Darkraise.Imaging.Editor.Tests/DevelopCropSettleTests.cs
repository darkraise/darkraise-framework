using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Develop;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Crop mode refits the canvas once its new size has landed, unless the person chose a view meanwhile.</summary>
public sealed class DevelopCropSettleTests
{
    // Large enough that the fit lands well below 200%, so a refit and a kept zoom cannot agree by accident.
    private static FakeDocumentSurface NewSurface() => new() { CanvasSize = new SizeI(1600, 1200) };

    [Fact]
    public async Task AZoomMadeWhileCropModeSettles_SurvivesTheSettle()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var model = workspace.DevelopSessions.ModelForTest!;
        surface.DevelopPort.HoldCropUpdates = true;

        model.CropMode = true;
        Assert.True(surface.DevelopPort.CropUpdateIsPending);
        workspace.Canvas.ZoomTo(2.0);
        surface.DevelopPort.CompleteCropUpdate();

        Assert.IsType<DevelopCropController>(workspace.Canvas.ActiveGesture);
        Assert.Equal(2.0, document.View.Scale, 9);
        Assert.False(document.ViewIsAutoFit);
    }

    [Fact]
    public async Task WithNoZoomDuringTheSettle_CropModeRefits()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var model = workspace.DevelopSessions.ModelForTest!;
        workspace.Canvas.ZoomTo(2.0);

        model.CropMode = true;

        Assert.IsType<DevelopCropController>(workspace.Canvas.ActiveGesture);
        Assert.True(document.ViewIsAutoFit);
    }

    private static ImageEditorWorkspace NewWorkspace(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        workspace.DevelopSessions.CompareDelayForTest = (_, _) => Task.CompletedTask;
        return workspace;
    }

    private static async Task EnterDevelopAsync(EditorTestHost h, ImageEditorWorkspace workspace, EditorDocument document)
    {
        h.Documents.Add(document);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.True(workspace.DevelopSessions.IsDeveloping(document));
    }
}
