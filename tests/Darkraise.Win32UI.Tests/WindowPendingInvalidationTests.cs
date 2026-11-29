namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

public class WindowPendingInvalidationTests
{
    [Theory]
    [InlineData("union")]
    [InlineData("clipped")]
    [InlineData("no layout size")]
    public void InvalidateRegion_unions_clips_to_the_layout_size_and_take_resets(string row)
    {
        var window = WindowTreeFixture.Create(layoutSize: row != "no layout size");
        window.TakePendingInvalidation();

        Rectangle expected;
        switch (row)
        {
            case "union":
                window.InvalidateRegion(new Rectangle(10, 10, 20, 20));
                window.InvalidateRegion(new Rectangle(100, 50, 10, 10));
                expected = new Rectangle(10, 10, 100, 50);
                break;
            case "clipped":
                window.InvalidateRegion(new Rectangle(790, 590, 40, 40));
                expected = new Rectangle(790, 590, 10, 10);
                break;
            default:
                window.InvalidateRegion(new Rectangle(790, 590, 40, 40));
                expected = new Rectangle(790, 590, 40, 40);
                break;
        }

        Assert.Equal(expected, window.PendingDirtyForTest);
        var (dirty, whole) = window.TakePendingInvalidation();
        Assert.Equal(expected, dirty);
        Assert.False(whole);
        Assert.Null(window.PendingDirtyForTest);
    }

    [Fact]
    public void InvalidateRegion_wholly_outside_the_layout_size_records_nothing()
    {
        var window = WindowTreeFixture.Create();
        window.TakePendingInvalidation();

        window.InvalidateRegion(new Rectangle(900, 700, 10, 10));

        Assert.Equal((null, false), window.TakePendingInvalidation());
    }

    [Fact]
    public void InvalidateVisual_sets_the_whole_window_flag_and_suppression_records_nothing()
    {
        var window = WindowTreeFixture.Create();
        window.TakePendingInvalidation();
        int before = window.InvalidateVisualCountForTest;

        window.InvalidateVisual();

        Assert.True(window.PendingWholeWindowForTest);
        Assert.Equal(before + 1, window.InvalidateVisualCountForTest);
        Assert.True(window.TakePendingInvalidation().WholeWindow);
        Assert.False(window.PendingWholeWindowForTest);

        window.InvalidationSuppressed = true;
        window.InvalidateVisual();
        window.InvalidateRegion(new Rectangle(0, 0, 5, 5));

        Assert.False(window.PendingWholeWindowForTest);
        Assert.Null(window.PendingDirtyForTest);
        Assert.Equal(before + 1, window.InvalidateVisualCountForTest);
    }

    [Theory]
    [InlineData("none", 32, 32, 32, 32)]
    [InlineData("shadow", 32, 32, 32, 44)]
    [InlineData("shadow and ring", 37, 32, 37, 49)]
    [InlineData("inset", 32, 32, 32, 32)]
    public void OverscanOf_is_the_larger_of_32_and_the_reach_per_side(string row, int left, int top, int right, int bottom)
    {
        var shadow = new BoxShadow(0, 12, 24, 8, Color.Black);
        var style = row switch
        {
            "shadow" => new BoxStyle { Shadows = new[] { shadow } },
            "shadow and ring" => new BoxStyle
            {
                Shadows = new[] { shadow },
                FocusRing = new FocusRing(Color.Black, Width: 3, Offset: 2),
            },
            "inset" => new BoxStyle { Shadows = new[] { new BoxShadow(0, 0, 100, 0, Color.Black, Inset: true) } },
            _ => new BoxStyle(),
        };

        Assert.Equal(new PartialRepaint.Overscan(left, top, right, bottom), PartialRepaint.OverscanOf(style));
    }
}
