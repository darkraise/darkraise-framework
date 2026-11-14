using System.Collections.Concurrent;
using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class SliceSelectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SliceId Id(uint value) => new(value);

    private static Slice S(uint id) => new(Id(id), "s" + id, new RectI(0, 0, 2, 2));

    [EditorFact]
    public void SettingTheSameIdsRaisesNothing()
    {
        var state = new SliceSelectionState();
        int raised = 0;
        state.Changed += () => raised++;

        Assert.True(state.Set([Id(1), Id(2)]));
        Assert.False(state.Set([Id(2), Id(1)]));
        Assert.Equal(1, raised);
        Assert.True(state.Clear());
        Assert.False(state.Clear());
        Assert.Equal(2, raised);
    }

    [EditorFact]
    public void PruneDropsTheIdsADocumentNoLongerHas()
    {
        var state = new SliceSelectionState();
        state.Set([Id(1), Id(2), Id(3)]);

        Assert.True(state.Prune([S(2)]));
        Assert.Equal(Id(2), Assert.Single(state.Selected));
        Assert.False(state.Prune([S(2)]));
    }

    [EditorFact]
    public async Task TheWorkspaceExposesTheSelection_RaisesItsEvent_AndTheOverlayShowsIt()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        int raised = 0;
        workspace.SliceSelectionChanged += (_, _) => raised++;

        workspace.SliceSelection = ImmutableHashSet.Create(Id(4));

        Assert.Equal(Id(4), Assert.Single(workspace.SliceSelection));
        Assert.Equal(Id(4), Assert.Single(workspace.Canvas.Slices!.Selection()));
        Assert.Equal(1, raised);
        workspace.SliceSelection = ImmutableHashSet.Create(Id(4));
        Assert.Equal(1, raised);
    }

    [EditorFact]
    public async Task UndoingAnAddDropsTheNewSliceFromTheSelection()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        await document.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(1)), Ct);
        workspace.SliceSelection = ImmutableHashSet.Create(Id(1));

        await document.Surface.History.UndoAsync(Ct);

        Assert.Empty(workspace.SliceSelection);
    }

    [EditorFact]
    public async Task SwitchingDocumentsClearsTheSelection()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var first = await h.OpenAsync(MinimalHostTests.Fixture());
        await first.Surface.Edit.ExecuteAsync(new AddSliceCommand(S(1)), Ct);
        workspace.SliceSelection = ImmutableHashSet.Create(Id(1));

        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.Empty(workspace.SliceSelection);
    }

    [EditorFact]
    public async Task TheKKeySelectsTheSliceTool()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("K")));
        await workspace.Shortcuts.LastInvocation!;

        Assert.Equal(ToolId.Slice, workspace.Tools.Active.Id);
    }

    [EditorFact]
    public async Task ADrawWiredThroughTheWorkspaceAddsTheSliceSelectsItAndRequestsTheRename()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Slices);
        var workspace = h.AddWorkspace();
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        var renames = new List<SliceId>();
        workspace.BeginSliceRename = renames.Add;
        workspace.Tools.Select(ToolId.Slice);
        var tool = Assert.IsType<SliceToolController>(workspace.Tools.Active);
        static CanvasPointerEvent At(double x, double y) =>
            new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

        tool.PointerDown(At(10.5, 10.5));
        tool.PointerMove(At(40.5, 40.5));
        tool.PointerUp(At(40.5, 40.5));
        await tool.LastOperation;

        var slice = Assert.Single(document.Surface.Slices);
        Assert.Equal(new RectI(10, 10, 31, 31), slice.Bounds);
        Assert.Equal(slice.Id, Assert.Single(workspace.SliceSelection));
        Assert.Equal(slice.Id, Assert.Single(renames));
    }

    [EditorFact]
    public async Task ADrawsSelectionAndRenameRequestWaitForTheUiThreadPost()
    {
        var posted = new ConcurrentQueue<Action>();
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();
        var host = new EditorHost
        {
            Settings = new InMemoryEditorSettingsStore(),
            ReportError = _ => { },
            ReportWarning = _ => { },
            PickExportPath = (_, _, _) => Task.FromResult<string?>(null),
            DialogHost = () => window,
            PerformLayout = () => { },
            FocusedControl = () => null,
            IsModalOpen = () => false,
            Post = posted.Enqueue,
        };
        using var session = ImageEditorSession.Create(
            engine,
            host,
            new EditorSessionOptions
            {
                Clipboard = new ClipboardService(new FakeClipboardTransport(), new FakeClipboardPort()),
                Features = EditorFeatures.Slices,
            }
        );
        var port = new EngineDocumentOpenPort(engine, action => action(), () => Task.FromResult(new CameraProfileStore([])));
        var opened = await port.OpenAsync(MinimalHostTests.Fixture(), null, Ct);
        await using var document = new EditorDocument(
            opened.Surface,
            "source.png",
            MinimalHostTests.Fixture(),
            source: null,
            post: action => action()
        );
        var documents = new FakeEditorDocuments();
        using var workspace = new ImageEditorWorkspace(session, documents);
        documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;
        documents.Add(document);
        Drain(posted);
        var renames = new List<SliceId>();
        workspace.BeginSliceRename = renames.Add;
        workspace.Tools.Select(ToolId.Slice);
        var tool = Assert.IsType<SliceToolController>(workspace.Tools.Active);
        static CanvasPointerEvent At(double x, double y) =>
            new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

        tool.PointerDown(At(10.5, 10.5));
        tool.PointerMove(At(40.5, 40.5));
        tool.PointerUp(At(40.5, 40.5));
        await tool.LastOperation;

        var slice = Assert.Single(document.Surface.Slices);
        Assert.Empty(workspace.SliceSelection);
        Assert.Empty(renames);

        Drain(posted);

        Assert.Equal(slice.Id, Assert.Single(workspace.SliceSelection));
        Assert.Equal(slice.Id, Assert.Single(renames));
    }

    private static void Drain(ConcurrentQueue<Action> posted)
    {
        for (int round = 0; !posted.IsEmpty; round++)
        {
            Assert.True(round < 100, "the posted work kept posting more");
            int count = posted.Count;
            for (int i = 0; i < count && posted.TryDequeue(out var action); i++)
                action();
        }
    }
}
