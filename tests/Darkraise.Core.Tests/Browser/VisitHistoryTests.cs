using System.Text;
using Darkraise.Browser.Model;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class VisitHistoryTests
{
    private readonly MemoryProfile _disk = new();
    private readonly ManualClock _clock = new();
    private readonly ProfileWriter _writer;

    public VisitHistoryTests() => _writer = new ProfileWriter(_disk, _clock);

    private VisitHistory Open(TimeProvider? clock = null) => new(_disk, _writer, clock ?? _clock);

    private static string Titles(IEnumerable<Visit> visits) => string.Join(", ", visits.Select(visit => visit.Title));

    [Fact]
    public async Task Visits_are_kept_the_newest_first_and_a_reload_is_none()
    {
        VisitHistory history = Open();
        history.Add("https://a.example/", "A");
        _clock.Advance(TimeSpan.FromMinutes(1));
        history.Add("https://me:pw@a.example/", "A again\u202E\r\n");
        history.Add("http://b.example/", "B");
        history.Add("https://a.example/", "A");
        history.Add(@"C:\a.html", "File");
        history.Add("about:blank", "Blank");
        history.Add("https://a.example/" + new string('a', 2048), "Long");
        await _writer.FlushAsync();

        history = Open();
        Assert.Equal("A, B, A again", Titles(history.Items));
        Assert.Equal(("https://a.example/", _clock.GetUtcNow()), (history.Items[2].Address, history.Items[2].At));
        history.Remove(history.Items[1]);
        history.Remove(new Visit("https://a.example/", "A", default));
        Assert.Equal("A, A again", Titles(history.Items));
    }

    [Theory]
    [InlineData("https://me:pw@a.example/x@y", "https://a.example/x@y")]
    [InlineData("https:///me:pw@a.example/", "https://a.example/")]
    [InlineData("https:/\\me:pw@a.example/", "https://a.example/")]
    [InlineData("https:me:pw@a.example/", "https://a.example/")]
    [InlineData("https:/\t/me:pw@a.example/", "https://a.example/")]
    [InlineData("HTTP://a.example/?x=me@b", "HTTP://a.example/?x=me@b")]
    [InlineData("ftp://me:pw@a.example/", null)]
    public void No_address_is_kept_with_a_password(string address, string? kept) =>
        Assert.Equal(kept, KeptText.WebAddress(address));

    [Fact]
    public async Task Ninety_days_and_ten_thousand_visits_are_kept()
    {
        VisitHistory history = Open();
        history.Add("https://old.example/", "Old");
        _clock.Advance(TimeSpan.FromDays(90));
        history.Add("https://a.example/", "A");
        await _writer.FlushAsync();
        Assert.Equal("A, Old", Titles(Open().Items));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("A", Titles(Open().Items));

        var many = new List<string>();
        for (int i = 0; i < 10_005; i++)
            many.Add($$"""{"address":"https://{{i}}.example/","title":"{{i}}","at":"2027-01-14T00:00:00Z"}""");
        _disk.Files["history.json"] = Encoding.UTF8.GetBytes($"[{string.Join(',', many)},null,{{}}]");
        history = Open();
        Assert.Equal(10_000, history.Items.Count);
        history.Add("https://new.example/", "New");
        Assert.Equal((10_000, "New", "9998"), (history.Items.Count, history.Items[0].Title, history.Items[^1].Title));
    }

    [Fact]
    public async Task A_page_that_goes_on_by_itself_pushes_no_other_out()
    {
        VisitHistory history = Open();
        Visit? mine = history.Add("https://mine.example/", "Mine");
        Visit? last = history.Add("https://evil.example/", "Evil");
        history.SetTitle("https://evil.example/", "Evil, later");
        for (int i = 0; i < 200; i++)
        {
            _clock.Advance(TimeSpan.FromMilliseconds(1));
            last = history.Add($"https://evil.example/?{i}", $"{i}", last);
        }

        Assert.Equal("199, Mine", Titles(history.Items));
        await _writer.FlushAsync();
        Assert.Equal("199, Mine", Titles(Open().Items));
        // One that the user removed meanwhile is in nobody's way.
        history.Remove(mine!);
        history.Add("https://b.example/", "B", mine);
        Assert.Equal("B, 199", Titles(history.Items));
        Assert.Null(history.Add("about:blank", "Blank"));
    }

    [Fact]
    public async Task A_clock_that_goes_back_costs_no_visit()
    {
        var late = new ManualClock();
        late.Advance(TimeSpan.FromDays(4000.5));
        VisitHistory history = Open(late);
        history.Add("https://a.example/", "A");
        await _writer.FlushAsync();

        history = Open();
        history.Add("https://b.example/", "B");
        Assert.Equal("B, A", Titles(history.Items));
        Assert.Equal(["Monday, 28 September 2037", "Today"], history.SearchByDay("", 10).Select(day => day.Title));
        await _writer.FlushAsync();
        // Once the clock is right again, both are there still.
        Assert.Equal("A", Titles(Open(late).Items));
    }

    [Fact]
    public void A_script_changes_a_title_for_ten_seconds_alone()
    {
        VisitHistory history = Open();
        history.Add("https://a.example/", "A");
        history.Add("https://b.example/", "B");
        int changes = 0;
        history.Changed += (_, _) => changes++;

        history.SetTitle("https://a.example/", "A2");
        history.SetTitle("https://a.example/", "A2");
        history.SetTitle("https://c.example/", "C");
        Assert.Equal(("B, A2", 1), (Titles(history.Items), changes));
        _clock.Advance(TimeSpan.FromSeconds(11));
        history.SetTitle("https://a.example/", "(1) message");
        Assert.Equal(("B, A2", 1), (Titles(history.Items), changes));
    }

    [Theory]
    [InlineData("", "D, C, B, A")]
    [InlineData("example", "D, C, B, A")]
    [InlineData("  CATS a.EXAMPLE ", "A")]
    [InlineData("cats dogs", "")]
    [InlineData("пример", "C")]
    [InlineData("кот", "D")]
    [InlineData("münchen", "B")]
    public void Every_word_is_looked_for_in_the_title_and_the_address(string text, string titles)
    {
        VisitHistory history = Open();
        history.Add("https://a.example/cats", "A");
        history.Add("https://xn--mnchen-3ya.example/", "B");
        history.Add("https://xn--e1afmkfd.example/", "C");
        history.Add("https://d.example/%D0%9A%D0%BE%D1%82", "D");

        Assert.Equal(titles, Titles(history.Search(text, 10)));
        Assert.Equal(Math.Min(1, titles.Length), history.Search(text, 1).Count);
    }

    // Nine hours before UTC.
    private sealed class TokyoClock(TimeProvider clock) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("Tokyo", TimeSpan.FromHours(9), "Tokyo", "Tokyo");

        public override DateTimeOffset GetUtcNow() => clock.GetUtcNow();
    }

    [Fact]
    public void Visits_stand_below_the_days_of_the_user()
    {
        // 2026-10-16, 09:00 in Tokyo.
        VisitHistory history = Open(new TokyoClock(_clock));
        history.Add("https://a.example/", "A");
        _clock.Advance(TimeSpan.FromDays(2));
        history.Add("https://b.example/", "B");
        _clock.Advance(TimeSpan.FromHours(14.9));
        history.Add("https://c.example/", "C");
        _clock.Advance(TimeSpan.FromHours(0.1));
        history.Add("https://d.example/", "D");

        IReadOnlyList<VisitDay> days = history.SearchByDay("", 10);

        Assert.Equal(["Today", "Yesterday", "Friday, 16 October 2026"], days.Select(day => day.Title));
        Assert.Equal(["D", "C, B", "A"], days.Select(day => Titles(day.Visits)));
        Assert.Equal(["D", "C"], history.SearchByDay("", 2).Select(day => Titles(day.Visits)));
    }
}
