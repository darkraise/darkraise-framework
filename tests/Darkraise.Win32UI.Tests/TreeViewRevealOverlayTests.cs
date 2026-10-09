namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static TreeViewRevealTests;

[Collection("ThemeManager")]
public class TreeViewRevealOverlayTests
{
    private const int RowH = 20;

    public TreeViewRevealOverlayTests() => ThemeManager.Initialize();

    private static float OpenMs => ThemeManager.Current.MotionOpenMs;

    private static float CloseMs => ThemeManager.Current.MotionOpenMs * ThemeManager.Current.MotionExitFactor;

    [Fact]
    public void Hover_ResolvesTheRowDrawnUnderThePointer()
    {
        var (tree, folder) = Build();
        tree.ToggleNodeForTest(folder);
        Tick(tree, OpenMs / 8f);
        int band = (int)MathF.Round(tree.RevealProgressForTest * 4 * RowH);

        tree.OnMouseMove(50, 2 * RowH + band + 2); // on after0 as drawn

        Assert.Equal(6, tree.HoveredIndexForTest); // after0's flat index
        Assert.True(tree.IsRevealLiveForTest); // a move does not settle
    }

    [Fact]
    public void Hover_OverADepartedRow_HitsNothing()
    {
        var (tree, folder) = Build(expanded: true);
        tree.ToggleNodeForTest(folder);
        Tick(tree, CloseMs / 4f);

        tree.OnMouseMove(50, 2 * RowH + 2);

        Assert.Equal(-1, tree.HoveredIndexForTest);
    }

    [Fact]
    public void CurrentNodeCue_IsDrawnWhereTheSelectedRowIs()
    {
        var (tree, folder) = Build();
        var after0 = tree.Nodes[2];
        tree.SelectedNode = after0;
        tree.ShowCurrentNodeCueUnfocused = true;
        tree.ToggleNodeForTest(folder);
        Tick(tree, OpenMs / 2f);
        int band = (int)MathF.Round(tree.RevealProgressForTest * 4 * RowH);

        var ctx = new RecordingDrawingContext();
        tree.OnPaintForeground(ctx, new Rectangle(0, 0, tree.Width, tree.Height));

        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Y == 2 * RowH + band);
    }

    [Fact]
    public void HostedContentRect_FollowsTheSlide()
    {
        var (tree, folder) = Build();
        tree.ToggleNodeForTest(folder);
        Tick(tree, OpenMs / 2f);
        int band = (int)MathF.Round(tree.RevealProgressForTest * 4 * RowH);

        Assert.Equal(2 * RowH + band, tree.ContentRectForIndexForTest(6).Y);
    }
}
