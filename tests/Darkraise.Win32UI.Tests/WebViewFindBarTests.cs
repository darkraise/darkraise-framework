using Darkraise.Web;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class WebViewFindBarTests
{
    private const string Page =
        "<p>one two</p><div style='height:2000px'></div><p id=b>Two</p><input id=i value=x style='display:block'>";

    public WebViewFindBarTests() => ThemeManager.Initialize();

    [Fact]
    public void Ctrl_F_opens_the_bar_which_counts_and_steps_through_the_matches()
    {
        using var web = new WebViewHarness().Load(Page);
        Assert.False(web.View.IsFindBarOpen);

        Assert.True(web.View.PressKey("f", WebModifiers.Control));
        Assert.True(web.View.IsFindBarOpen);
        Assert.Equal("", web.View.FindBar!.Counter);

        Type(web, "two");
        Assert.Equal("1 of 2", web.View.FindBar.Counter);
        web.View.PressKey("F3", WebModifiers.Shift);
        Assert.Equal("2 of 2", web.View.FindBar.Counter);
        Assert.InRange(web.View.BoxOf("#b")!.Value.Y, 0, 299);

        web.View.PressKey("F3");
        Assert.Equal("1 of 2", web.View.FindBar.Counter);
        web.Held = WebModifiers.Shift;
        web.View.FindBar.Input.RaiseSubmittedForTest();
        Assert.Equal("2 of 2", web.View.FindBar.Counter);
        Assert.True(web.View.FindBar.Input.KeyInterceptor!(0x72));
        Assert.Equal("1 of 2", web.View.FindBar.Counter);
        web.View.FindBar.Previous.OnClick();
        web.View.FindBar.Next.OnClick();
        Assert.Equal("1 of 2", web.View.FindBar.Counter);
        web.View.FindBar.Previous.OnClick();
        Assert.Equal("2 of 2", web.View.FindBar.Counter);
        web.View.FindBar.CaseToggle.OnClick();
        Assert.Equal("1 of 1", web.View.FindBar.Counter);
    }

    [Fact]
    public void Escape_closes_the_bar_and_ends_the_search()
    {
        using var web = new WebViewHarness().Load(Page);
        web.View.ShowFindBar();
        Type(web, "zebra");
        Assert.Equal("No results", web.View.FindBar!.Counter);

        Assert.True(web.View.PressKey("Escape"));
        Assert.False(web.View.IsFindBarOpen);
        Assert.Equal(0, web.Page.Found.Count);
        Assert.False(web.View.PressKey("Escape"));

        // F3 opens it again with the same text.
        web.View.PressKey("F3");
        Assert.True(web.View.IsFindBarOpen);
        Assert.Equal("No results", web.View.FindBar!.Counter);
    }

    [Fact]
    public void The_search_goes_on_in_a_page_loaded_while_the_bar_is_open()
    {
        using var web = new WebViewHarness().Load(Page);
        web.View.ShowFindBar();
        Type(web, "two");
        web.Load("<p>two two two</p>");
        Assert.Equal("1 of 3", web.View.FindBar!.Counter);
    }

    [Fact]
    public void A_host_opens_the_bar_with_a_text()
    {
        using var web = new WebViewHarness().Load("<p>one two two</p>");
        web.View.ShowFindBar("two");
        Assert.Equal("1 of 2", web.View.FindBar!.Counter);
        web.View.ShowFindBar("one");
        Assert.Equal("1 of 1", web.View.FindBar.Counter);
        web.View.CloseFindBar();
        web.View.ShowFindBar();
        Assert.Equal("1 of 1", web.View.FindBar.Counter);
    }

    [Fact]
    public void A_page_can_keep_the_keys_and_a_host_turn_the_bar_off()
    {
        using var web = new WebViewHarness().Load("<script>onkeydown = e => { if (e.key == 'F3') e.preventDefault() }</script>x");
        web.View.PressKey("F3");
        Assert.False(web.View.IsFindBarOpen);
        web.View.UsesFindBar = false;
        Assert.False(web.View.PressKey("f", WebModifiers.Control));
        Assert.False(web.View.IsFindBarOpen);
    }

    [Fact]
    public void The_bar_stands_in_the_top_right_corner_of_the_view()
    {
        using var web = new WebViewHarness(600).Load(Page);
        web.View.ShowFindBar();
        var bar = web.View.FindBar!;
        Assert.True(bar.X > 100 && bar.X + bar.Width <= 600 && bar.Y >= 0 && bar.Height > 0);
        web.View.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 300));
        Assert.True(bar.X > 300 && bar.X + bar.Width <= 800);
    }

    private static void Type(WebViewHarness web, string text)
    {
        web.View.FindBar!.Input.EchoTextChangedOnSetForTest = true;
        web.View.FindBar.Input.Text = text;
    }
}
