namespace Darkraise.Win32UI.Tests.Scenes;

using Darkraise.Win32UI.Scenes;

public sealed class PointerPlacementTests
{
    // A 1920 by 1080 screen and a 976 by 679 window at (100, 50).
    private const int ScreenWidth = 1920;
    private const int ScreenHeight = 1080;
    private static readonly Native.RECT Window = Rect(100, 50, 976, 679);

    private static Native.RECT Rect(int left, int top, int width, int height) =>
        new()
        {
            Left = left,
            Top = top,
            Right = left + width,
            Bottom = top + height,
        };

    [Fact]
    public void A_pointer_outside_the_window_moves_nothing()
    {
        Assert.Null(PointerPlacement.AwayFrom(Window, ScreenWidth, ScreenHeight, 1500, 900));
        Assert.Null(PointerPlacement.AwayFrom(Window, ScreenWidth, ScreenHeight, 1076, 300)); // the right edge is outside
    }

    [Fact]
    public void A_pointer_left_of_the_middle_sends_the_window_to_the_right_edge()
    {
        Assert.Equal((ScreenWidth - 976, 50), PointerPlacement.AwayFrom(Window, ScreenWidth, ScreenHeight, 300, 300));
    }

    [Fact]
    public void A_pointer_right_of_the_middle_sends_the_window_to_the_left_edge()
    {
        var right = Rect(900, 50, 976, 679);
        Assert.Equal((0, 50), PointerPlacement.AwayFrom(right, ScreenWidth, ScreenHeight, 1500, 300));
    }

    [Fact]
    public void A_pointer_no_side_clears_moves_the_window_up_or_down()
    {
        // x = 960 is inside both a left-edge and a right-edge window 976 wide.
        Assert.Equal((100, ScreenHeight - 679), PointerPlacement.AwayFrom(Window, ScreenWidth, ScreenHeight, 960, 200));
        var low = Rect(100, 400, 976, 679);
        Assert.Equal((100, 0), PointerPlacement.AwayFrom(low, ScreenWidth, ScreenHeight, 960, 900));
    }

    [Fact]
    public void A_pointer_no_placement_clears_leaves_the_window_where_it_is()
    {
        Assert.Null(PointerPlacement.AwayFrom(Window, ScreenWidth, ScreenHeight, 960, 540));
    }

    [Theory]
    [InlineData(100, 50, true)]
    [InlineData(1075, 728, true)]
    [InlineData(1076, 300, false)]
    [InlineData(500, 729, false)]
    [InlineData(99, 300, false)]
    public void The_client_contains_its_left_and_top_edges_only(int x, int y, bool inside)
    {
        Assert.Equal(inside, PointerPlacement.Contains(Window, x, y));
    }
}
