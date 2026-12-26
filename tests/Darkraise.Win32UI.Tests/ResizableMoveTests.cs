namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// What a move of a handle does to a split of three or more panes whose bounds bend the declared shares: it moves its own
/// two panes by the way the pointer went and no other, the next width goes on from what it left, and a reset undoes it.
/// </summary>
[Collection("ThemeManager")]
public class ResizableMoveTests
{
    private const int VkReturn = 0x0D;
    private const int VkLeft = 0x25;

    public ResizableMoveTests() => ThemeManager.Initialize();

    // Panes of these declared shares (0 = auto) and pixel bounds (0 = none), with the default 8 px handles between them.
    private static Resizable Split(int width, float[] shares, int[]? floors = null, int[]? ceilings = null)
    {
        var r = new Resizable();
        for (int i = 0; i < shares.Length; i++)
            r.AddPanel(new Panel(), shares[i], minPixels: floors?[i] ?? 0, maxPixels: ceilings?[i] ?? 0);
        Arrange(r, width);
        return r;
    }

    private static void Arrange(Resizable r, int width)
    {
        r.IsVisualNode = true;
        r.ArrangeOverride(new Rectangle(0, 0, width, 120));
    }

    private static int[] Widths(Resizable r) =>
        [.. Enumerable.Range(0, r.PanelCountForTest).Select(i => r.PanelRectForTest(i).Width)];

    private static void Drag(Resizable r, int handle, int by)
    {
        var band = r.HandleForTest(handle);
        r.ResizeFromHandleForTest(handle, band.X + band.Width / 2f + by);
    }

    private static void Press(Resizable r, int handle, int key) => r.HandleForTest(handle).OnKeyDown(key, shift: false);

    private static void AssertNear(int[] expected, int[] actual, int tolerance) =>
        Assert.True(
            expected.Zip(actual, (e, a) => Math.Abs(e - a)).Max() <= tolerance,
            $"expected [{string.Join(", ", expected)}] within {tolerance}, got [{string.Join(", ", actual)}]"
        );

    [Theory]
    [InlineData(2560, new[] { 20f, 0, 0 }, new[] { 200, 0, 0 }, new[] { 320, 0, 0 }, 0, -1, new[] { 319, 1113, 1112 })]
    [InlineData(3840, new[] { 25f, 0, 0 }, new[] { 200, 0, 0 }, new[] { 480, 0, 0 }, 0, -1, new[] { 479, 1673, 1672 })]
    [InlineData(900, new[] { 20f, 0, 0 }, new[] { 280, 0, 0 }, new[] { 0, 0, 0 }, 0, 1, new[] { 281, 301, 302 })]
    [InlineData(2560, new[] { 20f, 40, 40 }, new[] { 0, 0, 0 }, new[] { 320, 0, 0 }, 0, -1, new[] { 319, 1113, 1112 })]
    [InlineData(2560, new[] { 0f, 0, 20 }, new[] { 0, 0, 0 }, new[] { 0, 0, 320 }, 1, 1, new[] { 1112, 1113, 319 })]
    [InlineData(2560, new[] { 0f, 20, 0 }, new[] { 0, 0, 0 }, new[] { 0, 320, 0 }, 0, 1, new[] { 1113, 319, 1112 })]
    [InlineData(2444, new[] { 20f, 0, 0, 0 }, new[] { 0, 0, 0, 0 }, new[] { 320, 0, 0, 0 }, 0, -1, new[] { 319, 701, 700, 700 })]
    // Two auto panes beside the pair, of which a ceiling holds one: they ask for different shares from then on.
    [InlineData(
        2560,
        new[] { 0f, 20, 20, 0 },
        new[] { 0, 0, 0, 0 },
        new[] { 320, 320, 0, 0 },
        1,
        -1,
        new[] { 320, 319, 759, 1138 }
    )]
    public void One_pixel_off_a_bound_is_one_pixel_and_the_next_width_keeps_it(
        int width,
        float[] shares,
        int[] floors,
        int[] ceilings,
        int handle,
        int by,
        int[] expected
    )
    {
        var r = Split(width, shares, floors, ceilings);

        Drag(r, handle, by);

        Assert.Equal(expected, Widths(r));
        Arrange(r, width + 2);
        AssertNear(expected, Widths(r), 2);
    }

