using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// history (HTML §7.4): the entries of this document alone, each with a script's state, its query and fragment and where the
// page was scrolled to. Leaving the document is the host's, so going past either end does nothing.
internal sealed partial class DomBindings
{
    // As Chrome keeps, and as often as it lets a page's scripts change the address.
    private const int MaxEntries = 50;
    private const int MaxMoves = 200;
    private static readonly TimeSpan MovesTime = TimeSpan.FromSeconds(10);

    private readonly List<HistoryEntry> _entries = [];
    private int _entry;
    private int _moves;
    private TimeSpan _movesFrom;
    private JsObject _history = null!;

    // The fragment a script moves to takes the place of the entry shown.
    private bool _isReplacing;

    private sealed class HistoryEntry
    {
        public JsValue State { get; set; } = JsValue.Null;

        // The page's address without its query and fragment, and the query with its mark.
        public required string Location { get; set; }

        public string Search { get; set; } = "";

        public string Hash { get; set; } = "";

        public (float X, float Y) Scroll { get; set; }

        public bool RestoresScroll { get; set; } = true;
    }

    private void AddHistory(JsObject global)
    {
        PageIdentity page = Page.Identity;
        _entries.Add(
            new HistoryEntry
            {
                Location = page.Location,
                Search = page.Search,
                Hash = Hash,
            }
        );
        var p = new JsObject(Realm.ObjectPrototype);
        Interface("History", p, null, null);
        _history = new JsObject(p);
        Getter(p, "length", static (realm, self, _) => HistoryThis(realm, self)._entries.Count);
        Getter(
            p,
            "scrollRestoration",
            static (realm, self, _) => HistoryThis(realm, self).Current.RestoresScroll ? "auto" : "manual",
            static (realm, self, arguments) =>
            {
                HistoryEntry entry = HistoryThis(realm, self).Current;
                string mode = Text(realm, Argument(arguments, 0));
                if (mode is "auto" or "manual")
                    entry.RestoresScroll = mode == "auto";
                return JsValue.Undefined;
            }
        );
        Getter(p, "state", static (realm, self, _) => HistoryThis(realm, self).Current.State);
        Method(p, "back", 0, static (realm, self, _) => HistoryThis(realm, self).Go(-1));
        Method(p, "forward", 0, static (realm, self, _) => HistoryThis(realm, self).Go(1));
        Method(
            p,
            "go",
            0,
            static (realm, self, arguments) =>
                HistoryThis(realm, self).Go(Operations.ToInt32(Operations.ToNumber(realm, Argument(arguments, 0))))
        );
        Method(
            p,
            "pushState",
            2,
            static (realm, self, arguments) => HistoryThis(realm, self).SetState("pushState", arguments, isNew: true)
        );
        Method(
            p,
            "replaceState",
            2,
            static (realm, self, arguments) => HistoryThis(realm, self).SetState("replaceState", arguments, isNew: false)
        );
        Getter(global, "history", static (realm, _, _) => Of(realm)._history.AsValue());
    }

    private static DomBindings HistoryThis(Realm realm, JsValue self) =>
        Of(realm) is var dom && ReferenceEquals(self.ObjectOrNull, dom._history)
            ? dom
            : throw JsException.Type("Illegal invocation");

    private HistoryEntry Current => _entries[_entry];

    private JsValue SetState(string method, ReadOnlySpan<JsValue> arguments, bool isNew)
    {
        RequireArguments(arguments, 2, method, "History");
        JsValue state = Realm.StructuredClone(arguments[0], $"Failed to execute '{method}' on 'History': ");
        Text(Realm, arguments[1]);
        PageIdentity page = Page.Identity;
        (string location, string search, string hash) = (page.Location, page.Search, Hash);
        if (Argument(arguments, 2) is { IsNullish: false } given)
        {
            string text = Text(Realm, given);
            WebAddress? to = ReadAddress(text);
            if (to is null || !IsOwn(to))
                throw Error(
                    "SecurityError",
                    method,
                    "History",
                    $"A history state object with URL '{RuntimeIssues.Cut(to?.ToString() ?? text)}' cannot be created in a document with origin '{page.Origin}' and URL '{Href()}'."
                );
            if (page.IsWeb)
                location = (to with { Fragment = null }).WithQuery(null).ToString();
            search = to.Query is { } query ? "?" + query : "";
            hash = to.Fragment is { } fragment ? "#" + fragment : "";
        }
        if ((isNew || location != page.Location || search != page.Search || hash != Hash) && !MayMove())
            return JsValue.Undefined;
        if (isNew)
            Push();
        page.MoveTo(location, search);
        Hash = hash;
        (Current.State, Current.Location, Current.Search, Current.Hash) = (state, location, search, hash);
        return JsValue.Undefined;
    }

