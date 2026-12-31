using Darkraise.Browser.Model;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class BrowserWindowModelTests
{
    private readonly BrowserWindowModel _window = new();
    private readonly List<string> _events = [];

    public BrowserWindowModelTests()
    {
        _window.TabsChanged += (_, _) => _events.Add("tabs");
        _window.ActiveTabChanged += (_, _) => _events.Add("active");
        _window.Emptied += (_, _) => _events.Add("emptied");
    }

    [Fact]
    public void A_pages_tabs_stand_after_it_and_closing_one_returns_to_it()
    {
        BrowserTab first = _window.Open();
        BrowserTab last = _window.Open(activate: false);
        BrowserTab one = _window.Open(activate: false, first);
        BrowserTab two = _window.Open(activate: true, first);
        Assert.Equal([first, one, two, last], _window.Tabs);
        Assert.Equal(["tabs", "active", "tabs", "tabs", "tabs", "active"], _events);

        _window.Close(two);
        Assert.Same(first, _window.ActiveTab);
        _window.Close(first);
        Assert.Same(one, _window.ActiveTab);
        _window.Close(last);
        _events.Clear();
        _window.Close(one);
        Assert.Null(_window.ActiveTab);
        Assert.Equal(["tabs", "emptied"], _events);
        _window.Close(one);
        Assert.Equal(2, _events.Count);
    }

    [Fact]
    public void A_closed_tab_comes_back_where_it_was_and_an_empty_one_does_not()
    {
        BrowserTab first = _window.Open();
        first.Go("https://a.example/");
        BrowserTab second = _window.Open();
        _window.Close(second);
        _window.Close(first);
        _window.Open();

        Assert.True(_window.TryReopen(out BrowserTab? tab, out string? address));

        Assert.Equal((tab, "https://a.example/", TabState.Empty), (_window.Tabs[0], address, tab.State));
        Assert.Same(tab, _window.ActiveTab);
        Assert.False(_window.CanReopen);
        Assert.False(_window.TryReopen(out _, out _));
    }

    [Fact]
    public void A_tab_brought_back_waits_with_its_address_until_it_goes_there()
    {
        var last = new Session(["https://a.example/x", "https://b.example/"], 1, []);
        BrowserTab tab = _window.Restore(last, opensTabs: true)[0].Tab;

        Assert.Equal((TabState.Empty, "https://a.example/x"), (tab.State, tab.Waiting));
        Assert.Equal(("a.example", "https://a.example/x", TabIcon.Globe), (tab.Title, tab.BarText, tab.Icon));
        Assert.Equal(last.Tabs, _window.TakeSession().Tabs);
        Assert.Equal(1, _window.TakeSession().Active);

        tab.Go(tab.Waiting!);
        Assert.Equal((TabState.Loading, null), (tab.State, tab.Waiting));
    }

    [Fact]
    public void An_address_of_the_local_network_that_a_page_led_to_is_not_kept()
    {
        BrowserTab tab = _window.Open();
        tab.Go("http://router.example/reboot", byPage: true);
        // Closed before anybody knows where it is.
        Assert.Equal("", tab.AddressToKeep);
        tab.Fail(new TabFailure("http://router.example/reboot", NetworkFailure.RefusedLocalNetwork));
        _window.Open();

        Assert.Empty(_window.TakeSession().Tabs);
        _window.Close(tab);
        Assert.False(_window.CanReopen);
    }

    [Fact]
    public void Open_anyway_goes_to_the_address_that_the_user_was_led_to()
    {
        BrowserTab tab = _window.Open();
        tab.Go("https://short.example/a");
        tab.Fail(new TabFailure("http://router.example/reboot", NetworkFailure.RefusedLocalNetwork));

        Assert.Equal((TabState.Failed, "http://router.example/reboot"), (tab.State, tab.Address));
        Assert.Equal([ErrorAction.GoBack, ErrorAction.OpenAnyway], tab.Error!.Actions);
    }

    [Fact]
    public void Keys_and_dragging_reach_every_tab()
    {
        BrowserTab[] tabs = [_window.Open(), _window.Open(activate: false), _window.Open(activate: false)];

        _window.ActivateBy(-1);
        Assert.Same(tabs[2], _window.ActiveTab);
        _window.ActivateBy(1);
        Assert.Same(tabs[0], _window.ActiveTab);
        _window.ActivateAt(9);
        Assert.Same(tabs[2], _window.ActiveTab);
        _window.ActivateAt(4);
        _window.ActivateAt(2);
        Assert.Same(tabs[1], _window.ActiveTab);

        _window.Move(tabs[0], 99);
        Assert.Equal([tabs[1], tabs[2], tabs[0]], _window.Tabs);
        Assert.Same(tabs[1], _window.ActiveTab);
    }
}
