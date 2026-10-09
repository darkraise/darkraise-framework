namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ScrollViewerOverflowTests
{
    public ScrollViewerOverflowTests() => ThemeManager.Initialize();

    [Theory]
    [InlineData(ScrollOverflow.Hidden, false, false)]
    [InlineData(ScrollOverflow.Vertical, true, false)]
    [InlineData(ScrollOverflow.Horizontal, false, true)]
    [InlineData(ScrollOverflow.Both, true, true)]
    public void Overflow_MapsToScrollEnabledBools(ScrollOverflow overflow, bool v, bool h)
    {
        var sv = new ScrollViewer { Overflow = overflow };
        Assert.Equal(v, sv.VerticalScrollEnabled);
        Assert.Equal(h, sv.HorizontalScrollEnabled);
        Assert.Equal(overflow, sv.Overflow); // getter round-trips
    }

    [Fact]
    public void Overflow_DefaultsToVertical() => Assert.Equal(ScrollOverflow.Vertical, new ScrollViewer().Overflow);
}
