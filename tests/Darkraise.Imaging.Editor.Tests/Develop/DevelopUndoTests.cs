using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Develop;

/// <summary>D137: Develop's step-by-step undo, kept by the document's session, through the shell's Undo and Redo.</summary>
public sealed class DevelopUndoTests
{
    [EditorFact]
    public async Task A12_ThreeSliders_SurviveATabSwitch_AndUndoAndRedoOneAtATime()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.DevelopSessions.CompareDelayForTest = (_, _) => Task.CompletedTask;
        var a = new EditorDocument(new FakeDocumentSurface(), "a.png", post: action => action());
        h.Documents.Add(a);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        var model = workspace.DevelopSessions.ModelForTest!;
        model.ExposureEv = 1;
        model.EndGesture();
        model.Contrast = 20;
        model.EndGesture();
        model.Vibrance = 30;
        model.EndGesture();

        h.Documents.Add(new EditorDocument(new FakeDocumentSurface(), "b.png", post: action => action()));
        h.Documents.SetActive(a);
        await workspace.DevelopSessions.DrainForTest();
        DevelopPanelViewModel Model() => workspace.DevelopSessions.ModelForTest!;

        await workspace.Commands.InvokeAsync(CommandId.Undo);
        Assert.Equal((1.0, 20.0, 0.0), (Model().ExposureEv, Model().Contrast, Model().Vibrance));
        await workspace.Commands.InvokeAsync(CommandId.Undo);
        Assert.Equal((1.0, 0.0, 0.0), (Model().ExposureEv, Model().Contrast, Model().Vibrance));
        await workspace.Commands.InvokeAsync(CommandId.Undo);
        Assert.Equal((0.0, 0.0, 0.0), (Model().ExposureEv, Model().Contrast, Model().Vibrance));
        await workspace.Commands.InvokeAsync(CommandId.Undo);
        Assert.Equal("Nothing to undo in Develop.", workspace.Status.Message);

        await workspace.Commands.InvokeAsync(CommandId.Redo);
        await workspace.Commands.InvokeAsync(CommandId.Redo);
        Assert.Equal((1.0, 20.0, 0.0), (Model().ExposureEv, Model().Contrast, Model().Vibrance));
    }

    [EditorFact]
    public async Task A14_ApplyAfterDevelopUndoSteps_AddsOneHistoryEntry_AndLeavingWithNothingPendingAddsNone()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.DevelopSessions.CompareDelayForTest = (_, _) => Task.CompletedTask;
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        int before = document.Surface.History.Snapshot.Entries.Length;

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        var model = workspace.DevelopSessions.ModelForTest!;
        model.ExposureEv = 1;
        model.EndGesture();
        await workspace.Commands.InvokeAsync(CommandId.Undo);
        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();
        Assert.Equal(before, document.Surface.History.Snapshot.Entries.Length);

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        model = workspace.DevelopSessions.ModelForTest!;
        model.ExposureEv = 1;
        model.EndGesture();
        model.Contrast = 10;
        model.EndGesture();
        await workspace.Commands.InvokeAsync(CommandId.Undo);
        await workspace.Commands.InvokeAsync(CommandId.Redo);
        await workspace.Commands.InvokeAsync(CommandId.CommitDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(DocumentViewMode.Layers, document.ViewMode);
        Assert.Equal(before + 1, document.Surface.History.Snapshot.Entries.Length);
        Assert.Empty(h.Errors);
    }
}
