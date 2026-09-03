namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ScrollViewerHugContentTests
{
    public ScrollViewerHugContentTests() => ThemeManager.Initialize();

    private static ScrollViewer Hugging(int childHeight, int maxHeight = 0)
    {
        var sv = new ScrollViewer { HugContent = true };
        if (maxHeight > 0)
            sv.MaxHeight = maxHeight;
        sv.Add(new Panel { Height = childHeight });
        return sv;
    }

    [Fact]
    public void Hug_ReportsContentHeight_WhenContentFitsTheOffer()
    {
        Assert.Equal(300, Hugging(300).Measure(new Size(400, 4096)).Height);
    }

    [Fact]
    public void Hug_ClampsToMaxHeight_WhenContentOverflowsIt()
    {
        Assert.Equal(620, Hugging(3000, maxHeight: 620).Measure(new Size(400, 4096)).Height);
    }

    [Fact]
    public void Hug_NeverExceedsTheOffer()
    {
        Assert.Equal(100, Hugging(300).Measure(new Size(400, 100)).Height);
    }

    [Fact]
    public void Hug_ReportsContentHeight_WhenOfferIsInfinite()
    {
        Assert.Equal(300, Hugging(300).Measure(new Size(400, int.MaxValue)).Height);
    }

    [Fact]
    public void WithoutHug_StillFillsTheOffer()
    {
        var sv = new ScrollViewer();
        sv.Add(new Panel { Height = 300 });
        Assert.Equal(4096, sv.Measure(new Size(400, 4096)).Height);
    }

    [Fact]
    public void Hug_YieldsToAnAuthoredHeight()
    {
        var sv = new ScrollViewer { HugContent = true, Height = 200 };
        sv.Add(new Panel { Height = 300 });
        Assert.Equal(200, sv.Measure(new Size(400, 4096)).Height);
    }

    [Fact]
    public void Hug_DoesNotChangeTheWidthContract()
    {
        Assert.Equal(400, Hugging(300).Measure(new Size(400, 4096)).Width);
    }
}