    // Whether an address is this document's still: on the web any of its origin, that of a file but for its query and
    // fragment, any other but for its fragment.
    private bool IsOwn(WebAddress to)
    {
        WebAddress own = Page.Identity.Own;
        if (Page.Identity.IsWeb)
            return (to.Origin, to.Username, to.Password) == (own.Origin, own.Username, own.Password);
        bool isFile = own.Scheme == "file";
        return Compared(to) == Compared(own);

        WebAddress Compared(WebAddress address) => (isFile ? address.WithQuery(null) : address) with { Fragment = null };
    }

    // A script's change of the address, unless there were too many of them lately.
    private bool MayMove()
    {
        TimeSpan now = Page.Now;
        if (_moves == 0 || now - _movesFrom >= MovesTime)
            (_moves, _movesFrom) = (0, now);
        if (_moves >= MaxMoves)
            return false;
        _moves++;
        return true;
    }

    // A new entry after the one shown takes the place of those there were.
    private void Push()
    {
        Heap.Allocate(Heap.ObjectBytes);
        Current.Scroll = Page.Scroll;
        _entries.RemoveRange(_entry + 1, _entries.Count - _entry - 1);
        _entries.Add(new HistoryEntry { Location = Current.Location, RestoresScroll = Current.RestoresScroll });
        if (_entries.Count > MaxEntries)
            _entries.RemoveAt(0);
        _entry = _entries.Count - 1;
    }

    private JsValue Go(int by)
    {
        if (by == 0)
        {
            Page.Navigate("", NavigationMode.Reload);
            return JsValue.Undefined;
        }
        Heap.Allocate(Heap.ObjectBytes);
        DomEvent told = Make(EventInterface.PopState, "popstate", bubbles: false, cancelable: false);
        _events.Enqueue(
            new QueuedEvent(
                null,
                told,
                () =>
                {
                    Traverse(by, told);
                    return false;
                }
            )
        );
        return JsValue.Undefined;
    }

    // Its events come one right after the other, and the page scrolls once its script has shown what the entry stands for.
    private void Traverse(int by, DomEvent told)
    {
        long to = (long)_entry + by;
        if (to < 0 || to >= _entries.Count)
            return;
        string old = Href();
        string oldHash = Hash;
        Current.Scroll = Page.Scroll;
        _entry = (int)to;
        HistoryEntry entry = Current;
        Page.Identity.MoveTo(entry.Location, entry.Search);
        Hash = entry.Hash;
        // A script may have given the entry left a fragment that was never shown.
        Page.SetFragment(Hash.Length == 0 ? "" : Hash[1..]);
        told.Set("state", entry.State);
        Dispatch(told, null);
        if (!IsRunnable)
            return;
        if (entry.RestoresScroll && ReferenceEquals(entry, Current))
            Page.ScrollTo(null, entry.Scroll.X, entry.Scroll.Y, ScrollBehavior.Instant);
        if (Hash != oldHash && ReferenceEquals(entry, Current) && IsRunnable)
            Fire(
                null,
                EventInterface.HashChange,
                "hashchange",
                bubbles: false,
                cancelable: false,
                ("oldURL", old),
                ("newURL", Href())
            );
    }

    // What a script sets location to. Until the page has loaded that adds no entry, unless the user did something.
    private void MoveLocation(string address, bool isReplacing = false)
    {
        _isReplacing = isReplacing || !_hasLoaded && !Page.HasActivation;
        try
        {
            Page.Navigate(address, _isReplacing ? NavigationMode.Replace : NavigationMode.Push);
        }
        finally
        {
            _isReplacing = false;
        }
    }

    // The page moves to a fragment of its address, with its '#', which makes an entry unless it is there already; false when
    // scripts moved it too often. The page tells of it with Moved once it has scrolled.
    public bool MoveTo(string hash)
    {
        if (hash == Hash)
            return true;
        if (Realm.Interpreter.IsRunning && !MayMove())
            return false;
        string old = Href();
        bool isReplacing = _isReplacing;
        // Not for what the events of this move lead to.
        _isReplacing = false;
        if (isReplacing)
            Current.State = JsValue.Null;
        else
            Push();
        Current.Hash = Hash = hash;
        Queue(null, EventInterface.HashChange, "hashchange", bubbles: false, ("oldURL", old), ("newURL", Href()));
        return true;
    }

    // Without a state even where the entry was shown already and keeps its own, as in Chrome.
    public void Moved() => Fire(null, EventInterface.PopState, "popstate", bubbles: false, cancelable: false);

    private void TraceHistory(HeapTracer tracer)
    {
        tracer.Visit(_history);
        foreach (HistoryEntry entry in _entries)
        {
            tracer.Add(Heap.ObjectBytes);
            tracer.Visit(entry.State);
            tracer.VisitReference(entry.Location);
            tracer.VisitReference(entry.Search);
            tracer.VisitReference(entry.Hash);
        }
    }
}
