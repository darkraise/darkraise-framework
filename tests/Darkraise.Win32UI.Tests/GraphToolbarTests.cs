namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphToolbarTests
{
    public GraphToolbarTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int width = 800, int height = 600)
    {
        var graph = new NodeGraph
        {
            Width = width,
            Height = height,
            IsVisualNode = true,
        };
        graph.Options.Chrome.ShowZoomControls = true;
        graph.PerformLayout();
        return graph;
    }

    [Fact]
    public void EveryActionHasATooltip_AndUnavailableHostActionsAreDisabled()
    {
        using var graph = Canvas();
        var toolbar = graph.ZoomControlsForTests!;
        Assert.Equal(11, toolbar.ItemsForTests.Count);
        Assert.All(toolbar.ItemsForTests, item => Assert.False(string.IsNullOrWhiteSpace(toolbar.TooltipForTests(item))));
        Assert.False(toolbar.TidyForTests.Enabled);
        Assert.False(toolbar.SettingsForTests.Enabled);
        Assert.False(toolbar.SelectionForTests.Enabled);
    }

    [Fact]
    public void LockShowsCurrentState_AndReadOnlyCannotBeUnlocked()
    {
        using var graph = Canvas();
        var toolbar = graph.ZoomControlsForTests!;
        var toggle = toolbar.LockForTests;
        Assert.Equal(IconKind.LockOpen, toggle.Icon);
        Assert.Equal("Lock graph", toolbar.TooltipForTests(toggle));
        toggle.OnClick();
        Assert.False(graph.Options.Interaction.Interactive);
        Assert.True(toggle.IsOn);
        Assert.Equal(IconKind.Lock, toggle.Icon);
        Assert.Equal(ThemeManager.Current.Primary.Base, toggle.CurrentBoxStyle.Background);
        Assert.Equal("Unlock graph", toolbar.TooltipForTests(toggle));
        graph.Options.Toolbar.ReadOnly = true;
        Assert.False(toggle.Enabled);
        toggle.OnClick();
        Assert.False(graph.Options.Interaction.Interactive);
        Assert.Equal("Read-only graph", toolbar.TooltipForTests(toggle));
        graph.Options.Interaction.Interactive = true;
        Assert.False(graph.Options.Interaction.Interactive);
    }

    [Fact]
    public void HostActionsRunOnce_AndBusyStateBlocksEditing()
    {
        using var graph = Canvas();
        int tidy = 0,
            settings = 0;
        graph.Options.Toolbar.Tidy = () => tidy++;
        graph.Options.Toolbar.OpenSettings = () => settings++;
        var toolbar = graph.ZoomControlsForTests!;
        toolbar.TidyForTests.OnClick();
        toolbar.SettingsForTests.OnClick();
        Assert.Equal(1, tidy);
        Assert.Equal(1, settings);
        graph.Options.Toolbar.Busy = true;
        Assert.False(toolbar.TidyForTests.Enabled);
        Assert.False(toolbar.LockForTests.Enabled);
        toolbar.TidyForTests.OnClick();
        Assert.Equal(1, tidy);
        graph.Options.Toolbar.Busy = false;
        Assert.True(toolbar.TidyForTests.Enabled);
    }

    [Fact]
    public void SelectionFitUsesSelectedVisualBounds_AndResetKeepsCenter()
    {
        using var graph = Canvas();
        var near = new GraphNode
        {
            Id = "near",
            X = 20,
            Y = 40,
            Width = 100,
            Height = 60,
        };
        graph.Nodes.Add(near);
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "far",
                X = 5000,
                Y = 5000,
            }
        );
        var toolbar = graph.ZoomControlsForTests!;
        graph.SelectNode(near);
        Assert.True(toolbar.SelectionForTests.Enabled);
        toolbar.SelectionForTests.OnClick();
        var center = graph.ScreenToGraph(graph.Width / 2f, graph.Height / 2f);
        Assert.Equal(70f, center.X, 3);
        Assert.Equal(70f, center.Y, 3);
        toolbar.ResetForTests.OnClick();
        Assert.Equal(1f, graph.Viewport.Zoom);
        Assert.Equal(center, graph.ScreenToGraph(graph.Width / 2f, graph.Height / 2f));
        graph.SetZoomRange(1.5f, 4f);
        toolbar.ResetForTests.OnClick();
        Assert.Equal(1.5f, graph.Viewport.Zoom);
        near.Visible = false;
        Assert.False(toolbar.SelectionForTests.Enabled);
    }

    [Fact]
    public void PreferenceOverridesReceiveOneChange_AndDoNotEnableDisplayCoordinateSnap()
    {
        using var graph = Canvas();
        int changed = 0;
        graph.Options.Toolbar.SetSnap = enabled =>
        {
            changed++;
            graph.Options.Toolbar.SnapEnabled = enabled;
        };
        graph.ZoomControlsForTests!.SnapForTests.OnClick();
        Assert.Equal(1, changed);
        Assert.True(graph.ZoomControlsForTests.SnapForTests.IsOn);
        Assert.False(graph.Options.Viewport.SnapToGrid);
        graph.ZoomControlsForTests.MinimapForTests.OnClick();
        Assert.True(graph.Options.Chrome.ShowMinimap);
        graph.ZoomControlsForTests.GridForTests.OnClick();
        Assert.Equal(GraphBackground.Dots, graph.Options.Chrome.Background);
    }

    [Theory]
    [InlineData(800, 600)]
    [InlineData(220, 300)]
    [InlineData(180, 120)]
    public void ToolbarStaysInsideNarrowHosts_AndReservesItsMinimapSpace(int width, int height)
    {
        using var graph = Canvas(width, height);
        graph.Options.Chrome.ShowMinimap = true;
        graph.PerformLayout();
        var toolbar = (GraphPanel)graph.ZoomControlsForTests!.Parent!;
        Assert.All(graph.ZoomControlsForTests.ItemsForTests, item => Assert.Equal(ThemeManager.Current.Cell, item.Width));
        Assert.InRange(toolbar.X, 0, width);
        Assert.InRange(toolbar.Y, 0, height);
        Assert.True(toolbar.X + toolbar.Width <= width);
        Assert.True(toolbar.Y + toolbar.Height <= height);
        var minimap = (GraphPanel)graph.MinimapForTests!.Parent!;
        if (minimap.Visible)
            Assert.True(toolbar.X + toolbar.Width <= minimap.X || minimap.X + minimap.Width <= toolbar.X);
    }

    [Fact]
    public void ShortToolbarCanScrollItsLastActionIntoView()
    {
        using var graph = Canvas(180, 120);
        var toolbar = graph.ZoomControlsForTests!;
        Assert.True(toolbar.ScrollerForTests.MaxScrollY > 0);
        toolbar.ScrollerForTests.ScrollTo(int.MaxValue);
        var last = CoordinateMapper.ToWindow(toolbar.SettingsForTests, 0, 0);
        var top = CoordinateMapper.ToWindow(toolbar, 0, 0);
        Assert.InRange(last.Y, top.Y, top.Y + toolbar.Height - toolbar.SettingsForTests.Height);
    }

    [Fact]
    public void Toolbar_IsOneRowOnACanvasWideEnoughToHoldIt()
    {
        using var graph = Canvas(1400, 900);
        var toolbar = graph.ZoomControlsForTests!;
        int items = toolbar.ItemsForTests.Count;

        // One row: every item shares a top edge, and the widest gap between neighbours is horizontal.
        var tops = toolbar.ItemsForTests.Select(item => item.Y).Distinct().ToList();
        Assert.True(tops.Count == 1, $"expected one row, got {tops.Count} distinct tops");
        Assert.True(
            toolbar.Width >= items * ThemeManager.Current.Cell,
            $"a row of {items} cells needs at least {items * ThemeManager.Current.Cell}, measured {toolbar.Width}"
        );
        Assert.True(
            toolbar.Height <= ThemeManager.Current.Cell + ThemeManager.Current.SpacingXs,
            $"a single row should not be {toolbar.Height} tall"
        );
    }

    [Fact]
    public void Toolbar_WrapsRatherThanOverflowingANarrowCanvas()
    {
        using var graph = Canvas(320, 600);
        var toolbar = graph.ZoomControlsForTests!;

        Assert.True(toolbar.Width <= 320, $"toolbar {toolbar.Width} must not exceed the canvas it sits on");

        // Wrapped, not collapsed to a single column: a narrow canvas still fits several cells across.
        var tops = toolbar.ItemsForTests.Select(item => item.Y).Distinct().Count();
        Assert.True(tops > 1, "a canvas too narrow for one row must wrap");
        Assert.True(tops < toolbar.ItemsForTests.Count, $"{tops} rows means one cell per row — the fallback collapsed");
    }
}
