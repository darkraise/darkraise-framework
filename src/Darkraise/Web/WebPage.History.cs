using Darkraise.Scripting.Runtime;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

// The history (HTML §7.4): documents and the entries their scripts and fragments add, in one list for the life of the page.
public sealed partial class WebPage
{
    private readonly PageHistory _history;
    private bool _historyChanged;

    // Where a page that comes back was scrolled to, until it is long enough or read to its end, and where that has brought
    // it so far: another place is the user's or a script's doing.
    private (float X, float Y, float AtX, float AtY)? _restoring;

    /// <summary>
    /// Raised when <see cref="History"/> or <see cref="HistoryIndex"/> changed, once no script is running: a page was loaded
    /// or could not be, or its script or a fragment moved it.
    /// </summary>
    public event EventHandler? HistoryChanged;

    /// <summary>
    /// Gets the pages gone through, oldest first and 50 at most, each with an entry for every place its scripts and
    /// fragments made. A page that could not be loaded has one too.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public IReadOnlyList<WebHistoryEntry> History
    {
        get
        {
            CheckAccess();
            return
            [
                .. _history.Entries.Select(entry => new WebHistoryEntry(
                    entry.Address,
                    ReferenceEquals(entry, _current?.Entry) ? Title : entry.Title
                )
                {
                    CanLoad = !entry.IsSpent,
                }),
            ];
        }
    }

    /// <summary>Gets the place in <see cref="History"/> of the page shown or, after a load that failed, of that; -1 before the first.</summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public int HistoryIndex
    {
        get
        {
            CheckAccess();
            return _history.Index;
        }
    }

    /// <summary>
    /// Gets what a Back button gives <see cref="GoAsync"/>: -1 for the entry before the one shown, or further back past
    /// entries that a page left by itself before the user did anything on it, so that no page can hold the user; 0 when there
    /// is none.
    /// </summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public int BackOffset
    {
        get
        {
            CheckAccess();
            return _history.Offset(-1);
        }
    }

    /// <summary>Gets what a Forward button gives <see cref="GoAsync"/>, as <see cref="BackOffset"/> does; 0 for none.</summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public int ForwardOffset
    {
        get
        {
            CheckAccess();
            return _history.Offset(1);
        }
    }

    /// <summary>Gets whether a Back button leads anywhere (<see cref="BackOffset"/>).</summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public bool CanGoBack => BackOffset != 0;

    /// <summary>Gets whether a Forward button leads anywhere (<see cref="ForwardOffset"/>).</summary>
    /// <exception cref="InvalidOperationException">Read off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public bool CanGoForward => ForwardOffset != 0;

    /// <summary>
    /// Goes through the history. An entry of the document shown is a place in it: its scripts hear of it, no load is needed,
    /// and the page is there after the next <see cref="Update"/>. For any other entry its page is loaded, from the network's
    /// kept answer if there is one, and gets back its state and scroll position. A page that a form was sent for is asked
    /// for again only when the host agrees (<see cref="IWebHost.ConfirmResend"/>); otherwise the task is cancelled and the
    /// page shown stays. An entry that is not kept any more is refused
    /// (<see cref="CanGo"/>), and the page shown stays then too.
    /// </summary>
    /// <param name="by">Entries forward or, when negative, back; 0 loads the page shown again and keeps its entry.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>The load, as <see cref="LoadAsync(WebNavigation, CancellationToken)"/> gives it; null when there is no such entry or it needs no load.</returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public Task<WebLoadResult>? GoAsync(int by, CancellationToken cancellationToken = default)
    {
        CheckAccess();
        if (_history.At(by) is not { } entry)
            return null;
        if (by == 0)
            return LoadAsync(NavigationTo(entry, NetworkCacheMode.Revalidate, isUsers: true), cancellationToken);
        if (_current is not { } page || !ReferenceEquals(entry.Document, page.Entry.Document))
            return LoadAsync(NavigationTo(entry, NetworkCacheMode.PreferKept, isUsers: true), cancellationToken);
        CancelLoading();
        // The page shown stands behind one that could not be loaded.
        if (ReferenceEquals(entry, page.Entry))
        {
            _history.MoveTo(entry);
            HistoryMoved();
        }
        else if (page.Scripting?.Dom is { IsRunnable: true } dom && _layoutStopped is null)
            dom.Go(by);
        else
        {
            ShowEntry(page, entry);
            RestoreScroll(entry);
        }
        TellHistory();
        return null;
    }