    [Fact]
    public void An_arrow_key_off_a_ceiling_moves_the_two_panes_of_its_handle_only()
    {
        var r = Split(2560, [20f, 0f, 0f], ceilings: [320, 0, 0]);

        Press(r, 0, VkLeft); // 1% of 2544 px

        Assert.Equal([295, 1137, 1112], Widths(r));
    }

    [Fact]
    public void Whatever_the_bounds_a_move_takes_its_pane_to_the_pointer_and_a_reset_takes_it_back()
    {
        var random = new Random(1);
        for (int n = 0; n < 4000; n++)
        {
            int count = random.Next(3, 5);
            var shares = new float[count];
            var floors = new int[count];
            var ceilings = new int[count];
            for (int i = 0; i < count; i++)
            {
                shares[i] = random.Next(3) == 0 ? 0 : random.Next(5, 90);
                floors[i] = random.Next(2) == 0 ? 0 : random.Next(40, 240);
                ceilings[i] = random.Next(2) == 0 ? 0 : floors[i] + random.Next(20, 400);
            }
            int width = random.Next(700, 2500);
            int handle = random.Next(count - 1);
            int by = random.Next(-300, 300);
            var r = Split(width, shares, floors, ceilings);
            int[] before = Widths(r);
            int pair = before[handle] + before[handle + 1];
            int low = Math.Max(floors[handle], ceilings[handle + 1] == 0 ? 0 : pair - ceilings[handle + 1]);
            int high = Math.Min(ceilings[handle] == 0 ? pair : ceilings[handle], pair - floors[handle + 1]);
            int[] expected = [.. before];
            if (low <= high)
                expected[handle] = Math.Clamp(before[handle] + by, low, high);
            expected[handle + 1] = pair - expected[handle];

            string split = $"case {n}: {width} px, handle {handle} by {by}, shares [{string.Join(", ", shares)}], ";
            split += $"floors [{string.Join(", ", floors)}], ceilings [{string.Join(", ", ceilings)}]: ";
            split += string.Join(", ", before);
            void Check(int[] want, string when) =>
                Assert.True(
                    want.Zip(Widths(r), (e, a) => Math.Abs(e - a)).Max() <= 1,
                    $"{split}; {when} [{string.Join(", ", want)}] became [{string.Join(", ", Widths(r))}]"
                );

            if (floors.Sum() <= width - 8 * (count - 1))
                Assert.True(before.Zip(floors, (size, floor) => size >= floor - 1).All(held => held), split);
            Assert.True(before.Zip(ceilings, (size, ceiling) => ceiling == 0 || size <= ceiling + 1).All(held => held), split);
            Drag(r, handle, by);
            Check(expected, "after the move");
            Press(r, handle, VkReturn);
            Check(before, "after a reset");
            Drag(r, handle, by);
            Arrange(r, width + 200);
            Press(r, handle, VkReturn);
            Check(Widths(Split(width + 200, shares, floors, ceilings)), "after a reset at another width");
        }
    }

    [Fact]
    public void A_pane_that_a_bound_holds_beside_the_pair_keeps_its_declared_share()
    {
        var r = Split(3840, [20f, 0f, 20f], ceilings: [480, 0, 480]);

        Drag(r, 0, -80);

        Assert.Equal([400, 2944, 480], Widths(r));
        Arrange(r, 1616);
        Assert.Equal(320, r.PanelRectForTest(2).Width); // 20% of 1600
    }

    [Fact]
    public void A_held_pane_keeps_its_share_of_the_panes_shown_beside_a_collapsed_one()
    {
        var r = Split(1016, [20f, 30f, 30f, 20f], floors: [300, 0, 0, 0]);
        r.SetPanelCollapsed(3, true);

        Drag(r, 1, 50);

        Assert.Equal([300, 400, 300, 0], Widths(r));
        Arrange(r, 2016);
        Assert.Equal(500, r.PanelRectForTest(0).Width); // 20 of 80
    }

    [Fact]
    public void A_reset_after_a_move_off_a_ceiling_brings_back_the_declared_split()
    {
        var r = Split(2560, [20f, 0f, 0f], [200, 0, 0], [320, 0, 0]);
        Drag(r, 0, -60);

        Press(r, 0, VkReturn);

        Assert.Equal([320, 1112, 1112], Widths(r));
        Arrange(r, 1016);
        Assert.Equal([200, 400, 400], Widths(r));
    }

