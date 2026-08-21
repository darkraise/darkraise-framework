namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A visual node's own <c>Invalidate()</c> only repaints; only a re-measure by the nearest render
/// host can give it new bounds. These tests pin the three paths where content arrives or grows
/// inside a host that has not been sized yet, each of which shipped a control that was built,
/// populated and painted correctly while occupying zero screen space.
/// </summary>
[Collection("ThemeManager")]
public class HostMeasureInvalidationTests
{
    public HostMeasureInvalidationTests() => ThemeManager.Initialize();

    private sealed class CountingPanel : Panel
    {
        public int LayoutCount { get; private set; }

        public override void PerformLayout()
        {
            LayoutCount++;
            base.PerformLayout();
        }
    }

    /// <summary>
    /// The nearest render host, plus a zero-sized visual-node container between it and the content —
    /// the shape every accordion pane has before its first measure.
    /// </summary>
    private static (CountingPanel Host, Panel Pane) UnmeasuredPaneInAHost()
    {
        var host = new CountingPanel();
        var pane = new Panel { IsVisualNode = true };
        host.Add(pane);
        return (host, pane);
    }

    [Fact]
    public void AddingToAnUnmeasuredContainerAsksTheRenderHostToRelayout()
    {
        var (host, pane) = UnmeasuredPaneInAHost();
        var before = host.LayoutCount;

        pane.Add(new Panel());

        Assert.True(
            host.LayoutCount > before,
            $"expected the render host to re-measure, but PerformLayout stayed at {before}"
        );
    }

    [Fact]
    public void RefreshingTreeNodesAsksTheRenderHostToRelayout()
    {
        var (host, pane) = UnmeasuredPaneInAHost();
        var tree = new TreeView();
        pane.Add(tree);
        var before = host.LayoutCount;

        tree.Nodes.Add(new TreeNode { Text = "one" });
        tree.RefreshNodes();

        Assert.True(
            host.LayoutCount > before,
            $"expected the render host to re-measure, but PerformLayout stayed at {before}"
        );
    }

    [Fact]
    public void RefreshingListItemsAsksTheRenderHostToRelayout()
    {
        var (host, pane) = UnmeasuredPaneInAHost();
        var list = new ListBox();
        pane.Add(list);
        var before = host.LayoutCount;

        list.Items.Add("one");
        list.RefreshItems();

        Assert.True(
            host.LayoutCount > before,
            $"expected the render host to re-measure, but PerformLayout stayed at {before}"
        );
    }

    [Fact]
    public void RefreshingListItemsPullsAScrollOffsetBackPastTheNewEnd()
    {
        var list = new ListBox
        {
            Width = 200,
            Height = 60,
            ItemHeight = 20,
            IsVisualNode = true,
        };
        for (var i = 0; i < 20; i++)
            list.Items.Add($"row {i}");
        list.SnapScrollForTest(200);
        Assert.Equal(200, list.ScrollOffsetForTest);

        list.Items.Clear();
        list.Items.Add("only");
        list.RefreshItems();

        Assert.Equal(0, list.ScrollOffsetForTest);
    }
}