    /// <summary>
    /// Gets whether there is an entry that <see cref="GoAsync"/> leads to: one of the document shown, or one that can be loaded
    /// (<see cref="WebHistoryEntry.CanLoad"/>).
    /// </summary>
    /// <param name="by">Entries forward or, when negative, back; 0 is the entry of <see cref="HistoryIndex"/>.</param>
    /// <returns>Whether there is one.</returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public bool CanGo(int by)
    {
        CheckAccess();
        return _history.At(by) is { } entry
            && (!entry.IsSpent || by != 0 && _current is { } page && ReferenceEquals(entry.Document, page.Entry.Document));
    }

    /// <summary>
    /// Gets what loads an entry of the history in another page that takes the place of this one, as <see cref="GoAsync"/>
    /// loads it here: in the name of the page that led to it, with what a form sent, and with the state, the fields and the
    /// scroll position that it was left with. The other page then has an entry of its own for it. Of a page that a form was
    /// sent for, the host is asked here whether it may be sent again (<see cref="IWebHost.ConfirmResend"/>), and by no load.
    /// </summary>
    /// <param name="by">Entries forward or, when negative, back; 0 is the entry of <see cref="HistoryIndex"/>.</param>
    /// <returns>What to give <see cref="LoadAsync(WebNavigation, CancellationToken)"/>; null when there is no such entry, what it was made with is not kept any more (<see cref="WebHistoryEntry.CanLoad"/>), of which the host is not asked, or the host does not agree.</returns>
    /// <exception cref="InvalidOperationException">Called off the owner thread.</exception>
    /// <exception cref="ObjectDisposedException">The page was disposed.</exception>
    public WebNavigation? NavigationTo(int by)
    {
        CheckAccess();
        if (_history.At(by) is not { IsSpent: false } entry || entry.Posted is not null && !MayResend(entry.Address, act: null))
            return null;
        if (_current is { } page && ReferenceEquals(page.Entry.Document, entry.Document))
        {
            LeaveEntry(page);
            KeepFields(page);
        }
        NetworkCacheMode mode = by == 0 ? NetworkCacheMode.Revalidate : NetworkCacheMode.PreferKept;
        return NavigationTo(entry, mode, isUsers: true) with { Entry = null, EntryElsewhere = entry.Copy() };
    }

    // The entry that a load goes to; null for one that makes its own, as after its entry is gone from the history.
    private HistoryEntry? EntryOf(WebNavigation navigation) =>
        navigation.Entry is { } entry && _history.Contains(entry) ? entry : navigation.EntryElsewhere?.Copy();

    // What loads an entry again. A host that gives it back to the page moves in the history with it.
    private static WebNavigation NavigationTo(HistoryEntry entry, NetworkCacheMode mode, bool isUsers) =>
        new()
        {
            Address = entry.Address,
            Method = entry.Posted is null ? "GET" : "POST",
            Body = entry.Posted?.Body,
            ContentType = entry.Posted?.ContentType,
            FormGate = entry.Posted is null ? null : entry.Document.FormGate,
            Initiator = entry.Document.Initiator,
            Referrer = entry.Document.Referrer,
            CacheMode = mode,
            Entry = entry,
            IsUsers = isUsers,
        };

    private void HistoryMoved() => _historyChanged = true;