    [Fact]
    public void A_reset_of_one_handle_keeps_what_the_other_handle_left()
    {
        var r = Split(1016, [20f, 40f, 40f], floors: [100, 0, 0]);
        Drag(r, 1, 100);
        Drag(r, 0, 100);

        Press(r, 0, VkReturn);

        AssertNear([233, 467, 300], Widths(r), 1); // declared 20 : 40
        Arrange(r, 2016);
        AssertNear([467, 933, 600], Widths(r), 1);
    }

    [Fact]
    public void A_reset_undoes_a_move_made_after_another_handle_was_reset()
    {
        var r = Split(1016, [20f, 30f, 0f]);
        Drag(r, 0, 50);
        Press(r, 0, VkReturn);
        Drag(r, 1, 50);

        Press(r, 1, VkReturn);
        Press(r, 1, VkReturn); // a second time changes nothing

        Assert.Equal([200, 300, 500], Widths(r));
        r.SetPanelCollapsed(0, true);
        AssertNear([0, 302, 706], Widths(r), 1); // the last pane is auto again and takes what the first one frees
    }

    [Fact]
    public void A_reset_beside_another_moved_handle_goes_by_the_split_of_the_panes_shown()
    {
        var r = Split(1016, [20f, 30f, 0f, 20f]);
        r.SetPanelCollapsed(3, true);
        Assert.Equal([200, 300, 500, 0], Widths(r)); // the auto pane has what the collapsed one left
        Drag(r, 0, 100);
        Drag(r, 1, 100);

        Press(r, 1, VkReturn);

        AssertNear([300, 262, 438, 0], Widths(r), 1); // 30 : 50
    }

    [Theory]
    [InlineData(new[] { 20f, 0, 0 }, new[] { 320, 0, 0 }, 1, 100, 0, -60, new[] { 320, 1212, 1012 }, new[] { 214, 428, 358 })]
    [InlineData(new[] { 0f, 0, 20 }, new[] { 0, 0, 320 }, 0, -100, 1, 60, new[] { 1012, 1212, 320 }, new[] { 358, 428, 214 })]
    public void A_reset_beside_another_moved_handle_asks_for_the_declared_proportion_a_ceiling_hides(
        float[] shares,
        int[] ceilings,
        int other,
        int otherBy,
        int handle,
        int by,
        int[] wide,
        int[] narrow
    )
    {
        var r = Split(2560, shares, ceilings: ceilings);
        Drag(r, other, otherBy);
        Drag(r, handle, by);

        Press(r, handle, VkReturn);

        AssertNear(wide, Widths(r), 1);
        Arrange(r, 2562);
        AssertNear(wide, Widths(r), 2);
        Arrange(r, 1016);
        AssertNear(narrow, Widths(r), 1);
    }

    [Fact]
    public void A_reset_beside_a_pane_that_a_floor_holds_goes_by_the_share_it_was_declared_with()
    {
        var r = Split(1016, [50f, 25f, 25f], [0, 0, 300]);
        r.NudgeHandleForTest(0, -10f);

        Press(r, 1, VkReturn);

        AssertNear([367, 317, 317], Widths(r), 1); // declared 25 : 25
    }

