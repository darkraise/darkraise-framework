using Darkraise.Layout;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>What a search in the page found.</summary>
/// <param name="Count">How many matches there are, at most 10,000 in the page and in each frame.</param>
/// <param name="Current">The match the user is at, from 1; 0 when there is none.</param>
/// <param name="IsComplete">False when the page has more matches than were counted, or more text than was searched in time.</param>
public readonly record struct WebFindResult(int Count, int Current, bool IsComplete);

// Find in page: the text is looked for in each new layout again, before it is painted.
public sealed partial class WebPage
{
    private TextFind? _find;

    /// <summary>
    /// Gets what the last <see cref="Find"/> found, as of the last layout: an <see cref="Update"/> after a script changed the
    /// page can change it. Nothing found when no search is going on.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public WebFindResult Found
    {
        get
        {
            CheckAccess();
            int count = 0;
            int current = 0;
            bool isComplete = true;
            foreach (FindPlace place in PlacesToFind())
            {
                if (place.Find is not { } find)
                    continue;
                if (find is { HasTurn: true, Current: >= 0 })
                    current = count + find.Current + 1;
                count += find.Count;
                isComplete &= find.IsComplete;
            }
            return new WebFindResult(count, current, isComplete);
        }
    }

    /// <summary>
    /// Finds a text in what the page and its frames show, highlights every match from the next <see cref="Update"/> on and scrolls to the
    /// one that follows: the one the search before was at when it still matches, else the first in or below the view. The text
    /// can go over inline elements and line ends, not from one block into the next. The search lasts until
    /// <see cref="StopFinding"/>, also when another page is loaded.
    /// </summary>
    /// <param name="text">The text, of which the first 256 characters count; an empty one ends the search.</param>
    /// <param name="matchCase">Whether capital and small letters differ.</param>
    /// <returns>What was found; nothing yet while a script runs.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public WebFindResult Find(string text, bool matchCase = false)
    {
        CheckAccess();
        ArgumentNullException.ThrowIfNull(text);
        text = text[..TextSelection.CharacterStart(text, Math.Min(text.Length, TextFind.MaxText))].Replace('\u00A0', ' ');
        if (text.Length == 0)
        {
            StopFinding();
            return Found;
        }
        TextFind? before = _find;
        _find = new TextFind(text, matchCase) { HasTurn = before?.HasTurn ?? true };
        _paintDirty = true;
        if (LayOutToFind() is not { } layout)
            return Found;
        _find.StartFrom(before);
        TimeSpan until = _host.Now + _options.Limits.LayoutTimeout;
        SearchAgain(_find, layout, until);
        List<FindPlace> places = PlacesToFind();
        foreach (FindPlace place in places.Skip(1))
        {
            place.Page.TakeFind(place.Around!.Page._find);
            place.Page.SearchToFind(until);
        }
        FindPlace? at = places.Find(place => place.Find is { HasTurn: true, Count: > 0, KeptItsPlace: true });
        GoTo(places, at ?? places.Find(place => place.Find is { Count: > 0 }) ?? places[0], at is null ? FirstInView : null);
        return Found;
    }

    /// <summary>Goes to the next or the previous match, round the ends of the page, and scrolls to it.</summary>
    /// <param name="backwards">Whether to go to the one before.</param>
    /// <returns>What is found now.</returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public WebFindResult FindNext(bool backwards = false)
    {
        CheckAccess();
        if (_find is null || LayOutToFind() is null)
            return Found;
        TimeSpan until = _host.Now + _options.Limits.LayoutTimeout;
        List<FindPlace> places = PlacesToFind();
        foreach (FindPlace place in places)
            place.Page.SearchToFind(until);
        int count = places.Sum(place => place.Find?.Count ?? 0);
        if (count == 0)
            return Found;
        int turn = Math.Max(places.FindIndex(place => place.Find is { HasTurn: true }), 0);
        int next = (places[turn].Find?.Current ?? -1) + (backwards ? -1 : 1);
        // Past an end of one page comes the next one that has a match.
        while (next < 0 || next >= (places[turn].Find?.Count ?? 0))
        {
            turn = (turn + (backwards ? places.Count - 1 : 1)) % places.Count;
            next = backwards ? (places[turn].Find?.Count ?? 0) - 1 : 0;
        }
        GoTo(places, places[turn], _ => next);
        return Found;
    }

