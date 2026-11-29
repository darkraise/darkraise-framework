using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>A Develop session opening, closing or baking is a hold edge (spec §3.1); opening and baking are handovers.</summary>
public sealed class DevelopSessionEdgeTests
{
    private static ImageEditorWorkspace NewWorkspace(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        workspace.DevelopSessions.CompareDelayForTest = (_, _) => Task.CompletedTask;
        return workspace;
    }

    [EditorFact]
    public async Task WhileTheSessionIsOpening_ItIsAHandover_AndItsArrivalIsAnEdge()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var surface = new FakeDocumentSurface { HoldDevelopOpen = true };
        var document = new EditorDocument(surface, "a.png", post: action => action());
        h.Documents.Add(document);
        var develop = workspace.DevelopSessions;
        int raised = 0;
        develop.SessionStateChanged += () => raised++;

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        Assert.True(develop.IsHandingOver(document));

        surface.CompleteDevelopOpen();
        await develop.DrainForTest();

        Assert.False(develop.IsHandingOver(document));
        Assert.NotEqual(0, raised);
    }

    [EditorFact]
    public async Task ABake_IsAHandover_AndEachEndOfItIsAnEdge()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var document = new EditorDocument(new FakeDocumentSurface(), "a.png", post: action => action());
        h.Documents.Add(document);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        var develop = workspace.DevelopSessions;
        int raised = 0;
        develop.SessionStateChanged += () => raised++;

        develop.SetCommitting(true);
        Assert.True(develop.IsHandingOver(document));
        develop.SetCommitting(false);

        Assert.False(develop.IsHandingOver(document));
        Assert.Equal(2, raised);
    }

    [EditorFact]
    public async Task NoDocument_AndADocumentOutsideDevelop_AreNotHandovers()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var document = new EditorDocument(new FakeDocumentSurface(), "a.png", post: action => action());
        h.Documents.Add(document);

        Assert.False(workspace.DevelopSessions.IsHandingOver(null));
        Assert.False(workspace.DevelopSessions.IsHandingOver(document));
    }
}
