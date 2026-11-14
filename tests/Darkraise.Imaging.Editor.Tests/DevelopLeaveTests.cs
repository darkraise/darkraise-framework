using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Dialogs;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;
using static Darkraise.Imaging.Editor.Tests.ControlClicks;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>D133 and D134: leaving Develop or saving from it asks about edits not yet applied.</summary>
public sealed class DevelopLeaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static ImageEditorWorkspace NewWorkspace(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        workspace.DevelopSessions.CompareDelayForTest = (_, _) => Task.CompletedTask;
        return workspace;
    }

    internal static async Task<(EditorDocument Document, FakeDocumentSurface Surface)> EnterAsync(
        EditorTestHost h,
        ImageEditorWorkspace workspace
    )
    {
        var surface = new FakeDocumentSurface();
        var document = new EditorDocument(surface, "photo.png", post: action => action());
        h.Documents.Add(document);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        return (document, surface);
    }

    internal static List<(string Message, bool Saving)> Answer(ImageEditorWorkspace workspace, DevelopLeaveChoice answer)
    {
        var asked = new List<(string Message, bool Saving)>();
        workspace.DevelopSessions.Ask = (message, saving, _) =>
        {
            asked.Add((message, saving));
            return Task.FromResult(answer);
        };
        return asked;
    }

    [EditorTheory]
    [InlineData(DevelopLeaveChoice.Cancel)]
    [InlineData(DevelopLeaveChoice.Discard)]
    [InlineData(DevelopLeaveChoice.Apply)]
    public async Task ConfirmLeave_WithPendingEdits_AsksByName_AndAnswersWhetherToGoOn(DevelopLeaveChoice answer)
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, surface) = await EnterAsync(h, workspace);
        var asked = Answer(workspace, answer);
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;

        bool goOn = await workspace.DevelopSessions.ConfirmLeaveAsync(document, Ct);

        Assert.Equal([("Apply your Develop edits to \"photo.png\"?", false)], asked);
        Assert.Equal(answer != DevelopLeaveChoice.Cancel, goOn);
        Assert.Equal(answer == DevelopLeaveChoice.Apply ? 1 : 0, surface.DevelopPort.CommitCount);
        Assert.Equal(0, surface.DevelopPort.CancelCount);
        if (answer == DevelopLeaveChoice.Apply)
            Assert.Equal(DocumentViewMode.Layers, document.ViewMode);
        else
            Assert.Equal(DocumentViewMode.Develop, document.ViewMode);
    }

    [EditorFact]
    public async Task ConfirmLeave_WithNothingPending_AsksNothing()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, _) = await EnterAsync(h, workspace);
        var asked = Answer(workspace, DevelopLeaveChoice.Cancel);

        Assert.True(await workspace.DevelopSessions.ConfirmLeaveAsync(document, Ct));

        Assert.Empty(asked);
    }

    [EditorFact]
    public async Task A9_SaveInDevelopWithPendingEdits_AsksToApplyFirst_AndCancelAppliesNothing()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, surface) = await EnterAsync(h, workspace);
        var asked = Answer(workspace, DevelopLeaveChoice.Cancel);
        Assert.True(await workspace.DevelopSessions.ConfirmSaveAsync(document, Ct));
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;

        Assert.False(await workspace.DevelopSessions.ConfirmSaveAsync(document, Ct));

        Assert.Equal([("Apply your Develop edits and save?", true)], asked);
        Assert.Equal(0, surface.DevelopPort.CommitCount);
        Assert.Equal(DocumentViewMode.Develop, document.ViewMode);
    }

    [EditorFact]
    public async Task A9_ApplyAndSave_AppliesFirst_AndThenLetsTheSaveRun()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, surface) = await EnterAsync(h, workspace);
        Answer(workspace, DevelopLeaveChoice.Apply);
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;

        Assert.True(await workspace.DevelopSessions.ConfirmSaveAsync(document, Ct));

        Assert.Equal(1, surface.DevelopPort.CommitCount);
        Assert.Equal(DocumentViewMode.Layers, document.ViewMode);
    }

    [EditorFact]
    public async Task DevelopedValue_IsWhatTheSessionWouldBake_AndNullOutsideDevelop()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var outside = new EditorDocument(new FakeDocumentSurface(), "other.png", post: action => action());
        Assert.Null(workspace.DevelopSessions.DevelopedValue(outside));
        var (document, _) = await EnterAsync(h, workspace);
        var model = workspace.DevelopSessions.ModelForTest!;
        model.ExposureEv = 1;

        var value = workspace.DevelopSessions.DevelopedValue(document)!.Value;
        Assert.Equal(model.Session, value.Parameters);
        Assert.Equal(model.Crop, value.Crop);

        model.CropMode = true;
        model.SetCrop(0, new RectD(10.25, 20.5, 100.5, 50.75));
        var inCropMode = workspace.DevelopSessions.DevelopedValue(document)!.Value;
        Assert.Equal(DevelopCrop.SnapInward(model.Crop.Frame), inCropMode.Crop.Frame);
    }

    [EditorTheory]
    [InlineData(DevelopLeaveChoice.Cancel)]
    [InlineData(DevelopLeaveChoice.Discard)]
    [InlineData(DevelopLeaveChoice.Apply)]
    public async Task A6_ExitDevelopWithPendingEdits_AsksAndDoesWhatTheAnswerSays(DevelopLeaveChoice answer)
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, surface) = await EnterAsync(h, workspace);
        var asked = Answer(workspace, answer);
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;

        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal([("Apply your Develop edits to \"photo.png\"?", false)], asked);
        if (answer == DevelopLeaveChoice.Cancel)
        {
            Assert.Equal(DocumentViewMode.Develop, document.ViewMode);
            Assert.True(document.IsDirty);
            Assert.Equal(1, workspace.DevelopSessions.ModelForTest!.ExposureEv);
            Assert.Equal(0, surface.DevelopPort.CancelCount);
        }
        else
        {
            Assert.Equal(DocumentViewMode.Layers, document.ViewMode);
            Assert.Equal(answer == DevelopLeaveChoice.Apply ? 1 : 0, surface.DevelopPort.CommitCount);
            Assert.Equal(answer == DevelopLeaveChoice.Discard ? 1 : 0, surface.DevelopPort.CancelCount);
        }
    }

    [EditorFact]
    public async Task LeavingWithNothingPending_AsksNothing()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, _) = await EnterAsync(h, workspace);
        var asked = Answer(workspace, DevelopLeaveChoice.Cancel);

        await workspace.Commands.InvokeAsync(CommandId.ExitDevelop);

        Assert.Empty(asked);
        Assert.Equal(DocumentViewMode.Layers, document.ViewMode);
    }

    [EditorFact]
    public async Task A6_TheQuestionIsTheEditorsDialog_AndItsCancelStaysInDevelop()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, _) = await EnterAsync(h, workspace);
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;

        var leaving = workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        var dialog = Assert.IsAssignableFrom<ModalDialog>(h.Window.Children[^1]);
        Assert.Equal(DevelopLeaveDialog.Title, dialog.Title);
        RaiseClick(DialogFixtures.Descendants(dialog.Footer!).OfType<Button>().Single(b => b.Text == "Cancel"));
        await leaving;

        Assert.Equal(DocumentViewMode.Develop, document.ViewMode);
        Assert.True(document.IsDirty);
    }

    [EditorFact]
    public async Task A6_ASecondExitWhileTheQuestionIsOpen_DoesNotStackAnotherQuestion()
    {
        await using var h = new EditorTestHost();
        var workspace = NewWorkspace(h);
        var (document, _) = await EnterAsync(h, workspace);
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;

        var first = workspace.Commands.InvokeAsync(CommandId.ExitDevelop);
        var second = workspace.Commands.InvokeAsync(CommandId.ExitDevelop);

        Assert.Equal(1, h.Window.Children.OfType<ModalDialog>().Count(d => d.IsOpen));
        var dialog = h.Window.Children.OfType<ModalDialog>().First(d => d.IsOpen);
        RaiseClick(DialogFixtures.Descendants(dialog.Footer!).OfType<Button>().Single(b => b.Text == "Cancel"));
        await first;
        await second;

        Assert.Equal(DocumentViewMode.Develop, document.ViewMode);
        Assert.True(document.IsDirty);
    }
}
