namespace Darkraise.Browser.Model;

/// <summary>Where a suggestion comes from.</summary>
public enum SuggestionKind
{
    /// <summary>The address that was typed.</summary>
    Address,

    /// <summary>A search for what was typed.</summary>
    Search,

    /// <summary>A tab that is open: choosing it shows <see cref="Suggestion.Tab"/>.</summary>
    Tab,

    /// <summary>A bookmark.</summary>
    Bookmark,

    /// <summary>A page visited.</summary>
    Visit,
}

/// <summary>One line below the address bar while the user types.</summary>
/// <param name="Kind">Where it comes from.</param>
/// <param name="Target">Where choosing it leads.</param>
/// <param name="Title">The page's title, or the words of a search, safe to show; empty for an address.</param>
/// <param name="Text">The address, safe to show; empty for a search.</param>
/// <param name="Tab">The tab of <see cref="SuggestionKind.Tab"/>, or null.</param>
public sealed record Suggestion(SuggestionKind Kind, AddressTarget Target, string Title, string Text, BrowserTab? Tab = null);

/// <summary>
/// Finds what the user may mean while an address is typed, among the bookmarks, the history and the open tabs. No server is asked.
/// </summary>
public static class AddressSuggestions
{
    /// <summary>The most lines that are given.</summary>
    public const int MaxCount = 8;

    private sealed class Page(string address)
    {
        public string Address { get; } = address;

        public string Title { get; set; } = "";

        public Bookmark? Bookmark { get; set; }

        public BrowserTab? Tab { get; set; }

        // How much and how lately the user was there.
        public double Weight { get; set; }

        public double Score { get; set; }
    }

    /// <summary>
    /// Gets the suggestions. The first is what Enter does with the text; the pages follow, the likeliest first and each once; a
    /// search for the text is the last one when the first is none.
    /// </summary>
    /// <param name="text">What is typed.</param>
    /// <param name="profile">The bookmarks, the history and the settings.</param>
    /// <param name="window">The open tabs; the one that is shown is left out.</param>
    /// <param name="clock">The time.</param>
    /// <returns>The suggestions; none when nothing is typed.</returns>
    public static IReadOnlyList<Suggestion> For(
        string text,
        BrowserProfile profile,
        BrowserWindowModel window,
        TimeProvider clock
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(clock);
        SettingsValues settings = profile.Settings.Values;
        if (AddressText.Read(text, settings) is not { Kind: not AddressKind.OtherComputer } entered)
            return [];
        var search = new Suggestion(SuggestionKind.Search, AddressText.Search(text, settings)!, DisplayText.Line(text), "");
        bool isAddress = entered.Kind != AddressKind.Search;
        var lines = new List<Suggestion>
        {
            isAddress ? new Suggestion(SuggestionKind.Address, entered, "", DisplayText.Address(entered.Address)) : search,
        };
        string known = Key(entered.Address);
        lines.AddRange(
            Pages(new SearchWords(text), profile, window, clock.GetUtcNow())
                .Where(page => page.Tab is not null || Key(page.Address) != known)
                .Take(MaxCount - (isAddress ? 2 : 1))
                .Select(Line)
        );
        if (isAddress)
            lines.Add(search);
        return lines;
    }

    private static Suggestion Line(Page page) =>
        new(
            page.Tab is not null ? SuggestionKind.Tab
                : page.Bookmark is not null ? SuggestionKind.Bookmark
                : SuggestionKind.Visit,
            new AddressTarget(LocalPath.Is(page.Address) ? AddressKind.File : AddressKind.Web, page.Address),
            page.Title,
            DisplayText.Address(page.Address),
            page.Tab
        );

    private static IOrderedEnumerable<Page> Pages(
        SearchWords words,
        BrowserProfile profile,
        BrowserWindowModel window,
        DateTimeOffset now
    )
    {
        var pages = new Dictionary<string, Page>(StringComparer.Ordinal);
        Page Of(string address, string title)
        {
            string key = Key(address);
            if (!pages.TryGetValue(key, out Page? page))
                pages[key] = page = new Page(address);
            if (page.Title.Length == 0)
                page.Title = title;
            return page;
        }
        foreach (BrowserTab tab in window.Tabs)
            if (tab != window.ActiveTab && KeptText.Address(tab.Address) is { } address && words.AreIn(tab.Title, address))
                Of(address, tab.Title).Tab ??= tab;
        foreach (Bookmark bookmark in profile.Bookmarks.Items)
            if (words.AreIn(bookmark.Title, bookmark.Address))
                Of(bookmark.Address, bookmark.Title).Bookmark = bookmark;
        foreach (Visit visit in profile.History.Items)
            if (words.AreIn(visit.Title, visit.Address))
                Of(visit.Address, visit.Title).Weight += (now - visit.At).TotalDays switch
                {
                    < 4 => 10,
                    < 14 => 7,
                    < 31 => 5,
                    _ => 3,
                };
        foreach (Page page in pages.Values)
            page.Score =
                (words.All.Count > 0 ? Fit(page, words.All[0]) : 0)
                // A page of every day comes before one that fits a little better, but not before one whose name is typed.
                + Math.Min(page.Weight, 100)
                + (page.Bookmark is null ? 0 : 40)
                + (page.Tab is null ? 0 : 30);
        return pages.Values.OrderByDescending(page => page.Score).ThenBy(page => page.Address.Length);
    }

    private static double Fit(Page page, string word)
    {
        string place = Place(page.Address);
        if (place.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            return 200;
        if (page.Address.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            return 200;
        return HasWord(page.Title, word) || HasWord(place, word) ? 60 : 0;
    }

    private static bool HasWord(string text, string start)
    {
        for (int at = 0; (at = text.IndexOf(start, at, StringComparison.OrdinalIgnoreCase)) >= 0; at++)
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1]))
                return true;
        return false;
    }

    // What the user types of an address: neither the scheme nor "www.".
    private static string Place(string address)
    {
        int scheme = address.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0)
            return address;
        string place = address[(scheme + 3)..];
        return place.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? place[4..] : place;
    }

    // What makes two addresses the same line: http and https, "www." and the last slash do not matter to the user.
    private static string Key(string address)
    {
        if (LocalPath.Is(address))
            return address.ToUpperInvariant();
        string place = Place(address);
        return place.EndsWith('/') ? place[..^1] : place;
    }
}
