using Darkraise.Browser.Model;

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
