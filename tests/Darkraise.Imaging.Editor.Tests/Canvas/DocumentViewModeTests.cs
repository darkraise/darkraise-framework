using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class DocumentViewModeTests
{
    // No shared shell harness exists here (see the plan's test-harness note); EditorDocument takes
    // an IDocumentSurface, and Fakes/FakeDocumentSurface.cs is the shipped double for it.
    private static EditorDocument Workspace(string title) =>
        new(new FakeDocumentSurface(), title, post: a => a());

    [Fact]
    public void ANewWorkspace_StartsInLayersView()
    {
        var ws = Workspace("one.jpg");
        Assert.Equal(DocumentViewMode.Layers, ws.ViewMode);
    }

    [Fact]
    public void SettingTheMode_RaisesChangeNotification()
    {
        var ws = Workspace("one.jpg");
        int raised = 0;
        ws.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ws.ViewMode))
                raised++;
        };
        ws.ViewMode = DocumentViewMode.Develop;
        Assert.Equal(1, raised);
    }

    [Fact]
    public void SettingTheSameMode_RaisesNothing()
    {
        var ws = Workspace("one.jpg");
        ws.ViewMode = DocumentViewMode.Develop;
        int raised = 0;
        ws.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ws.ViewMode))
                raised++;
        };
        ws.ViewMode = DocumentViewMode.Develop;
        Assert.Equal(0, raised);
    }

    [Fact]
    public void EachWorkspaceCarriesItsOwnMode()
    {
        // The reason ModeHost is wrong for this: two tabs must be able to sit in different views.
        var a = Workspace("a.jpg");
        var b = Workspace("b.jpg");
        a.ViewMode = DocumentViewMode.Develop;
        Assert.Equal(DocumentViewMode.Develop, a.ViewMode);
        Assert.Equal(DocumentViewMode.Layers, b.ViewMode);
    }
}
