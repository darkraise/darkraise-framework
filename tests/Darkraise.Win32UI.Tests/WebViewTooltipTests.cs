using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class WebViewTooltipTests : IDisposable
{
    public WebViewTooltipTests()
    {
        ThemeManager.Initialize();
        Tooltip.ResetWarmChainForTest();
    }

    public void Dispose() => Tooltip.ResetWarmChainForTest();

    private const string Blocks =
        "<style>div { height: 20px }</style><div id=a title='First'><b id=in>x</b></div><div id=b title='Second'></div><div id=c></div>";

    [Fact]
    public void The_title_under_the_pointer_waits_to_be_shown_and_goes_with_it()
    {
        using var web = new WebViewHarness().Load(Blocks);
        Assert.Null(web.View.TooltipForTest);

        web.View.HoverElement("#in");
        Tooltip tip = web.View.TooltipForTest!;
        Assert.Equal(("First", true), (tip.Text, tip.IsHoverPendingForTest));
        tip.AdvanceHoverClockForTest(400);
        Assert.False(tip.IsOpen);

        web.View.HoverElement("#b");
        Assert.Equal(("Second", true), (tip.Text, tip.IsHoverPendingForTest));

        web.View.HoverElement("#c");
        Assert.Equal((false, false), (tip.IsOpen, tip.IsHoverPendingForTest));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_open_tooltip_closes_as_the_pointer_or_the_page_goes(bool loads)
    {
        using var web = new WebViewHarness().Load(Blocks);
        web.View.HoverElement("#a");
        Tooltip tip = web.View.TooltipForTest!;
        tip.MarkOpenForTest();
        Assert.True(tip.IsOpen);

        if (loads)
            web.Load("<p>Other</p>");
        else
            web.View.HoverElement("#c");

        Assert.False(tip.IsOpen);
    }

    [Fact]
    public void A_very_long_title_is_cut_off()
    {
        using var web = new WebViewHarness().Load($"<div id=a style='height: 20px' title='{new string('x', 5000)}'></div>");

        web.View.HoverElement("#a");

        Assert.Equal(1024, web.View.TooltipForTest!.Text!.Length);
    }
}
