using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Dialogs;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>The hold rule in the workspace (spec §3.1): one gate decides, greys, says why and logs.</summary>
public sealed class HoldRuleTests
{
    private static readonly LayerId Layer = new(3);

    private static LayerRowInfo Row(LayerId id) =>
        new(id, new LayerId(0), 0, "Layer", true, 1f, BlendMode.Normal, LayerLocks.None, false, false, 0, false);

    private static (ImageEditorWorkspace Workspace, FakeDocumentSurface Surface, EditorDocument Document) Open(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        workspace.DevelopSessions.CompareDelayForTest = (_, _) => Task.CompletedTask;
        var surface = new FakeDocumentSurface();
        surface.LayerTree.Publish([Row(Layer)]);
        var document = new EditorDocument(surface, "a.png", post: action => action());
        h.Documents.Add(document);
        return (workspace, surface, document);
    }

    private static async Task EnterDevelopAsync(ImageEditorWorkspace workspace)
    {
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
    }

    [EditorFact]
    public async Task A2_ALiveTransform_RefusesEditSessionAndOutputCommands_SayingWhileTransforming()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, document) = Open(h);
        workspace.Commands.Register(CommandId.Save, () => Task.CompletedTask);
        workspace.Commands.Register(CommandId.ExportAs, () => Task.CompletedTask);

        await workspace.Commands.InvokeAsync(CommandId.FreeTransform);

        Assert.Equal(DocumentHold.Transform, workspace.Hold(document));
        CommandId[] refused =
        [
            CommandId.MergeVisible,
            CommandId.Flatten,
            CommandId.NewLayer,
            CommandId.ToolBrush,
            CommandId.Undo,
            CommandId.Redo,
            CommandId.Save,
            CommandId.ExportAs,
        ];
        foreach (var id in refused)
            Assert.False(workspace.Commands.CanExecute(id), $"{id} is offered under a live transform");

        await workspace.Commands.InvokeAsync(CommandId.MergeVisible);

        Assert.EndsWith("isn't available while transforming.", workspace.Status.Message);
        Assert.Contains("refused MergeVisible hold=Transform reason=while transforming", h.Logs);
    }

    [EditorFact]
    public async Task A3_InDevelop_EditCommandsRefuse_SayingInDevelop()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, document) = Open(h);
        await EnterDevelopAsync(workspace);

        Assert.Equal(DocumentHold.Develop, workspace.Hold(document));
        CommandId[] refused =
        [
            CommandId.NewLayer,
            CommandId.DuplicateLayer,
            CommandId.Paste,
            CommandId.SelectAll,
            CommandId.NewAdjustmentCurves,
        ];
        foreach (var id in refused)
            Assert.False(workspace.Commands.CanExecute(id), $"{id} is offered in Develop");

        await workspace.Commands.InvokeAsync(CommandId.NewLayer);

        Assert.EndsWith("isn't available in Develop.", workspace.Status.Message);
        Assert.Contains("refused NewLayer hold=Develop reason=in Develop", h.Logs);
    }

    [EditorFact]
    public async Task A1_WithNoPictureOpen_TheAdjustmentRowsGreyAndSaySo()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.Equal(DocumentHold.NoDocument, workspace.Hold(null));
        Assert.False(workspace.Commands.CanExecute(CommandId.NewAdjustmentCurves));
        Assert.True(workspace.Commands.CanExecute(CommandId.TogglePanelColor));
        await workspace.Commands.InvokeAsync(CommandId.NewAdjustmentCurves);

        Assert.EndsWith("isn't available with no picture open.", workspace.Status.Message);
    }

    [EditorFact]
    public async Task HoldChanged_IsRaisedWhenATransformStartsAndEnds()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, document) = Open(h);
        int raised = 0;
        workspace.HoldChanged += () => raised++;

        await workspace.Commands.InvokeAsync(CommandId.FreeTransform);
        Assert.Equal(1, raised);
        workspace.EndLiveTransform();

        Assert.Equal(DocumentHold.None, workspace.Hold(document));
        Assert.True(raised >= 2, "the transform's end raised no hold edge");
    }

    [EditorFact]
    public async Task A4_InDevelop_OtherToolChordsRefuse_SayingInDevelop_AndLeaveTheToolAlone()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, _) = Open(h);
        await EnterDevelopAsync(workspace);
        var toolInDevelop = workspace.Tools.Active.Id;

        foreach (var key in new[] { "B", "V", "M" })
            Assert.False(workspace.TryHandleKey(KeyChord.Parse(key)), $"{key} ran in Develop");

        Assert.Equal(toolInDevelop, workspace.Tools.Active.Id);
        Assert.EndsWith("isn't available in Develop.", workspace.Status.Message);
        Assert.Contains(h.Logs, line => line.StartsWith("refused ToolBrush hold=Develop", StringComparison.Ordinal));
    }

    [EditorFact]
    public async Task InDevelop_CHAndZ_RunTheToolsDevelopsRailShows()
    {
        await using var h = new EditorTestHost();
        var (workspace, _, _) = Open(h);
        await EnterDevelopAsync(workspace);
        var model = workspace.DevelopSessions.ModelForTest!;

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("Z")));
        Assert.Equal(ToolId.Zoom, workspace.Tools.Active.Id);
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("H")));
        Assert.Equal(ToolId.Hand, workspace.Tools.Active.Id);
        Assert.True(workspace.TryHandleKey(KeyChord.Parse("C")));
        await workspace.Shortcuts.LastInvocation!;

        Assert.True(model.CropMode);
        Assert.Equal(ToolId.Hand, workspace.Tools.Active.Id);
    }

    [EditorFact]
    public async Task AHistoryClickTheHoldRefuses_DoesNotJump()
    {
        var feed = new FakeHistoryFeed();
        using var model = new HistoryPanelViewModel(feed, () => false);

        Assert.False(await model.ActivateAsync(model.Rows[0], TestContext.Current.CancellationToken));
        Assert.False(await model.UndoAsync(TestContext.Current.CancellationToken));

        Assert.Empty(feed.Calls);
    }

    [EditorFact]
    public async Task AFailedAdjustmentCreate_IsReported()
    {
        var reports = new List<string>();
        var coordinator = new AdjustmentCoordinator(new RefusingEditPort(), () => null, _ => { }, reports.Add);

        await coordinator.CreateAsync(AdjustmentKind.Curves, TestContext.Current.CancellationToken);

        Assert.Equal(["This layer is locked."], reports);
    }

    [EditorFact]
    public async Task TheSwitcherAndDevelopsButtons_GreyWhileTheSessionIsOpening()
    {
        await using var h = new EditorTestHost();
        var (workspace, surface, _) = Open(h);
        surface.HoldDevelopOpen = true;

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        var controls = DialogFixtures.Descendants(workspace.Options.Root).ToList();
        var commit = controls.OfType<Button>().Single(b => b.Text == ToolOptionsBarView.DevelopCommitText);
        var reset = controls.OfType<Button>().Single(b => b.Text == ToolOptionsBarView.DevelopResetText);
        var switcher = controls
            .OfType<SegmentedControl>()
            .Single(s =>
                s.Parent?.Name == ToolOptionsBarView.ViewSwitcherGroupName && s.Name != ToolOptionsBarView.CompareViewName
            );

        Assert.False(commit.Enabled);
        Assert.False(reset.Enabled);
        Assert.False(switcher.Enabled);

        surface.CompleteDevelopOpen();
        await workspace.DevelopSessions.DrainForTest();

        Assert.True(commit.Enabled);
        Assert.True(reset.Enabled);
        Assert.True(switcher.Enabled);
    }

    private sealed class RefusingEditPort : ILayerEditPort
    {
        public Task<CommandResult> ExecuteAsync(DocumentCommand command, CancellationToken ct = default) =>
            Task.FromResult(CommandResult.Fail(new CommandFailure("Locked", "This layer is locked.")));

        public IDisposable BeginHistoryGroup(string displayName) => new Group();

        private sealed class Group : IDisposable
        {
            public void Dispose() { }
        }
    }
}
