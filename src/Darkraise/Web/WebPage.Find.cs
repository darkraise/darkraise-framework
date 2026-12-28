using Darkraise.Layout;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>What a search in the page found.</summary>
/// <param name="Count">How many matches there are, at most 10,000.</param>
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
            return _find is { } find ? new WebFindResult(find.Count, find.Current + 1, find.IsComplete) : new(0, 0, true);
        }
    }

    /// <summary>
    /// Finds a text in what the page shows, highlights every match from the next <see cref="Update"/> on and scrolls to the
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
        _find = new TextFind(text, matchCase);
        _paintDirty = true;
        if (LayOutToFind() is not { } layout)
            return Found;
        _find.StartFrom(before);
        SearchAgain(_find, layout);
        if (before is not { Current: >= 0 })
            _find.Choose(FirstInView(_find));
        ShowMatch(_find, layout);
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
        if (_find is not { } find || LayOutToFind() is not { } layout)
            return Found;
        SearchAgain(find, layout);
        if (find.Count == 0)
            return Found;
        find.Choose((find.Current + (backwards ? find.Count - 1 : 1)) % find.Count);
        _paintDirty = true;
        ShowMatch(find, layout);
        return Found;
    }

    /// <summary>Ends the search and takes its highlights away with the next <see cref="Update"/>.</summary>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public void StopFinding()
    {
        CheckAccess();
        _paintDirty |= _find is not null;
        _find = null;
    }

    private DocumentLayout? LayOutToFind()
    {
        if (IsBusy || _current is not { } page)
            return null;
        LayOut(page);
        return _layout;
    }

    private void SearchAgain(TextFind find, DocumentLayout layout)
    {
        if (find.IsOf(layout))
            return;
        TimeSpan until = _host.Now + _options.Limits.LayoutTimeout;
        find.Search(layout, () => _host.Now > until);
    }

    private static int FirstInView(TextFind find)
    {
        for (int i = 0; i < find.Count; i++)
            if (find.LineOf(i) is { Bottom: > 0 })
                return i;
        return find.Count > 0 ? 0 : -1;
    }

    private void ShowMatch(TextFind find, DocumentLayout layout)
    {
        if (find.Current is >= 0 and var at)
            ScrollIntoView(layout, find.HolderOf(at), () => find.BoxOf(at), "shown", "nearest", 0, ScrollBehavior.Instant);
    }
}
