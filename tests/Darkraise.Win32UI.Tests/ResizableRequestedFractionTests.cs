namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="Resizable.LeftRequestedFraction"/>: the share a host stores, which the panes' pixel bounds and a
/// collapse leave alone while <see cref="Resizable.LeftFraction"/> follows them.
/// </summary>
[Collection("ThemeManager")]
public class ResizableRequestedFractionTests
{
    private const int VkReturn = 0x0D;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;

    public ResizableRequestedFractionTests() => ThemeManager.Initialize();

    // A side pane of 200 to 480 px beside a document. The default 8 px handle leaves 1000 of an arranged 1008.
    private static Resizable SidePane()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), minSize: 10f, maxSize: 50f, minPixels: 200, maxPixels: 480);
        r.AddPanel(new Panel());
        return r;
    }

    private static void Arrange(Resizable r, int width)
    {
        r.IsVisualNode = true;
        r.ArrangeOverride(new Rectangle(0, 0, width, 120));
    }

    private static int LeftWidth(Resizable r) => r.PanelRectForTest(0).Width;

    [Fact]
    public void A_pixel_floor_raises_the_live_share_only()
    {
        var r = SidePane();
        r.LeftFraction = 0.25f;

        Arrange(r, 508); // 25% of 500 is 125 px, below the pane's floor

        Assert.Equal(200, LeftWidth(r));
        Assert.Equal(0.4f, r.LeftFraction, 3);
        Assert.Equal(0.25f, r.LeftRequestedFraction, 3);
    }

    [Fact]
    public void A_pixel_ceiling_lowers_the_live_share_only()
    {
        var r = SidePane();
        r.LeftFraction = 0.25f;

        Arrange(r, 4008); // 25% of 4000 is 1000 px, above the pane's ceiling

        Assert.Equal(480, LeftWidth(r));
        Assert.Equal(0.12f, r.LeftFraction, 3);
        Assert.Equal(0.25f, r.LeftRequestedFraction, 3);
    }

    [Fact]
    public void Stored_from_a_narrow_window_it_restores_the_width_of_the_wide_one()
    {
        var before = SidePane();
        before.LeftFraction = 0.25f;
        Arrange(before, 1008);
        int width = LeftWidth(before);
        Arrange(before, 508);

        var after = SidePane();
        after.LeftFraction = before.LeftRequestedFraction;
        Arrange(after, 1008);

        Assert.Equal(250, width);
        Assert.Equal(width, LeftWidth(after));
    }

    [Fact]
    public void Every_way_to_move_the_handle_moves_it()
    {
        var r = SidePane();
        r.LeftFraction = 0.25f;
        Arrange(r, 1008);
        var seen = new List<float>();

        r.ResizeFromHandleForTest(0, 404f); // the band's centre at 404: the left pane 400
        seen.Add(r.LeftRequestedFraction);
        r.NudgeHandleForTest(0, -2f); // the arrow keys, which commit nothing
        seen.Add(r.LeftRequestedFraction);
        r.HandleForTest(0).OnKeyDown(VkEnd, shift: false); // to the pane's 480 px ceiling
        seen.Add(r.LeftRequestedFraction);
        r.HandleForTest(0).OnKeyDown(VkReturn, shift: false); // back to the first split
        seen.Add(r.LeftRequestedFraction);

        Assert.Equal([0.4f, 0.38f, 0.48f, 0.25f], seen, (a, b) => MathF.Abs(a - b) < 0.001f);
    }

    public enum Move
    {
        Drag,
        Nudge,
        Snap,
        Reset,
    }

    // Towards the left edge, or the right one.
    private static void Try(Resizable r, Move move, bool left)
    {
        var handle = r.HandleForTest(0);
        switch (move)
        {
            case Move.Drag:
                r.ResizeFromHandleForTest(0, left ? 50f : 3000f);
                break;
            case Move.Nudge:
                r.NudgeHandleForTest(0, left ? -2f : 2f);
                break;
            case Move.Snap:
                handle.OnKeyDown(left ? VkHome : VkEnd, shift: false);
                break;
            case Move.Reset:
                r.NudgeHandleForTest(0, left ? -2f : 2f); // a reset needs a resize before it
                handle.OnKeyDown(VkReturn, shift: false);
                break;
        }
    }

    [Theory]
    [InlineData(Move.Drag)]
    [InlineData(Move.Nudge)]
    [InlineData(Move.Snap)]
    [InlineData(Move.Reset)]
    public void At_the_pixel_floor_a_move_that_moves_nothing_keeps_it(Move move)
    {
        var r = SidePane();
        r.LeftFraction = 0.19f;
        Arrange(r, 908); // 19% of 900 is 171 px, below the pane's floor

        Try(r, move, left: true);

        Assert.Equal(200, LeftWidth(r));
        Assert.Equal(0.19f, r.LeftRequestedFraction, 4);
        Arrange(r, 1408);
        Assert.Equal(266, LeftWidth(r));
    }

    [Theory]
    [InlineData(Move.Drag)]
    [InlineData(Move.Nudge)]
    [InlineData(Move.Snap)]
    [InlineData(Move.Reset)]
    public void At_the_pixel_ceiling_a_move_that_moves_nothing_keeps_it(Move move)
    {
        var r = SidePane();
        r.LeftFraction = 0.25f;
        Arrange(r, 4008); // 25% of 4000 is 1000 px, above the pane's ceiling

        Try(r, move, left: false);

        Assert.Equal(480, LeftWidth(r));
        Assert.Equal(0.25f, r.LeftRequestedFraction, 4);
        Arrange(r, 1008);
        Assert.Equal(250, LeftWidth(r));
    }

    [Fact]
    public void A_move_that_moves_nothing_leaves_an_auto_pane_auto()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), minPixels: 200);
        r.AddPanel(new Panel());
        Arrange(r, 308); // half of 300 is 150 px, below the floor
        Try(r, Move.Snap, left: true);

        r.AddPanel(new Panel());
        Arrange(r, 1216);

        Assert.Equal(400, LeftWidth(r)); // a third of the 1200 px three auto panes share
    }

    // The first split is the declared one, not what the floor made of it when the pane was first moved.
    [Theory]
    [InlineData(908)]
    [InlineData(1408)]
    public void A_reset_brings_back_the_declared_share_wherever_the_pane_was_first_moved(int widthAtReset)
    {
        var r = SidePane();
        r.LeftFraction = 0.19f;
        Arrange(r, 908);
        r.ResizeFromHandleForTest(0, 404f); // off the 200 px floor, to 400
        Arrange(r, widthAtReset);

        r.HandleForTest(0).OnKeyDown(VkReturn, shift: false);

        Assert.Equal(widthAtReset == 908 ? 200 : 266, LeftWidth(r));
        Assert.Equal(0.19f, r.LeftRequestedFraction, 4);
        Arrange(r, 1408);
        Assert.Equal(266, LeftWidth(r));
    }

    // In a shown window a reset eases to the split; it ends where a bound holds the pane and asks for the declared share.
    [Fact]
    public void An_animated_reset_at_the_floor_brings_back_the_declared_share()
    {
        using var motion = new MotionSettingsScope(true);
        var window = new Window();
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var r = SidePane();
        window.Add(r);
        r.OwnerWindow = window;
        r.LeftFraction = 0.19f;
        Arrange(r, 908);
        r.ResizeFromHandleForTest(0, 404f);

        r.HandleForTest(0).OnKeyDown(VkReturn, shift: false);
        Assert.Equal(400, LeftWidth(r));
        ((IFrameTickable)r).OnFrameTick(ThemeTokens.MotionStateMs / 2);
        Assert.InRange(LeftWidth(r), 299, 301); // half way to the floor, not to the 171 px of the declared share
        ((IFrameTickable)r).OnFrameTick(ThemeTokens.MotionStateMs);

        Assert.Equal(200, LeftWidth(r));
        Assert.Equal(0.19f, r.LeftRequestedFraction, 4);
    }

    [Fact]
    public void Moving_the_other_handle_of_three_panes_keeps_it()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 25f, minPixels: 200);
        r.AddPanel(new Panel(), size: 50f);
        r.AddPanel(new Panel(), size: 25f);
        Arrange(r, 516); // 25% of 500 is 125 px, below the first pane's floor

        r.NudgeHandleForTest(1, 5f);

        Assert.Equal(200, LeftWidth(r));
        Assert.Equal(0.25f, r.LeftRequestedFraction, 4);
        Arrange(r, 1016);
        Assert.Equal(250, LeftWidth(r));
    }

    [Fact]
    public void A_move_beside_a_collapsed_pane_leaves_that_pane_its_share()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 25f);
        r.AddPanel(new Panel(), size: 50f);
        r.AddPanel(new Panel(), size: 25f);
        r.SetPanelCollapsed(2, true);
        Arrange(r, 1008);

        r.ResizeFromHandleForTest(0, 404f); // the band's centre at 404: 40% of what the two panes share
        Assert.Equal(400, LeftWidth(r));
        r.SetPanelCollapsed(2, false);
        Arrange(r, 1016);

        Assert.Equal(300, LeftWidth(r));
        Assert.Equal(250, r.PanelRectForTest(2).Width);
    }

    [Theory]
    [InlineData(0, 0f)]
    [InlineData(1, 1f)]
    public void Collapsing_either_pane_keeps_it(int pane, float live)
    {
        var r = SidePane();
        r.LeftFraction = 0.25f;
        Arrange(r, 1008);

        r.SetPanelCollapsed(pane, true);

        Assert.Equal(live, r.LeftFraction);
        Assert.Equal(0.25f, r.LeftRequestedFraction, 3);
    }

    // The share the panes' declared sizes ask for: an auto pane (size 0) takes what the others leave, and sizes that do
    // not add up to 100 are scaled to it.
    [Theory]
    [InlineData(0f, 0f, 0.5f)]
    [InlineData(30f, 0f, 0.3f)]
    [InlineData(0f, 30f, 0.7f)]
    [InlineData(30f, 90f, 0.25f)]
    public void Before_anything_moves_it_it_reads_the_declared_split(float left, float right, float expected)
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: left, minPixels: 200);
        r.AddPanel(new Panel(), size: right);
        Arrange(r, 1008);
        Assert.Equal(expected, r.LeftFraction, 3);

        Arrange(r, 228); // 220 px for the panes, 200 of them the left one's floor

        Assert.Equal(200, LeftWidth(r));
        Assert.Equal(expected, r.LeftRequestedFraction, 3);
    }

    [Fact]
    public void Without_panes_it_reads_the_share_that_was_set()
    {
        var r = new Resizable { LeftFraction = 0.3f };

        Assert.Equal(0.3f, r.LeftRequestedFraction);
    }
}
