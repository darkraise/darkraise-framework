using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// history (HTML §7.4): the page keeps the entries, which outlive this document; here are what its scripts see of them, how
// they add to them, and the events of a move from one of the document's entries to another.
internal sealed partial class DomBindings
{
    // As often as Chrome lets a page's scripts change the address.
    private const int MaxMoves = 200;
    private static readonly TimeSpan MovesTime = TimeSpan.FromSeconds(10);

    private int _moves;
    private TimeSpan _movesFrom;
    private JsObject _history = null!;

    // This engine's copy of the state of the entry shown, once a script asked for it.
    private JsValue? _state;

    private void AddHistory(JsObject global)
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface("History", p, null, null);
        _history = new JsObject(p);
        Getter(p, "length", static (realm, self, _) => HistoryThis(realm, self).Page.HistoryLength);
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
        Getter(p, "state", static (realm, self, _) => HistoryThis(realm, self).State);
        Method(p, "back", 0, static (realm, self, _) => HistoryThis(realm, self).GoOrReload(-1));
        Method(p, "forward", 0, static (realm, self, _) => HistoryThis(realm, self).GoOrReload(1));
        Method(
            p,
            "go",
            0,
            static (realm, self, arguments) =>
                HistoryThis(realm, self).GoOrReload(Operations.ToInt32(Operations.ToNumber(realm, Argument(arguments, 0))))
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

    private HistoryEntry Current => Page.Entry;

    private JsValue State => _state ??= Current.State is { } state ? Realm.FromData(state) : JsValue.Null;

    private JsValue SetState(string method, ReadOnlySpan<JsValue> arguments, bool isNew)
    {
        RequireArguments(arguments, 2, method, "History");
        ClonedData state = Realm.ToData(arguments[0], $"Failed to execute '{method}' on 'History': ");
        Text(Realm, arguments[1]);
        PageIdentity page = Page.Identity;
        (string location, string search, string hash) = (page.Location, page.Search, Hash);
        if (Argument(arguments, 2) is { IsNullish: false } given)
        {
            string text = Text(Realm, given);
            WebAddress? to = ReadAddress(text);
            if (to is null || !IsOwn(to) || to.ToString().Length > FormSubmission.MaxAddressLength)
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
        bool isMoved = location != page.Location || search != page.Search;
        if (isNew)
            Page.PushEntry();
        page.MoveTo(location, search);
        Hash = hash;
        HistoryEntry entry = Current;
        (entry.State, entry.Location, entry.Search, entry.Hash) = (state.IsNull ? null : state, location, search, hash);
        // The new address is not the one that the form was sent to.
        if (isMoved)
            entry.Posted = null;
        _state = null;
        Page.EntryChanged();
        return JsValue.Undefined;
    }

    // Whether an address is this document's still: of a web server any of its origin, that of a file but for its query and
    // fragment, any other but for its fragment (HTML §7.4.2).
    private bool IsOwn(WebAddress to)
    {
        WebAddress own = Page.Identity.Own;
        // blob: and the address in it are of one origin, and all that have none say "null".
        if (own.Scheme is "http" or "https")
            return (to.Scheme, to.Origin, to.Username, to.Password) == (own.Scheme, own.Origin, own.Username, own.Password);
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

    private JsValue GoOrReload(int by)
    {
        if (by == 0)
            Page.Navigate("", NavigationMode.Reload);
        else
            Go(by);
        return JsValue.Undefined;
    }

    /// <summary>Goes through the history in a task of its own; past either end that does nothing.</summary>
    public void Go(int by)
    {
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
    }

    // Its events come one right after the other, and the page scrolls once its script has shown what the entry stands for.
    // An entry of another document needs a load, which the page asks for.
    private void Traverse(int by, DomEvent told)
    {
        if (Page.EntryAt(by) is not { } entry)
            return;
        if (!Page.IsOwn(entry))
        {
            Page.Go(entry);
            return;
        }
        string old = Href();
        string oldHash = Hash;
        Page.ShowEntry(entry);
        _state = null;
        told.Set("state", State);
        Dispatch(told, null);
        if (!IsRunnable)
            return;
        if (ReferenceEquals(entry, Current))
            Page.RestoreScroll(entry);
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
    private void MoveLocation(string address, bool isReplacing = false) =>
        Page.Navigate(address, isReplacing || !_hasLoaded && !Page.HasActivation ? NavigationMode.Replace : NavigationMode.Push);

    // The page moves to a fragment of its address, with its '#', which makes an entry unless it is there already; false when
    // scripts moved it too often. The page tells of it with Moved once it has scrolled.
    public bool MoveTo(string hash, bool isReplacing)
    {
        if (hash == Hash)
            return true;
        if (hash.Length > FormSubmission.MaxAddressLength)
            return false;
        if (Realm.Interpreter.IsRunning && !MayMove())
            return false;
        string old = Href();
        if (!isReplacing)
            Page.PushEntry();
        Current.State = null;
        _state = null;
        Current.Hash = Hash = hash;
        Page.EntryChanged();
        Queue(null, EventInterface.HashChange, "hashchange", bubbles: false, ("oldURL", old), ("newURL", Href()));
        return true;
    }

    // Without a state even where the entry was shown already and keeps its own, as in Chrome.
    public void Moved() => Fire(null, EventInterface.PopState, "popstate", bubbles: false, cancelable: false);

    private void TraceHistory(HeapTracer tracer)
    {
        tracer.Visit(_history);
        if (_state is { } state)
            tracer.Visit(state);
        foreach (HistoryEntry entry in Page.Entries)
        {
            tracer.Add(Heap.ObjectBytes + (entry.State?.Bytes ?? 0));
            tracer.VisitReference(entry.Location);
            tracer.VisitReference(entry.Search);
            tracer.VisitReference(entry.Hash);
        }
    }
}
