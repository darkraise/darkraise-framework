using System.Reflection;
using System.Runtime.CompilerServices;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class ImageEditorWorkspaceTests
{
    [EditorFact]
    public async Task KeepPresentedFrameCopy_IsTheCanvasCopy_AndNoCopyExistsBeforeAFrameIsShown()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        Assert.False(workspace.KeepPresentedFrameCopy);

        workspace.KeepPresentedFrameCopy = true;

        Assert.True(workspace.Canvas.KeepPresentedFrameCopy);
        Assert.False(workspace.HasPresentedFrameCopy);
    }

    [EditorFact]
    public async Task ASessionHoldsSeveralWorkspaces_EachWithItsOwnDispatcherAndStatus()
    {
        await using var h = new EditorTestHost();
        var a = h.AddWorkspace(new FakeEditorDocuments());
        var b = h.AddWorkspace(new FakeEditorDocuments());
        try
        {
            Assert.NotSame(a.Commands, b.Commands);
            Assert.NotSame(a.Status, b.Status);
            Assert.True(a.Commands.IsRegistered(CommandId.ImageSize));
            Assert.True(b.Commands.IsRegistered(CommandId.ImageSize));
            Assert.Equal(new[] { a, b }, h.Session.OpenWorkspaces);

            a.Dispose();

            Assert.Equal(new[] { b }, h.Session.OpenWorkspaces);
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }

    [EditorFact]
    public async Task DisposingAWorkspace_ReleasesItsImageAndColorCommands()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        CommandId[] owned = [.. ImageCommandRegistrar.Registered, CommandId.SwapColors, CommandId.ResetColors];
        foreach (var id in owned)
            Assert.True(workspace.Commands.IsRegistered(id), $"{id} is not held before Dispose");

        workspace.Dispose();

        foreach (var id in owned)
            Assert.False(workspace.Commands.IsRegistered(id), $"{id} is still held after Dispose");
    }

    [EditorFact]
    public async Task AWorkspacesUnavailableCommand_SaysWhyOnItsOwnStatus()
    {
        await using var h = new EditorTestHost();
        var a = h.AddWorkspace(new FakeEditorDocuments());
        var b = h.AddWorkspace(new FakeEditorDocuments());
        try
        {
            Assert.False(a.TryHandleKey(KeyChord.Parse("Ctrl+Z")));

            Assert.Equal(Unavailable.Message(CommandId.Undo, "with no picture open"), a.Status.Message);
            Assert.Equal("", b.Status.Message);
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }

    [EditorFact]
    public async Task CreateViewComposesThePartsInDockOrder_Once()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var view = workspace.CreateView();

        Control[] expected =
        [
            workspace.Options.Root,
            workspace.StatusLine.Root,
            workspace.Panels.Pane,
            workspace.IconStrip.Root,
            workspace.Rail.Root,
            workspace.RulerLeft,
            workspace.RulerTop,
            workspace.CanvasHost,
        ];
        Assert.Equal(expected, view.Children);
        Assert.Same(view, workspace.CreateView());
    }

    [EditorFact]
    public async Task AWorkspaceOverItsOwnRegistry_ShowsAndActsOnThatRegistrysDocument()
    {
        await using var h = new EditorTestHost();
        var own = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(own);

        var elsewhere = await h.OpenAsync(MinimalHostTests.Fixture());
        Assert.Null(workspace.ActiveDocument);

        var mine = await h.OpenAsync(MinimalHostTests.Fixture(), own);
        Assert.Same(own, workspace.Documents);
        Assert.Same(mine, workspace.ActiveDocument);
        Assert.Same(mine, workspace.Canvas.Workspace);

        await workspace.Commands.InvokeAsync(CommandId.SelectAll);
        for (int i = 0; i < 200 && !mine.Surface.Selection.HasSelection; i++)
            await Task.Delay(25, TestContext.Current.CancellationToken);

        Assert.True(mine.Surface.Selection.HasSelection);
        Assert.False(elsewhere.Surface.Selection.HasSelection);
    }

    [EditorFact]
    public async Task TheWorkspaceCarriesItsCommandsAndExportAs()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.True(workspace.Commands.IsRegistered(CommandId.ZoomFit));
        Assert.True(workspace.Commands.IsRegistered(CommandId.ImageSize));
        await workspace.ShowExportDialogAsync(TestContext.Current.CancellationToken);
        Assert.Empty(h.Errors);
    }

    [EditorFact]
    public async Task TheStatusFollowsTheHeldKeysAndTheDrivingTool()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var held = KeyModifiers.None;
        workspace.Canvas.ModifierProbe = () => held;

        workspace.Tools.Select(ToolId.Zoom);
        Assert.Equal("Click to zoom in. Alt zooms out.", workspace.Status.Hint);

        held = KeyModifiers.Alt;
        workspace.Canvas.HandleKeyDown(0x12);

        Assert.Equal(KeyModifiers.Alt, workspace.Status.Modifiers);
        Assert.Equal("Click to zoom out.", workspace.Status.Hint);
        Assert.True(StatusLineView.ChipsForTest(workspace.StatusLine).Single(c => c.Key == KeyModifiers.Alt).IsHeld);
    }

    [EditorFact]
    public async Task ADisposedWorkspace_NoLongerFeedsOrFollowsTheStatus()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var held = KeyModifiers.None;
        workspace.Canvas.ModifierProbe = () => held;
        workspace.Tools.Select(ToolId.Zoom);
        var status = workspace.Status;
        var line = workspace.StatusLine;

        workspace.Dispose();
        held = KeyModifiers.Shift;
        workspace.Canvas.HandleKeyDown(0x10);
        status.Hint = "Elsewhere.";

        Assert.Equal(KeyModifiers.None, status.Modifiers);
        Assert.Equal("Click to zoom in. Alt zooms out.", StatusLineView.HintForTest(line).Text);
    }

    [EditorFact]
    public async Task ADisposedWorkspace_NoLongerWritesTheSharedGroupsTab()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var tabs = workspace.Panels.LayersTabs!;

        tabs.Select(PanelRegionView.HistoryPanelId);
        Assert.Equal(PanelRegionView.HistoryPanelId, h.Settings.Current.PanelLayout.ActiveTabs[PanelRegionView.LayersPanelId]);

        workspace.Dispose();
        var settled = h.Settings.Current;
        tabs.Select(PanelRegionView.LayersPanelId);

        Assert.Same(settled, h.Settings.Current);
    }

    [EditorFact]
    public async Task CreateViewDocksEachPartWhereItBelongs()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        var dock = Assert.IsType<DockLayout>(workspace.CreateView().Layout);

        Assert.Equal(DockPosition.Top, dock.GetDockPosition(workspace.Options.Root));
        Assert.Equal(DockPosition.Bottom, dock.GetDockPosition(workspace.StatusLine.Root));
        Assert.Equal(DockPosition.Right, dock.GetDockPosition(workspace.Panels.Pane));
        Assert.Equal(DockPosition.Right, dock.GetDockPosition(workspace.IconStrip.Root));
        Assert.Equal(DockPosition.Left, dock.GetDockPosition(workspace.Rail.Root));
        Assert.Equal(DockPosition.Left, dock.GetDockPosition(workspace.RulerLeft));
        Assert.Equal(DockPosition.Top, dock.GetDockPosition(workspace.RulerTop));
        Assert.Equal(DockPosition.Fill, dock.GetDockPosition(workspace.CanvasHost));
    }

    [EditorFact]
    public async Task TheCanvasHost_HoldsTheSameCanvas_AndAZoomCapsuleThatShowsWithADocument()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.Same(workspace.Canvas, workspace.CanvasHost.Canvas);
        var capsule = Assert.Single(workspace.CanvasHost.Overlay.Children.OfType<ZoomCapsule>());
        Assert.False(capsule.Visible);

        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.True(capsule.Visible);
        Assert.Equal(ZoomCapsule.Format(workspace.Status.ZoomPercent), capsule.PercentTextForTest);
    }

    [EditorFact]
    public async Task TheZoomCapsule_HidesWhenTheLastDocumentGoes()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var capsule = workspace.CanvasHost.Overlay.Children.OfType<ZoomCapsule>().Single();
        await h.OpenAsync(MinimalHostTests.Fixture());
        Assert.True(capsule.Visible);

        h.Documents.SetActive(null);

        Assert.Null(workspace.ActiveDocument);
        Assert.False(capsule.Visible);
    }

    [EditorFact]
    public async Task ADisposedWorkspacesZoomCapsule_NoLongerFollowsTheStatus()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var capsule = workspace.CanvasHost.Overlay.Children.OfType<ZoomCapsule>().Single();
        var status = workspace.Status;
        status.ZoomPercent = 250;
        Assert.Equal("250%", capsule.PercentTextForTest);

        workspace.Dispose();
        status.ZoomPercent = 400;

        Assert.Equal("250%", capsule.PercentTextForTest);
    }

    [EditorFact]
    public async Task TheCapsulesButtons_ZoomTheCanvas_AndItsPercentageFollows()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        var capsule = workspace.CanvasHost.Overlay.Children.OfType<ZoomCapsule>().Single();
        double before = workspace.Status.ZoomPercent;

        capsule.ZoomInButton.PerformClick();

        Assert.True(workspace.Status.ZoomPercent > before);
        Assert.Equal(ZoomCapsule.Format(workspace.Status.ZoomPercent), capsule.PercentTextForTest);

        capsule.ActualPixelsButton.PerformClick();

        Assert.Equal(100.0, workspace.Status.ZoomPercent, 6);
        Assert.Equal("100%", capsule.PercentTextForTest);
    }

    [EditorFact]
    public async Task TheCapsulesZoomOutAndFit_ZoomTheCanvas_AndFitReturnsToTheOpeningFit()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        var capsule = workspace.CanvasHost.Overlay.Children.OfType<ZoomCapsule>().Single();
        double fitted = workspace.Status.ZoomPercent;
        Assert.NotEqual(100.0, fitted, 6);

        capsule.ZoomInButton.PerformClick();
        double zoomedIn = workspace.Status.ZoomPercent;
        capsule.ZoomOutButton.PerformClick();

        Assert.True(workspace.Status.ZoomPercent < zoomedIn);
        Assert.Equal(ZoomCapsule.Format(workspace.Status.ZoomPercent), capsule.PercentTextForTest);

        capsule.ActualPixelsButton.PerformClick();
        capsule.FitButton.PerformClick();

        Assert.Equal(fitted, workspace.Status.ZoomPercent, 6);
        Assert.Equal(ZoomCapsule.Format(fitted), capsule.PercentTextForTest);
    }

    [EditorFact]
    public async Task TheRulers_MeasureFromTheCanvasInsideItsHost()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var view = workspace.CreateView();
        view.Measure(new Size(1200, 800));
        view.Layout!.Arrange(view.Children, new Rectangle(0, 0, 1200, 800), view.Padding);

        var top = workspace.RulerTop.CanvasOrigin!();
        var left = workspace.RulerLeft.CanvasOrigin!();

        // The top band starts where the canvas does; the left band owns the corner square, so its top is one band higher.
        Assert.Equal(0.0, top.X, 6);
        Assert.Equal(workspace.RulerTop.Height, top.Y, 6);
        Assert.Equal(workspace.RulerLeft.Width, left.X, 6);
        Assert.Equal(workspace.RulerTop.Height, left.Y, 6);
    }

    [EditorFact]
    public async Task TheRulers_FollowACanvasInsetWithinItsHost()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var view = workspace.CreateView();
        view.Measure(new Size(1200, 800));
        view.Layout!.Arrange(view.Children, new Rectangle(0, 0, 1200, 800), view.Padding);

        // As a host that frames or margins the canvas inside CanvasHost would place it.
        workspace.Canvas.X = 37;
        workspace.Canvas.Y = 21;
        var top = workspace.RulerTop.CanvasOrigin!();
        var left = workspace.RulerLeft.CanvasOrigin!();

        Assert.Equal(37.0, top.X, 6);
        Assert.Equal(workspace.RulerTop.Height + 21.0, top.Y, 6);
        Assert.Equal(workspace.RulerLeft.Width + 37.0, left.X, 6);
        Assert.Equal(workspace.RulerTop.Height + 21.0, left.Y, 6);
    }

    [EditorFact]
    public async Task F_CyclesStandard_PanelsAsIcons_CanvasOnly()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var seen = new List<EditorScreenMode>();
        workspace.ScreenModeChanged += (_, _) => seen.Add(workspace.ScreenMode);
        Assert.Equal(EditorScreenMode.Standard, workspace.ScreenMode);
        Assert.True(workspace.Panels.Pane.Visible);
        Assert.False(workspace.IconStrip.Root.Visible);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("F")));

        Assert.Equal(EditorScreenMode.PanelsAsIcons, workspace.ScreenMode);
        Assert.False(workspace.Panels.Pane.Visible);
        Assert.True(workspace.IconStrip.Root.Visible);
        Assert.True(workspace.Rail.Root.Visible);
        Assert.True(workspace.Options.Root.Visible);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("F")));

        Assert.Equal(EditorScreenMode.CanvasOnly, workspace.ScreenMode);
        Assert.False(workspace.Rail.Root.Visible);
        Assert.False(workspace.Options.Root.Visible);
        Assert.False(workspace.Panels.Pane.Visible);
        Assert.False(workspace.IconStrip.Root.Visible);
        Assert.True(workspace.RulerTop.Visible);

        Assert.True(workspace.TryHandleKey(KeyChord.Parse("F")));

        Assert.Equal(EditorScreenMode.Standard, workspace.ScreenMode);
        Assert.True(workspace.Rail.Root.Visible);
        Assert.True(workspace.Options.Root.Visible);
        Assert.True(workspace.Panels.Pane.Visible);
        Assert.Equal([EditorScreenMode.PanelsAsIcons, EditorScreenMode.CanvasOnly, EditorScreenMode.Standard], seen);
    }

    [EditorFact]
    public async Task F_IsQuietWhileTextIsTyped()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        h.Focused = new TextBox();

        Assert.False(workspace.TryHandleKey(KeyChord.Parse("F")));
        Assert.Equal(EditorScreenMode.Standard, workspace.ScreenMode);
    }

    [EditorFact]
    public async Task EnteringDevelopFromCanvasOnly_BringsTheChromeBack()
    {
        await using var h = new EditorTestHost();
        var registry = new FakeEditorDocuments();
        var workspace = h.AddWorkspace(registry);
        await h.OpenAsync(MinimalHostTests.Fixture(), registry);
        workspace.ScreenMode = EditorScreenMode.CanvasOnly;

        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();

        Assert.Equal(EditorScreenMode.Standard, workspace.ScreenMode);
        Assert.True(workspace.Rail.Root.Visible);
        Assert.True(workspace.Options.Root.Visible);
        Assert.True(workspace.Panels.Pane.Visible);
    }

    [EditorFact]
    public async Task TogglePanels_HidesThePanelsInEitherMode_AndBringsThemBack()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        await workspace.Commands.InvokeAsync(CommandId.TogglePanels);

        Assert.True(workspace.PanelsHidden);
        Assert.False(workspace.Panels.Pane.Visible);
        Assert.True(workspace.Rail.Root.Visible);

        workspace.ScreenMode = EditorScreenMode.PanelsAsIcons;

        Assert.False(workspace.IconStrip.Root.Visible);

        await workspace.Commands.InvokeAsync(CommandId.TogglePanels);

        Assert.False(workspace.PanelsHidden);
        Assert.True(workspace.IconStrip.Root.Visible);
        Assert.False(workspace.Panels.Pane.Visible);
    }

    [EditorFact]
    public async Task InIconMode_AColumnRefreshDoesNotBringThePaneBack()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.ScreenMode = EditorScreenMode.PanelsAsIcons;

        PanelRegionView.UpdatePaneVisibility(workspace.Panels);

        Assert.False(workspace.Panels.Pane.Visible);
        Assert.True(workspace.IconStrip.Root.Visible);
    }

    [EditorFact]
    public async Task AnOpenFlyout_GivesItsPanelBack_WhenThePanelsHideOrIconModeEnds()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var opens = new List<bool>();
        workspace.IconStrip.UseFlyoutOpenerForTest((_, open) => opens.Add(open));
        workspace.ScreenMode = EditorScreenMode.PanelsAsIcons;

        workspace.IconStrip.Toggle(PanelRegionView.ColorPanelId);
        Assert.Equal(PanelRegionView.ColorPanelId, workspace.IconStrip.OpenPanelId);

        await workspace.Commands.InvokeAsync(CommandId.TogglePanels);

        Assert.Null(workspace.IconStrip.OpenPanelId);
        Assert.Same(workspace.Panels.ColorGroup, workspace.Panels.ColorHost.Parent);

        await workspace.Commands.InvokeAsync(CommandId.TogglePanels);
        workspace.IconStrip.Toggle(PanelRegionView.ColorPanelId);
        Assert.Equal(PanelRegionView.ColorPanelId, workspace.IconStrip.OpenPanelId);

        workspace.ScreenMode = EditorScreenMode.Standard;

        Assert.Null(workspace.IconStrip.OpenPanelId);
        Assert.Same(workspace.Panels.ColorGroup, workspace.Panels.ColorHost.Parent);
        Assert.Equal([true, false, true, false], opens);
    }

    [EditorFact]
    public async Task WithNoFeatures_TheScreenModeCommandsRun_AndNoEmptyStripShows()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.None);
        var workspace = h.AddWorkspace();

        Assert.True(workspace.Commands.IsRegistered(CommandId.CycleScreenMode));
        Assert.True(workspace.Commands.IsRegistered(CommandId.TogglePanels));

        workspace.ScreenMode = EditorScreenMode.PanelsAsIcons;

        Assert.False(workspace.IconStrip.Root.Visible);
        Assert.False(workspace.Panels.Pane.Visible);
    }

    [EditorFact]
    public async Task DisposingAWorkspaceTwiceIsHarmless()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        workspace.Dispose();
        workspace.Dispose();

        Assert.Empty(h.Session.OpenWorkspaces);
        Assert.False(workspace.Commands.IsRegistered(CommandId.ImageSize));
    }

    private static int BrushPickerListeners(CanvasControl canvas) =>
        (
            (Delegate?)
                typeof(CanvasControl)
                    .GetField(nameof(CanvasControl.BrushPickerRequested), BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(canvas)
        )
            ?.GetInvocationList()
            .Length ?? 0;

    [EditorFact]
    public async Task DisposingAWorkspace_ReleasesItsBrushPicker()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        Assert.Equal(1, BrushPickerListeners(workspace.Canvas));

        workspace.Dispose();

        Assert.Equal(0, BrushPickerListeners(workspace.Canvas));
    }

    [EditorFact]
    public async Task ADisposedWorkspace_IsHeldByNothingTheSessionOrHostOwns()
    {
        await using var h = new EditorTestHost();

        var built = BuildAndDispose(h);
        Collect();

        Assert.False(built.IsAlive);
    }

    [EditorFact]
    public async Task AWorkspaceWhoseConstructorThrows_IsHeldByNothingTheSessionOrHostOwns()
    {
        await using var h = new EditorTestHost();

        var built = BuildFaulting(h);
        Collect();

        Assert.NotNull(built);
        Assert.Empty(h.Session.OpenWorkspaces);
        Assert.False(built.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference BuildAndDispose(EditorTestHost h)
    {
        var workspace = new ImageEditorWorkspace(h.Session, h.Documents);
        workspace.Dispose();
        return new WeakReference(workspace);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference? BuildFaulting(EditorTestHost h)
    {
        WeakReference? built = null;
        ImageEditorWorkspace.FaultBeforeAttachForTest = workspace =>
        {
            built = new WeakReference(workspace);
            throw new InvalidOperationException("late fault");
        };
        try
        {
            Assert.Throws<InvalidOperationException>(() => new ImageEditorWorkspace(h.Session, h.Documents));
        }
        finally
        {
            ImageEditorWorkspace.FaultBeforeAttachForTest = null;
        }
        return built;
    }

    private static void Collect()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }
}
