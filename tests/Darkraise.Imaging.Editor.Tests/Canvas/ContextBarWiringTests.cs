using System.Numerics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §7.6 in the workspace: the bar follows the selection in the overlay, and hides when it should.</summary>
[Collection("ThemeManager")]
public sealed class ContextBarWiringTests
{
    public ContextBarWiringTests() => ThemeInitializer.Initialize();

    private sealed class OutlinePayload(SelectionOutline outline) : IFramePayload
    {
        private readonly byte[] _pixels = new byte[4];

        public ReadOnlySpan<byte> PixelsBgra => _pixels;
        public int Stride => 4;
        public RectI DirtyRect => new(0, 0, 1, 1);
        public bool IsPreviewQuality => false;
        public SelectionOutline? Selection => outline;

        public void Dispose() { }
    }

    private static SelectionOutline Square(ulong version) =>
        new(
            version,
            [new SelectionPolyline(new Vector2[] { new(0, 0), new(10, 0), new(10, 10), new(0, 10) }, IsClosed: true)],
            isTruncated: false
        );

    private static (ImageEditorWorkspace Workspace, FakeSelectionPort Selection) Open(EditorTestHost h)
    {
        var workspace = h.AddWorkspace();
        var selection = new FakeSelectionPort();
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(800, 600), Selection = selection };
        h.Documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        workspace.Canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        return (workspace, selection);
    }

    private static void Select(ImageEditorWorkspace workspace, FakeSelectionPort selection, RectI bounds)
    {
        selection.HasSelection = true;
        selection.SelectionBounds = bounds;
        workspace.RefreshAvailability();
    }

    private static (int X, int Y) PositionOf(ImageEditorWorkspace workspace)
    {
        var at = workspace.CanvasHost.OverlayLayout.GetPosition(workspace.ContextBarForTest.Root);
        return ((int)at.Left!.Value, (int)at.Top!.Value);
    }

    private static (int X, int Y) Expected(ImageEditorWorkspace workspace, RectD selection)
    {
        var size = workspace.ContextBarForTest.Root.Measure(new Size(int.MaxValue, int.MaxValue));
        return ContextBarPlacement.Place(selection, size.Width, size.Height, 800, 600, ThemeManager.Current.SpacingSm);
    }

    [Fact]
    public async Task TheBarLivesInTheOverlay_HiddenUntilThereIsASelection()
    {
        await using var h = new EditorTestHost();
        var (workspace, _) = Open(h);

        Assert.Contains(workspace.ContextBarForTest.Root, workspace.CanvasHost.Overlay.Children);
        Assert.False(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task ASelectionShowsTheBarCentredUnderIt()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);

        Select(workspace, selection, new RectI(100, 100, 200, 100));

        Assert.True(workspace.ContextBarForTest.Root.Visible);
        Assert.Equal(Expected(workspace, new RectD(100, 100, 200, 100)), PositionOf(workspace));
    }

    [Fact]
    public async Task TheBarFollowsTheView()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);
        Select(workspace, selection, new RectI(100, 100, 200, 100));

        workspace.Canvas.ApplyView(new CanvasViewState(2.0, new PointD(50, 50)));

        Assert.Equal(Expected(workspace, new RectD(100, 100, 400, 200)), PositionOf(workspace));
    }

    [Fact]
    public async Task TheBarHidesDuringADrag_AndComesBackAfter()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);
        Select(workspace, selection, new RectI(100, 100, 200, 100));

        workspace.Canvas.HandleMouseDown(MouseButton.Middle, 10, 10);
        Assert.False(workspace.ContextBarForTest.Root.Visible);

        workspace.Canvas.HandleMouseUp(MouseButton.Middle, 10, 10);
        Assert.True(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task DeselectingHidesTheBar()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);
        Select(workspace, selection, new RectI(100, 100, 200, 100));

        selection.HasSelection = false;
        selection.SelectionBounds = null;
        workspace.RefreshAvailability();

        Assert.False(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task CanvasOnlyModeHidesTheBar()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);
        Select(workspace, selection, new RectI(100, 100, 200, 100));

        for (int i = 0; i < 3 && workspace.ScreenMode != EditorScreenMode.CanvasOnly; i++)
            await workspace.Commands.InvokeAsync(CommandId.CycleScreenMode);
        Assert.Equal(EditorScreenMode.CanvasOnly, workspace.ScreenMode);

        Assert.False(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task QuickMaskHidesTheBar()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);
        Select(workspace, selection, new RectI(100, 100, 200, 100));
        Assert.True(workspace.ContextBarForTest.Root.Visible);

        selection.IsQuickMask = true;
        workspace.RefreshAvailability();

        Assert.False(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task TurningQuickMaskOn_HidesTheBar_WithoutAManualRefresh()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        workspace.Canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        await workspace.Commands.InvokeAsync(CommandId.SelectAll);
        workspace.RefreshAvailability();
        Assert.True(workspace.ContextBarForTest.Root.Visible);

        await workspace.Commands.InvokeAsync(CommandId.ToolQuickMask);
        for (int i = 0; i < 200 && workspace.ContextBarForTest.Root.Visible; i++)
            await Task.Delay(25, ct);

        Assert.True(workspace.QuickMask.IsOn);
        Assert.False(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task NoDocumentHidesTheBar()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);
        Select(workspace, selection, new RectI(100, 100, 200, 100));
        Assert.True(workspace.ContextBarForTest.Root.Visible);

        workspace.ActiveDocument = null;

        Assert.False(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task AHiddenCanvasHidesTheBar_EvenWithADocumentAndASelection()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);
        Select(workspace, selection, new RectI(100, 100, 200, 100));
        Assert.True(workspace.ContextBarForTest.Root.Visible);

        workspace.Canvas.Visible = false;
        workspace.RefreshAvailability();

        Assert.False(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task EnteringDevelopHidesTheBar_BeforeTheEngineOpens_AndLeavingShowsItAgain()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var selection = new FakeSelectionPort();
        var surface = new FakeDocumentSurface
        {
            CanvasSize = new SizeI(800, 600),
            Selection = selection,
            HoldDevelopOpen = true,
        };
        var document = new EditorDocument(surface, "a.png", post: action => action());
        h.Documents.Add(document);
        workspace.Canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        Select(workspace, selection, new RectI(100, 100, 200, 100));
        Assert.True(workspace.ContextBarForTest.Root.Visible);

        document.ViewMode = DocumentViewMode.Develop;
        Assert.True(surface.DevelopOpenIsPending);
        Assert.False(workspace.ContextBarForTest.Root.Visible);

        surface.CompleteDevelopOpen();
        Assert.False(workspace.ContextBarForTest.Root.Visible);

        document.ViewMode = DocumentViewMode.Layers;
        Assert.True(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task TurningTheSettingOffHidesTheBar()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);
        Select(workspace, selection, new RectI(100, 100, 200, 100));

        h.Settings.Update(s => s with { ShowContextBar = false });

        Assert.False(workspace.ContextBarForTest.Root.Visible);
    }

    [Fact]
    public async Task TheBarsActionsFollowTheSessionsFeatures()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Marquee);
        var (workspace, _) = Open(h);

        Assert.Equal([CommandId.InvertSelection, CommandId.Deselect], workspace.ContextBarForTest.Built);
    }

    [Fact]
    public async Task ASelectionChangeAlone_RefreshesTheGreyingOfFillContentAwareFillAndMask()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var selection = new FakeSelectionPort();
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(800, 600), Selection = selection };
        surface.LayerTree.Publish([
            new LayerRowInfo(
                new LayerId(3),
                new LayerId(0),
                0,
                "Layer",
                true,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                false,
                0,
                false
            ),
        ]);
        h.Documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        workspace.Canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        var bar = workspace.ContextBarForTest;
        CommandId[] greyed = [CommandId.Fill, CommandId.ContentAwareFill, CommandId.AddLayerMaskFromSelection];

        // The bounds are known before the selection counts as one, so the bar shows with the selection-bound actions greyed.
        selection.SelectionBounds = new RectI(100, 100, 200, 100);
        surface.Frames!.Emit(new OutlinePayload(Square(1)));
        Assert.True(bar.Root.Visible);
        Assert.False(bar.ButtonFor(CommandId.ContentAwareFill)!.Enabled);
        Assert.False(bar.ButtonFor(CommandId.AddLayerMaskFromSelection)!.Enabled);

        // Nothing but the selection changes: no RefreshAvailability call, no view change, no drag.
        selection.HasSelection = true;
        surface.Frames!.Emit(new OutlinePayload(Square(2)));

        foreach (var id in greyed)
            Assert.Equal(workspace.Commands.CanExecute(id), bar.ButtonFor(id)!.Enabled);
        Assert.True(workspace.Commands.CanExecute(CommandId.ContentAwareFill));
        Assert.True(workspace.Commands.CanExecute(CommandId.AddLayerMaskFromSelection));
    }

    [Fact]
    public async Task DisposingTheWorkspace_TakesTheBarOutOfTheOverlay()
    {
        await using var h = new EditorTestHost();
        var (workspace, _) = Open(h);
        var root = workspace.ContextBarForTest.Root;

        workspace.Dispose();

        Assert.DoesNotContain(root, workspace.CanvasHost.Overlay.Children);
    }

    [Fact]
    public async Task ADisposedWorkspace_NoLongerMovesTheBar()
    {
        await using var h = new EditorTestHost();
        var (workspace, selection) = Open(h);
        Select(workspace, selection, new RectI(100, 100, 200, 100));
        var root = workspace.ContextBarForTest.Root;
        var before = workspace.CanvasHost.OverlayLayout.GetPosition(root);

        workspace.Dispose();
        workspace.Canvas.ApplyView(new CanvasViewState(2.0, new PointD(50, 50)));
        workspace.RefreshAvailability();

        Assert.Equal(before, workspace.CanvasHost.OverlayLayout.GetPosition(root));
    }
}
