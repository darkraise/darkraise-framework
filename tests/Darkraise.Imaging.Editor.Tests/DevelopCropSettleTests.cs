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

    [EditorFact]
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
        // Completed off the UI thread, the held gate lets its awaiter finish inline, so whatever it updates or posts
        // to this test's UI thread is done or queued before the test resumes.
        await Task.Run(surface.DevelopPort.CompleteCropUpdate, TestContext.Current.CancellationToken);

        Assert.IsType<DevelopCropController>(workspace.Canvas.ActiveGesture);
        Assert.Equal(2.0, document.View.Scale, 9);
        Assert.False(document.ViewIsAutoFit);
    }

    [EditorFact]
    public async Task AZoomMadeBetweenTwoOverlappingSettles_SurvivesTheLast()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var model = workspace.DevelopSessions.ModelForTest!;
        surface.DevelopPort.HoldCropUpdates = true;

        model.CropMode = true;
        model.CropMode = false;
        await Task.Run(surface.DevelopPort.CompleteCropUpdate, TestContext.Current.CancellationToken);
        workspace.Canvas.ZoomTo(2.0);
        await Task.Run(surface.DevelopPort.CompleteCropUpdate, TestContext.Current.CancellationToken);

        Assert.Null(workspace.Canvas.ActiveGesture);
        Assert.Equal(2.0, document.View.Scale, 9);
        Assert.False(document.ViewIsAutoFit);
    }

    [EditorFact]
    public async Task AZoomMadeBetweenTwoOverlappingChanges_SurvivesTheSettle()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var model = workspace.DevelopSessions.ModelForTest!;
        surface.DevelopPort.HoldCropUpdates = true;

        model.CropMode = true;
        workspace.Canvas.ZoomTo(2.0);
        model.CropMode = false;
        await Task.Run(surface.DevelopPort.CompleteCropUpdate, TestContext.Current.CancellationToken);
        await Task.Run(surface.DevelopPort.CompleteCropUpdate, TestContext.Current.CancellationToken);

        Assert.Equal(2.0, document.View.Scale, 9);
        Assert.False(document.ViewIsAutoFit);
    }

    [EditorFact]
    public async Task AfterARefusedCropMode_TheNextOneStillRefits()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var model = workspace.DevelopSessions.ModelForTest!;
        surface.DevelopPort.UpdateCropThrows = new InvalidOperationException("square beyond the document limits");
        model.CropMode = true;
        Assert.False(model.CropMode);
        surface.DevelopPort.UpdateCropThrows = null;
        workspace.Canvas.ZoomTo(2.0);

        model.CropMode = true;

        Assert.IsType<DevelopCropController>(workspace.Canvas.ActiveGesture);
        Assert.True(document.ViewIsAutoFit);
    }

    [EditorFact]
    public async Task AZoomMadeWhileCropModeOffSettles_SurvivesTheSettle()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var model = workspace.DevelopSessions.ModelForTest!;
        model.CropMode = true;
        surface.DevelopPort.HoldCropUpdates = true;

        model.CropMode = false;
        workspace.Canvas.ZoomTo(2.0);
        await Task.Run(surface.DevelopPort.CompleteCropUpdate, TestContext.Current.CancellationToken);

        Assert.Null(workspace.Canvas.ActiveGesture);
        Assert.Equal(2.0, document.View.Scale, 9);
        Assert.False(document.ViewIsAutoFit);
    }

    [EditorFact]
    public async Task AWindowRefitWhileCropModeSettles_IsRefittedToTheNewCanvas()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = NewSurface();
        await using var document = new EditorDocument(surface, "photo.png", post: a => a());
        await EnterDevelopAsync(h, workspace, document);
        var model = workspace.DevelopSessions.ModelForTest!;
        surface.DevelopPort.HoldCropUpdates = true;

        model.CropMode = true;
        // What a window resize does to a fitted view: a new fit, computed for the canvas before the settle.
        document.SetFittedView(new CanvasViewState(2.0, new PointD(0, 0)));
        await Task.Run(surface.DevelopPort.CompleteCropUpdate, TestContext.Current.CancellationToken);

        Assert.NotEqual(2.0, document.View.Scale, 9);
        Assert.True(document.ViewIsAutoFit);
    }

    [EditorFact]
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
