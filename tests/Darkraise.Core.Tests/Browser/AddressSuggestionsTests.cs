using Darkraise.Browser.Model;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class AddressSuggestionsTests
{
    private readonly ManualClock _clock = new();
    private readonly BrowserWindowModel _window = new();
    private readonly BrowserProfile _profile;

    public AddressSuggestionsTests()
    {
        var disk = new MemoryProfile();
        _profile = new BrowserProfile(disk, disk, disk, act => act(), _clock);
        _window.Open();
    }

    private string Of(string text) =>
        string.Join(
            " | ",
            AddressSuggestions
                .For(text, _profile, _window, _clock)
                .Select(line => $"{line.Kind} {(line.Kind == SuggestionKind.Search ? line.Title : line.Text)}")
        );

    private void Visit(string address, string title, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            _profile.History.Add(address, title);
            _profile.History.Add("https://between.test/", "");
        }
    }

    [Fact]
    public void Enter_comes_first_and_a_search_is_always_there()
    {
        Assert.Equal("", Of("  "));
        Assert.Equal("Search cats", Of("cats"));
        Assert.Equal("Address https://node.js | Search node.js", Of("node.js"));

        Suggestion search = AddressSuggestions.For("node.js", _profile, _window, _clock)[^1];
        Assert.Equal(new AddressTarget(AddressKind.Search, "https://duckduckgo.com/?q=node.js"), search.Target);
    }

    [Fact]
    public void A_page_stands_once_as_what_it_is_most()
    {
        Visit("https://www.cats.example/", "Cats");
        Visit("http://cats.example", "Cats");
        Visit("https://dogs.example/cats", "Dogs and cats");
        _profile.Bookmarks.Add("https://dogs.example/cats", "My dogs");
        BrowserTab tab = _window.Open(activate: false);
        tab.Go("https://birds.example/cats");
        _window.ActiveTab!.Go("https://shown.example/cats");

        Assert.Equal(
            "Search cats | Visit http://cats.example | Bookmark https://dogs.example/cats | Tab https://birds.example/cats",
            Of("cats")
        );
        Suggestion last = AddressSuggestions.For("cats", _profile, _window, _clock)[^1];
        Assert.Same(tab, last.Tab);
        // Not a second time below the address itself.
        Assert.Equal("Address https://cats.example | Search cats.example", Of("cats.example"));
    }

    [Fact]
    public void What_is_visited_often_and_lately_comes_first()
    {
        Visit("https://news.example/old", "Old", times: 3);
        _clock.Advance(TimeSpan.FromDays(40));
        Visit("https://news.example/new", "New");
        Visit("https://news.example/often", "Often", times: 5);
        Visit("https://other.example/", "news");
        Visit("https://other.example/2", "renews");

        Assert.Equal(
            "Search news | Visit https://news.example/often | Visit https://news.example/new | Visit https://news.example/old"
                + " | Visit https://other.example/ | Visit https://other.example/2",
            Of("news")
        );
    }

    [Fact]
    public void Eight_lines_are_enough()
    {
        for (int i = 0; i < 20; i++)
            Visit($"https://site.example/{i}", "");

        Assert.Equal(8, AddressSuggestions.For("site", _profile, _window, _clock).Count);
        IReadOnlyList<Suggestion> lines = AddressSuggestions.For("site.example", _profile, _window, _clock);
        Assert.Equal((8, SuggestionKind.Search), (lines.Count, lines[^1].Kind));
    }

    [Fact]
    public void A_page_cannot_write_a_line_of_its_own()
    {
        Visit("https://evil.example/", "Bank\r\nhttps://bank.example/ \u202Eevil");

        Suggestion line = AddressSuggestions.For("evil", _profile, _window, _clock)[1];

        Assert.Equal(("Bank https://bank.example/ evil", "https://evil.example/"), (line.Title, line.Text));
        Assert.Single(AddressSuggestions.For(new string('x', 1_000_000), _profile, _window, _clock));
    }
}