    // Too narrow for either pane to move: nothing shows until the window is wide again.
    [Fact]
    public void A_reset_between_two_panes_at_their_floors_shows_at_the_next_width_and_keeps_the_third()
    {
        var r = Split(1616, [20f, 40f, 40f], [200, 300, 0]);
        Drag(r, 1, -100);
        Drag(r, 0, 100);
        Assert.Equal([420, 440, 740], Widths(r));
        Arrange(r, 616);
        Assert.Equal([200, 300, 100], Widths(r));

        Press(r, 0, VkReturn);

        Assert.Equal([200, 300, 100], Widths(r));
        Arrange(r, 1616);
        AssertNear([287, 573, 740], Widths(r), 1); // declared 20 : 40
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_reset_brings_back_the_declared_split_whatever_was_collapsed(bool atTheMove, bool atTheReset)
    {
        var r = Split(1016, [20f, 0f, 20f]);
        r.SetPanelCollapsed(2, atTheMove);
        r.NudgeHandleForTest(0, 5f);
        r.SetPanelCollapsed(2, atTheReset);

        Press(r, 0, VkReturn);

        Assert.Equal(atTheReset ? [202, 806, 0] : [200, 600, 200], Widths(r));
        Assert.Equal(0.2f, r.LeftRequestedFraction, 4);
        r.SetPanelCollapsed(2, false);
        Assert.Equal([200, 600, 200], Widths(r));
    }

    [Theory]
    [InlineData(new[] { 0f, 0, 0 }, 101, new[] { 400, 267, 333 })] // 605 : 403 of the 1008 px the two share
    [InlineData(new[] { 20f, 0, 50 }, 302, new[] { 250, 250, 500 })] // 504 : 504
    public void A_collapsed_pane_gets_its_share_back_after_a_move_beside_it(float[] shares, int by, int[] expected)
    {
        var r = Split(1016, shares);
        r.SetPanelCollapsed(2, true);
        Drag(r, 0, by);

        r.SetPanelCollapsed(2, false);

        Assert.Equal(expected, Widths(r));
    }

    [Fact]
    public void An_auto_pane_beside_the_pair_still_takes_what_a_collapse_frees()
    {
        var r = Split(1016, [20f, 30f, 0f]);
        Drag(r, 0, 50);

        r.SetPanelCollapsed(0, true);

        Assert.Equal([0, 252, 756], Widths(r)); // the second pane keeps its 25%
    }

    // The auto pane of the pair filled up what the collapsed one had left; the floor must go on holding the first pane.
    [Fact]
    public void A_pane_at_its_floor_stays_there_after_a_move_beside_it_and_a_collapsed_pane()
    {
        var r = Split(2168, [9f, 6f, 0f, 69f], [200, 0, 0, 0]);
        r.SetPanelCollapsed(3, true);
        Assert.Equal([200, 129, 1823, 0], Widths(r));

        Drag(r, 1, 100);

        Assert.Equal([200, 229, 1723, 0], Widths(r));
        Arrange(r, 2170);
        AssertNear([200, 229, 1723, 0], Widths(r), 2);
    }

    // In a window with a frame clock a reset eases. The move was made in a wide window, where the first pane was at its
    // ceiling, so in this narrow one all three go back.
    private static Resizable StartEasedReset()
    {
        var window = new Window();
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var r = Split(2560, [20f, 0f, 0f], ceilings: [320, 0, 0]);
        window.Add(r);
        r.OwnerWindow = window;
        Drag(r, 0, -60);
        Arrange(r, 1016);
        Press(r, 0, VkReturn);
        Assert.Equal([102, 461, 437], Widths(r));
        return r;
    }

    private static void Tick(Resizable r, float part) => ((IFrameTickable)r).OnFrameTick(ThemeTokens.MotionStateMs * part);

    [Fact]
    public void An_eased_reset_takes_every_pane_back()
    {
        using var motion = new MotionSettingsScope(true);
        var r = StartEasedReset();

        Tick(r, 0.5f);
        AssertNear([151, 430, 419], Widths(r), 1);
        Tick(r, 0.5f);

        Assert.Equal([200, 400, 400], Widths(r));
    }

    [Fact]
    public void A_window_resized_while_a_reset_eases_shows_the_declared_split()
    {
        using var motion = new MotionSettingsScope(true);
        var r = StartEasedReset();
        Tick(r, 0.5f);

        Arrange(r, 2560);
        Tick(r, 0.5f);

        Assert.Equal([320, 1112, 1112], Widths(r));
    }

    [Fact]
    public void A_drag_while_a_reset_eases_ends_it()
    {
        using var motion = new MotionSettingsScope(true);
        var r = StartEasedReset();
        Tick(r, 0.5f);

        Drag(r, 0, 10);
        Tick(r, 0.5f);

        AssertNear([161, 420, 419], Widths(r), 1);
    }

    // The shares add up to 100 only as far as single precision goes; the rest is no room for an auto pane.
    [Fact]
    public void A_pane_added_after_a_move_is_seen()
    {
        for (int by = -400; by <= 400; by++)
        {
            var r = Split(1016, [0f, 0f, 0f]);
            Drag(r, 1, by);

            r.AddPanel(new Panel());

            Assert.True(r.PanelRectForTest(3).Width > 100, $"after a move by {by}: {string.Join(", ", Widths(r))}");
        }
    }
}
