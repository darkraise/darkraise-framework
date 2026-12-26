namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="Resizable.LeftPreferredWidth"/>: a two-pane split's left pane held at a width in DIP,
/// capped by <see cref="Resizable.LeftPreferredMaxFraction"/> of the extent after the handle and by
/// the pane's own bounds, until a resize really moves the share.
/// </summary>
[Collection("ThemeManager")]
public class ResizablePreferredWidthTests
{
    private const int VkReturn = 0x0D;
    private const int VkHome = 0x24;

    public ResizablePreferredWidthTests() => ThemeManager.Initialize();

    // The default 8 px handle: an arranged width of 1008 leaves 1000 for the panes.
    private static Resizable TwoPane(int minPixelsLeft = 0, int minPixelsRight = 0)
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 50f, minPixels: minPixelsLeft);
        r.AddPanel(new Panel(), size: 50f, minPixels: minPixelsRight);
        return r;
    }

    private static void Arrange(Resizable r, int w, int h = 120)
    {
        r.IsVisualNode = true;
        r.ArrangeOverride(new Rectangle(0, 0, w, h));
    }

    private static int LeftWidth(Resizable r) => r.PanelRectForTest(0).Width;

    [Fact]
    public void It_holds_across_layouts_and_resizes()
    {
        var r = TwoPane();
        r.LeftPreferredWidth = 240;

        Arrange(r, 1008);
        Assert.Equal(240, LeftWidth(r));
        Arrange(r, 1608);
        Assert.Equal(240, LeftWidth(r));
        Arrange(r, 508);
        Assert.Equal(240, LeftWidth(r));
        Assert.Equal(240, r.LeftPreferredWidth);
    }

    [Fact]
    public void The_max_fraction_caps_it_against_the_extent_after_the_handle()
    {
        var r = TwoPane();
        r.LeftPreferredWidth = 360;
        r.LeftPreferredMaxFraction = 0.3f;

        Arrange(r, 1008); // 1000 after the handle: 30% is 300
        Assert.Equal(300, LeftWidth(r));
        Arrange(r, 1608); // 30% of 1600 is 480, above the preferred width
        Assert.Equal(360, LeftWidth(r));
    }

    [Fact]
    public void The_panes_min_pixels_raise_it()
    {
        var r = TwoPane(minPixelsLeft: 300);
        r.LeftPreferredWidth = 240;

        Arrange(r, 1008);

        Assert.Equal(300, LeftWidth(r));
    }

    [Fact]
    public void The_panes_max_pixels_cap_it()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 10f, maxPixels: 200); // declared 100 px at this extent
        r.AddPanel(new Panel(), size: 90f);
        r.LeftPreferredWidth = 240;

        Arrange(r, 1008);

        Assert.Equal(200, LeftWidth(r));
    }

    [Fact]
    public void The_right_panes_min_pixels_lower_it()
    {
        var r = TwoPane(minPixelsRight: 480);
        r.LeftPreferredWidth = 360;

        Arrange(r, 708); // 700 after the handle: the right pane's floor leaves the left 220

        Assert.InRange(r.PanelRectForTest(1).Width, 479, 700);
        Assert.InRange(LeftWidth(r), 219, 221);
        Arrange(r, 708); // the next layout's rebuild from Requested keeps it
        Assert.InRange(r.PanelRectForTest(1).Width, 479, 700);
    }

    [Fact]
    public void The_right_panes_max_pixels_raise_it()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 50f);
        r.AddPanel(new Panel(), size: 50f, maxPixels: 600);
        r.LeftPreferredWidth = 240;

        Arrange(r, 1008); // 1000 after the handle: the right pane's ceiling leaves the left 400

        Assert.InRange(r.PanelRectForTest(1).Width, 0, 601);
        Assert.InRange(LeftWidth(r), 399, 401);
    }

    [Fact]
    public void A_rebuild_from_the_requested_split_keeps_the_preferred_share()
    {
        // A pixel floor makes every layout rebuild the split from Requested (Normalize); once the
        // preferred width is cleared, that rebuild must land where the preferred width left the pane.
        var r = TwoPane(minPixelsRight: 100);
        r.LeftPreferredWidth = 240;
        Arrange(r, 1008);

        r.LeftPreferredWidth = null;
        Arrange(r, 1008);

        Assert.Equal(240, LeftWidth(r));
    }

    [Fact]
    public void A_drag_step_that_changes_the_share_clears_it()
    {
        var r = TwoPane();
        r.LeftPreferredWidth = 240;
        Arrange(r, 1008);

        r.ResizeFromHandleForTest(0, 404f); // the band's centre at 404: the left pane 400

        Assert.Null(r.LeftPreferredWidth);
        Assert.Equal(400, LeftWidth(r));
        Arrange(r, 2008); // from now on the share works as before: 40% of 2000
        Assert.Equal(800, LeftWidth(r));
    }

    [Fact]
    public void A_nudge_that_changes_the_share_clears_it()
    {
        var r = TwoPane();
        r.LeftPreferredWidth = 240;
        Arrange(r, 1008);

        r.NudgeHandleForTest(0, 2f);

        Assert.Null(r.LeftPreferredWidth);
        Assert.Equal(260, LeftWidth(r));
    }

    [Fact]
    public void A_snap_that_changes_the_share_clears_it()
    {
        var r = TwoPane();
        r.LeftPreferredWidth = 240;
        Arrange(r, 1008);

        r.HandleForTest(0).OnKeyDown(VkHome, shift: false);

        Assert.Null(r.LeftPreferredWidth);
        Assert.Equal(0, LeftWidth(r));
    }

    [Fact]
    public void A_press_with_no_drag_leaves_it_and_the_width()
    {
        var r = TwoPane();
        r.LeftPreferredWidth = 240;
        Arrange(r, 1008);
        var h = r.HandleForTest(0);

        h.IsPressed = true;
        h.OnMouseDown(MouseButton.Left, 4, 60);
        h.IsPressed = false;
        h.OnMouseUp(MouseButton.Left, 4, 60);
        Arrange(r, 1008);

        Assert.Equal(240, r.LeftPreferredWidth);
        Assert.Equal(240, LeftWidth(r));
    }

    [Fact]
    public void A_reset_on_a_never_moved_handle_leaves_it_and_the_width()
    {
        var r = TwoPane(); // declared 50/50: a reset to the declaration would give 500
        r.LeftPreferredWidth = 240;
        Arrange(r, 1008);

        r.HandleForTest(0).OnKeyDown(VkReturn, shift: false);
        Arrange(r, 1608);

        Assert.Equal(240, r.LeftPreferredWidth);
        Assert.Equal(240, LeftWidth(r));
    }

    [Fact]
    public void A_reset_after_a_drag_returns_to_the_preferred_share()
    {
        var r = TwoPane();
        r.LeftPreferredWidth = 240;
        Arrange(r, 1008);
        r.ResizeFromHandleForTest(0, 604f);

        r.HandleForTest(0).OnKeyDown(VkReturn, shift: false);

        Assert.Equal(240, LeftWidth(r));
    }

    [Fact]
    public void A_completed_drag_still_commits_the_new_share()
    {
        var r = TwoPane();
        r.LeftPreferredWidth = 240;
        Arrange(r, 1008);
        var h = r.HandleForTest(0);
        var seen = new List<float>();
        r.LeftFractionCommitted += f => seen.Add(f);

        h.IsPressed = true;
        h.OnMouseDown(MouseButton.Left, 4, 60);
        h.OnMouseMove(4 + 160, 60);
        h.IsPressed = false;
        h.OnMouseUp(MouseButton.Left, 4 + 160, 60);

        Assert.Null(r.LeftPreferredWidth);
        Assert.Equal(400, LeftWidth(r));
        Assert.Equal([0.4f], seen);
    }

    [Fact]
    public void Collapsing_and_showing_the_left_pane_keeps_it()
    {
        var r = TwoPane();
        r.LeftPreferredWidth = 240;
        Arrange(r, 1008);

        r.SetPanelCollapsed(0, true);
        Arrange(r, 1008);
        Assert.Equal(240, r.LeftPreferredWidth);
        Assert.Equal(1008, r.PanelRectForTest(1).Width); // nothing applied while the pane is hidden

        r.SetPanelCollapsed(0, false);
        Arrange(r, 1008);
        Assert.Equal(240, LeftWidth(r));
    }

    [Fact]
    public void Setting_it_raises_no_commit()
    {
        var r = TwoPane();
        bool raised = false;
        r.LeftFractionCommitted += _ => raised = true;

        r.LeftPreferredWidth = 240;
        r.LeftPreferredMaxFraction = 0.3f;
        Arrange(r, 1008);
        r.LeftPreferredWidth = 300;
        Arrange(r, 1008);

        Assert.False(raised);
    }

    [Fact]
    public void The_width_is_in_dip_and_scales_with_the_window()
    {
        // Layout runs in logical units (1 unit = 1 px at 96 DPI), and a child converts its bounds at
        // its window's scale: so 360 DIP is 360 units and 540 physical pixels at 150%.
        var window = new Window();
        var r = TwoPane();
        window.Add(r);
        r.OwnerWindow = window;
        r.Left!.OwnerWindow = window;
        window.SetScalesForTest(monitorScale: 1.5f, zoom: 1f);
        r.LeftPreferredWidth = 360;

        Arrange(r, 1208);

        Assert.Equal(360, LeftWidth(r));
        Assert.Equal(540, DpiUtil.ToPhysical(LeftWidth(r), r.Left.BoundsScaleForTest));
    }

    [Fact]
    public void A_split_of_three_panes_ignores_it()
    {
        var r = new Resizable();
        r.AddPanel(new Panel());
        r.AddPanel(new Panel());
        r.AddPanel(new Panel());
        Arrange(r, 916); // 900 after two handles
        int before = LeftWidth(r);

        r.LeftPreferredWidth = 120;
        Arrange(r, 916);

        Assert.Equal(before, LeftWidth(r));
        Assert.Equal(300, before);
    }

    // A third of its own width, resolved in each layout.
    private sealed class ThirdSplit : Resizable
    {
        public override void PerformLayout()
        {
            if (LeftPreferredWidth is not null)
                SeedLeftPreferredWidth(Width / 3);
            base.PerformLayout();
        }
    }

    [Fact]
    public void A_subclass_seeds_it_from_its_own_extent_until_a_resize_moves_the_pane()
    {
        var r = new ThirdSplit { LeftPreferredWidth = 1 };
        r.AddPanel(new Panel());
        r.AddPanel(new Panel());

        Arrange(r, 900);
        Assert.Equal(300, LeftWidth(r));
        Arrange(r, 1200);
        Assert.Equal(400, LeftWidth(r));

        r.NudgeHandleForTest(0, 10f);
        Assert.Null(r.LeftPreferredWidth);
        Assert.NotEqual(400, LeftWidth(r));
    }
}