    /// <summary>Ends the search and takes its highlights away with the next <see cref="Update"/>.</summary>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public void StopFinding()
    {
        CheckAccess();
        foreach (FindPlace place in PlacesToFind())
            place.Page.TakeFind(null);
    }

    private DocumentLayout? LayOutToFind()
    {
        if (IsBusy || _current is not { } page)
            return null;
        LayOut(page);
        return _layout;
    }

    private void SearchAgain(TextFind find, DocumentLayout layout, TimeSpan until)
    {
        if (!find.IsOf(layout))
            find.Search(layout, () => _host.Now > until);
    }

    private static int FirstInView(TextFind find)
    {
        for (int i = 0; i < find.Count; i++)
            if (find.LineOf(i) is { Bottom: > 0 })
                return i;
        return find.Count > 0 ? 0 : -1;
    }

    // A page in which a text is looked for, and the frame of the page around it that shows it.
    private sealed record FindPlace(WebPage Page, PageFrame? Frame, FindPlace? Around)
    {
        public TextFind? Find => Page._find;
    }

    // The page and those in its frames that have a box, each before its own frames, as Chrome goes through them.
    private List<FindPlace> PlacesToFind()
    {
        var places = new List<FindPlace>();
        Add(new FindPlace(this, null, null));
        return places;

        void Add(FindPlace place)
        {
            places.Add(place);
            foreach (PageFrame frame in place.Page._current?.Frames ?? [])
                if (frame is { IsGone: false, View.Box: { Width: > 0, Height: > 0 } })
                    Add(new FindPlace(frame.Shown, frame, place));
        }
    }

    // A frame's page looks for what the page around it does.
    private void TakeFind(TextFind? around)
    {
        if (around?.Text == _find?.Text && around?.MatchCase == _find?.MatchCase)
            return;
        TextFind? before = _find;
        _find = around is null ? null : new TextFind(around.Text, around.MatchCase) { HasTurn = before?.HasTurn ?? false };
        _find?.StartFrom(before);
        _paintDirty = true;
    }

    private void SearchToFind(TimeSpan until)
    {
        if (_find is { } find && LayOutToFind() is { } layout)
            SearchAgain(find, layout, until);
    }

    // Goes to a match of one of the pages, by default the one its search kept, and shows it in all pages around it.
    private static void GoTo(List<FindPlace> places, FindPlace to, Func<TextFind, int>? choose)
    {
        foreach (FindPlace place in places)
        {
            if (place.Find is not { } find)
                continue;
            find.HasTurn = place == to;
            place.Page._paintDirty = true;
        }
        if (to is not { Find: { } chosen, Page._layout: { } shown })
            return;
        if (choose is not null)
            chosen.Choose(choose(chosen));
        if (chosen.Current is not (>= 0 and var at))
            return;
        Show(to.Page, shown, chosen.HolderOf(at), () => chosen.BoxOf(at));
        Func<LayoutRect?> inner = () => chosen.BoxOf(at);
        for (FindPlace? place = to; place is { Frame: { } frame, Around: { } around }; place = around)
        {
            if (around.Page._layout is not { } layout)
                return;
            Func<LayoutRect?> own = inner;
            inner = () => InFrame(layout, frame.Element, own());
            Show(around.Page, layout, frame.Element.ParentElement, inner);
        }

        static void Show(WebPage page, DocumentLayout layout, HtmlElement? holder, Func<LayoutRect?> box) =>
            page.ScrollIntoView(layout, holder, box, "shown", "nearest", default, ScrollBehavior.Instant);
    }

    // A place in a frame, in the view of the page around it; of one that a transform turns or scales the frame's own.
    private static LayoutRect? InFrame(DocumentLayout layout, HtmlElement element, LayoutRect? inner)
    {
        if (layout.BorderBox(element) is not { } border || layout.BoxOf(element) is not { } box || inner is not { } rect)
            return null;
        return border.Width == box.Width && border.Height == box.Height
            ? rect.Offset(border.X + box.ContentLeft, border.Y + box.ContentTop)
            : border;
    }
}
