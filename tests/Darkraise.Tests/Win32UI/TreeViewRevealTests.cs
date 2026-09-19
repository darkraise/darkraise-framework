namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TreeViewRevealTests
{
    private const int RowH = 20;

    public TreeViewRevealTests() => ThemeManager.Initialize();

    internal static (TreeView Tree, TreeNode Folder) Build(
        int children = 4,
        int after = 3,
        bool expanded = false,
        bool wired = true,
        int height = 400
    )
    {
        var tree = new TreeView
        {
            NodeHeight = RowH,
            ShowBorder = false,
            IsVisualNode = true,
        };
        var folder = new TreeNode { Text = "folder", IsExpanded = expanded };
        for (int i = 0; i < children; i++)
            folder.Children.Add(new TreeNode { Text = $"child{i}" });
        tree.Nodes.Add(new TreeNode { Text = "top" });
        tree.Nodes.Add(folder);
        for (int i = 0; i < after; i++)
            tree.Nodes.Add(new TreeNode { Text = $"after{i}" });
        if (wired)
        {
            var window = new Window { Width = 800, Height = 600 };
            window.SetFrameSchedulerForTest(new FrameScheduler(window));
            tree.OwnerWindow = window;
        }
        tree.ArrangeOverride(new Rectangle(0, 0, 200, height));
        tree.RefreshNodes();
        return (tree, folder);
    }

    internal static RecordingDrawingContext Paint(TreeView tree)
    {
        var ctx = new RecordingDrawingContext();
        tree.OnPaintContent(ctx, new Rectangle(0, 0, tree.Width, tree.Height));
        return ctx;
    }

    internal static float LabelY(RecordingDrawingContext ctx, string text) => ctx.Texts.Single(t => t.Text == text).Y;

    internal static void Tick(TreeView tree, float ms) => ((IFrameTickable)tree).OnFrameTick(ms);

    private static float OpenMs => ThemeManager.Current.MotionOpenMs;

    private static float CloseMs => ThemeManager.Current.MotionOpenMs * ThemeManager.Current.MotionExitFactor;

    [Fact]
    public void Toggle_WithoutAFrameScheduler_SettlesAtOnce()
    {
        var (tree, folder) = Build(wired: false);

        tree.ToggleNodeForTest(folder);

        Assert.False(tree.IsRevealLiveForTest);
        Assert.Equal(6 * RowH, LabelY(Paint(tree), "after0"));
    }

    [Fact]
    public void Toggle_WithAnimationsOff_SettlesAtOnce()
    {
        using var motion = new MotionSettingsScope(enabled: false);
        var (tree, folder) = Build();

        tree.ToggleNodeForTest(folder);

        Assert.False(tree.IsRevealLiveForTest);
    }

    [Fact]
    public void Expand_SlidesTheRowsBelow_AndSettles()
    {
        var (tree, folder) = Build();

        tree.ToggleNodeForTest(folder);
        Assert.True(tree.IsRevealLiveForTest);
        Assert.Equal(2 * RowH, LabelY(Paint(tree), "after0")); // starts where it was

        Tick(tree, OpenMs / 2f);
        float mid = LabelY(Paint(tree), "after0");
        int band = (int)MathF.Round(tree.RevealProgressForTest * 4 * RowH);
        Assert.Equal(2 * RowH + band, mid);
        Assert.InRange(mid, 2 * RowH + 1, 6 * RowH - 1);

        Tick(tree, OpenMs);
        Assert.False(tree.IsRevealLiveForTest);
        Assert.Equal(6 * RowH, LabelY(Paint(tree), "after0"));
    }

    [Fact]
    public void Expand_ClipsTheNewRowsToTheBand()
    {
        var (tree, folder) = Build();
        tree.ToggleNodeForTest(folder);
        Tick(tree, OpenMs / 2f);

        var ctx = Paint(tree);
        int band = (int)MathF.Round(tree.RevealProgressForTest * 4 * RowH);

        Assert.Contains(ctx.Clips, c => c.Y == 2 * RowH && c.H == band);
        Assert.Equal(2 * RowH, LabelY(ctx, "child0"));
    }

    [Fact]
    public void Collapse_PaintsTheDepartedRowsInTheShrinkingBand()
    {
        var (tree, folder) = Build(expanded: true);

        tree.ToggleNodeForTest(folder);
        Tick(tree, CloseMs / 2f);
        var ctx = Paint(tree);
        int band = (int)MathF.Round(tree.RevealProgressForTest * 4 * RowH);

        Assert.InRange(band, 1, 4 * RowH - 1);
        Assert.Equal(2 * RowH, LabelY(ctx, "child0"));
        Assert.Equal(2 * RowH + band, LabelY(ctx, "after0"));
    }

    [Fact]
    public void Chevron_TurnsWithTheReveal()
    {
        var (tree, folder) = Build();

        tree.ToggleNodeForTest(folder);
        Tick(tree, OpenMs / 2f);

        Assert.Equal(tree.RevealProgressForTest * 90f, tree.ChevronAngleForTest(folder), 3);
        Tick(tree, OpenMs);
        Assert.Equal(90f, tree.ChevronAngleForTest(folder));
    }

    [Fact]
    public void Press_Key_Wheel_SecondToggle_AndRefresh_EachSettleTheReveal()
    {
        void Check(Action<TreeView, TreeNode> act)
        {
            var (tree, folder) = Build();
            tree.ToggleNodeForTest(folder);
            Assert.True(tree.IsRevealLiveForTest);
            act(tree, folder);
            Assert.False(tree.IsRevealLiveForTest);
        }

        Check((t, _) => t.PressNode(MouseButton.Left, 150, 5, ctrl: false, shift: false));
        Check((t, _) => t.HandleKeyForTest(0x28, ctrl: false, shift: false)); // VK_DOWN, modifiers supplied
        Check((t, f) => t.ToggleNodeForTest(f, animate: false)); // a second toggle settles the first
        Check((t, _) => ((IScrollable)t).HandleScroll(-120, horizontal: false));
        Check((t, _) => t.RefreshNodes());
    }

    [Fact]
    public void RefreshMidReveal_LeavesSettledGeometry()
    {
        var (tree, folder) = Build();
        tree.ToggleNodeForTest(folder);
        Tick(tree, OpenMs / 3f);

        tree.RefreshNodes();

        Assert.False(tree.IsRevealLiveForTest);
        Assert.Equal(6 * RowH, LabelY(Paint(tree), "after0"));
    }

    [Fact]
    public void Collapse_WhileScrolledIntoTheSubtree_DoesNotJump()
    {
        var (tree, folder) = Build(children: 20, after: 2, expanded: true, height: 100);
        int flat = 1 + 1 + 20 + 2;
        tree.ScrollToYForTest(flat * RowH - 100);
        int before = tree.ScrollOffsetForTest;

        tree.ToggleNodeForTest(folder);

        Assert.Equal(before, tree.ScrollOffsetForTest);
        Tick(tree, CloseMs * 2f);
        Assert.Equal(0, tree.ScrollOffsetForTest); // 4 settled rows fit in 100px
    }

    [Fact]
    public void MeasureToContent_ReportsTheSlidingHeight()
    {
        var (tree, folder) = Build();
        tree.MeasureToContent = true;

        tree.ToggleNodeForTest(folder);
        Tick(tree, OpenMs / 2f);
        int band = (int)MathF.Round(tree.RevealProgressForTest * 4 * RowH);

        Assert.Equal((2 + 3) * RowH + band, tree.MeasureOverride(new Size(200, int.MaxValue)).Height);
    }

    [Fact]
    public void NonAnimatedToggle_SettlesAtOnce()
    {
        var (tree, folder) = Build();

        tree.ToggleNodeForTest(folder, animate: false);

        Assert.False(tree.IsRevealLiveForTest);
    }
}