    private void TellHistory()
    {
        if (!_historyChanged || IsBusy || _inputs > 0)
            return;
        _historyChanged = false;
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    // The entry a load ends in: that of the history it was begun for, or a new one that takes the place of the one shown or
    // stands after it. The page left is the one shown before.
    private void Enter(Load load, Load? left)
    {
        HistoryEntry entry = load.Entry;
        if (load is { IsAskedByPage: true, GoesTo: false, ReplacesEntry: false } && left is { WasActivated: false })
            _history.SetSkipped(left.Entry.Document, true);
        if (!(load.GoesTo && _history.MoveTo(entry)))
        {
            if (load.ReplacesEntry)
                _history.Replace(entry);
            else
                _history.Push(entry);
        }
        HistoryMoved();
    }

    // The address of an entry leads to another origin since: that one gets neither the state nor the fields that were left
    // there, and is no place of the document that the entries beside it have.
    private void GiveOwnEntry(Load load)
    {
        HistoryEntry left = load.Entry;
        load.Entry = new HistoryEntry(
            new HistoryDocument
            {
                FilePath = load.Identity.FilePath,
                Initiator = left.Document.Initiator,
                Referrer = left.Document.Referrer,
                Allows = left.Document.Allows,
                FormGate = left.Document.FormGate,
            }
        )
        {
            Posted = left.Posted,
        };
        _history.Replace(left, load.Entry);
    }

    private void LeaveEntry(Load page)
    {
        page.Entry.Scroll = (_scrollX, _scrollY);
        page.Entry.Title = Title;
    }

    // An entry of the page shown for another place in it, which takes the place of those after it. While a page that could
    // not be loaded stands before this one, it stays the one entry it has.
    private bool PushEntry(Load page)
    {
        HistoryEntry shown = page.Entry;
        if (!ReferenceEquals(shown, _history.Current))
            return false;
        LeaveEntry(page);
        if (!page.WasActivated)
            _history.SetSkipped(shown.Document, true);
        page.Entry = new HistoryEntry(shown.Document)
        {
            Location = shown.Location,
            Search = shown.Search,
            Hash = shown.Hash,
            RestoresScroll = shown.RestoresScroll,
            Posted = shown.Posted,
        };
        _history.Push(page.Entry);
        HistoryMoved();
        return true;
    }

    // Another entry of the document shown.
    private void ShowEntry(Load page, HistoryEntry entry)
    {
        LeaveEntry(page);
        if (!_history.MoveTo(entry))
            return;
        page.Entry = entry;
        _restoring = null;
        page.Identity.MoveTo(entry.Location, entry.Search);
        page.Identity.Hash = entry.Hash;
        // A script may have given the entry left a fragment that was never shown.
        SetTarget(page);
        HistoryMoved();
    }

    // What the fragment names is the :target, and the page stays where it is.
    private static void SetTarget(Load page) =>
        page.Styles.SetTarget(
            page.Identity.Hash is { Length: > 1 } hash ? FragmentTarget(page, Uri.UnescapeDataString(hash[1..])) : null
        );

    private void RestoreScroll(HistoryEntry entry)
    {
        _scrollTarget = null;
        if (entry.RestoresScroll)
            _restoring = (entry.Scroll.X, entry.Scroll.Y, _scrollX, _scrollY);
        _paintDirty = true;
    }

    // As Chrome does, once the page is laid out and again while it grows, until something else scrolls it.
    private void ContinueRestoring(Load page)
    {
        if (_restoring is not { } to || _layout is not { } layout)
            return;
        if ((to.AtX, to.AtY) != (_scrollX, _scrollY))
        {
            _restoring = null;
            return;
        }
        ScrollBox(layout, null, to.X, to.Y, ScrollBehavior.Instant);
        bool isThere = Math.Abs(_scrollX - to.X) < 1 && Math.Abs(_scrollY - to.Y) < 1;
        bool isRead =
            page.HasEnded
            && page.Scripting is not { Dom.HasLoaded: false }
            && !page.Images.IsReadingRequested
            && !page.IsReadingSheets;
        _restoring = isThere || isRead ? null : to with { AtX = _scrollX, AtY = _scrollY };
    }

    // The page's side of its scripts' history.
    private sealed partial class PageScripting
    {
        public HistoryEntry Entry => _load.Entry;

        // A page without a network does not leave its document, so that its history is that document's.
        public int HistoryLength =>
            _page.HasNetwork ? _page._history.Entries.Count : _page._history.CountOf(_load.Entry.Document);

        public bool PushEntry()
        {
            Heap.Allocate(Heap.ObjectBytes);
            return _page.PushEntry(_load);
        }

        public void EntryChanged()
        {
            _page.HistoryMoved();
            _page._history.Trim();
        }

        public HistoryEntry? EntryAt(int by) =>
            _page._history.At(by) is { } entry && (_page.HasNetwork || IsOwn(entry)) ? entry : null;

        public bool IsOwn(HistoryEntry entry) => ReferenceEquals(entry.Document, _load.Entry.Document);

        public void ShowEntry(HistoryEntry entry) => _page.ShowEntry(_load, entry);

        public void RestoreScroll(HistoryEntry entry)
        {
            if (!IsShown)
                return;
            Layout();
            _page.RestoreScroll(entry);
            _page.ContinueRestoring(_load);
        }

        public IEnumerable<HistoryEntry> Entries => _page._history.Entries.Where(IsOwn);

        // Its page is asked for once the script has ended.
        public void Go(HistoryEntry entry)
        {
            if (!IsShown)
                return;
            if (WayTo(_load, entry) is { } to)
                _page.LeaveLater(_load, to);
        }
    }
}
