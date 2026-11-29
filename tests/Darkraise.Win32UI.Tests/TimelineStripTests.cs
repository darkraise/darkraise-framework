using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class TimelineStripTests
{
    private const int VkLeft = 0x25,
        VkRight = 0x27;

    public TimelineStripTests() => ThemeManager.Initialize();

    private static DateTimeOffset Day(int year, int month, int day) => new(year, month, day, 12, 0, 0, TimeSpan.Zero);

    private static TimelineStrip Strip(params DateTimeOffset[] items)
    {
        var strip = new TimelineStrip { Items = items };
        strip.IsVisualNode = true;
        strip.Measure(new Size(600, 100));
        strip.ArrangeOverride(new Rectangle(0, 0, 600, strip.Height));
        return strip;
    }

    [Fact]
    public void TheStrip_IsCellPlusEightHigh_AndEmptyHasNoSelection()
    {
        var strip = Strip();

        Assert.Equal(ThemeManager.Current.Cell + 8, strip.Height);
        Assert.Equal(-1, strip.SelectedIndex);
        Assert.Empty(strip.TickLayout);
    }

    [Fact]
    public void EachItem_GetsATick_InDateOrder()
    {
        var strip = Strip(Day(2026, 1, 10), Day(2026, 3, 1), Day(2026, 6, 20));

        Assert.Equal(3, strip.TickLayout.Count);
        Assert.True(strip.TickLayout[0].X < strip.TickLayout[1].X && strip.TickLayout[1].X < strip.TickLayout[2].X);
    }

    [Fact]
    public void AClick_SelectsTheNearestItem_AndRaisesSelectionChanged()
    {
        var strip = Strip(Day(2026, 1, 10), Day(2026, 3, 1), Day(2026, 6, 20));
        var raised = 0;
        strip.SelectionChanged += (_, _) => raised++;

        strip.OnMouseDown(MouseButton.Left, strip.TickLayout[1].X + 1, strip.Height / 2);
        strip.OnMouseUp(MouseButton.Left, strip.TickLayout[1].X + 1, strip.Height / 2);

        Assert.Equal(1, strip.SelectedIndex);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void LeftAndRight_MoveTheSelection_AndStopAtTheEnds()
    {
        var strip = Strip(Day(2026, 1, 10), Day(2026, 3, 1), Day(2026, 6, 20));
        strip.SelectedIndex = 0;

        strip.OnKeyDown(VkLeft);
        var atStart = strip.SelectedIndex;
        strip.OnKeyDown(VkRight);
        strip.OnKeyDown(VkRight);
        strip.OnKeyDown(VkRight);

        Assert.Equal(0, atStart);
        Assert.Equal(2, strip.SelectedIndex);
    }

    [Fact]
    public void TicksCloserThanTwoPixels_MergeIntoOneTallerTick()
    {
        var strip = Strip(Day(2020, 1, 1), Day(2026, 6, 1), Day(2026, 6, 1), Day(2026, 6, 1));

        Assert.Equal(2, strip.TickLayout.Count);
        Assert.True(strip.TickLayout[1].Height > strip.TickLayout[0].Height);
    }

    [Fact]
    public void AClickOnAMergedTick_SelectsTheNearestItemByDate()
    {
        var strip = Strip(Day(2020, 1, 1), Day(2026, 6, 1), Day(2026, 6, 1));

        strip.OnMouseDown(MouseButton.Left, strip.TickLayout[1].X, strip.Height / 2);
        strip.OnMouseUp(MouseButton.Left, strip.TickLayout[1].X, strip.Height / 2);

        Assert.True(strip.SelectedIndex is 1 or 2);
    }

    [Fact]
    public void OneItem_SpansAtLeastOneMonth_AndSitsInsideTheStrip()
    {
        var strip = Strip(Day(2026, 5, 15));

        var tick = Assert.Single(strip.TickLayout);
        Assert.InRange(tick.X, 1, 599);
    }
}
