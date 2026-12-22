using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// The window's members of the DOM surface on the global object, its timers and animation frames. Timers and frames
// run when the page updates (WebPage.Update), against the host's clock; NextWake says when they are due.
internal sealed partial class DomBindings
{
    private readonly Dictionary<int, Timer> _timers = [];
    private readonly PriorityQueue<Timer, (TimeSpan Due, long Sequence)> _queue = new();
    private readonly EventListeners _windowListeners = new();
    private List<(int Id, JsObject Callback)> _frames = [];
    private JsObject _mediaListPrototype = null!;
    private TimeSpan _origin;
    private int _nextTimer = 1;
    private int _nextFrame = 1;
    private long _sequence;

    // The nesting level of the timer whose callback runs (HTML's timer nesting level), else 0.
    private int _nesting;

    // The fragment of the page's address, with its '#', or "".
    public string Hash { get; set; } = "";

    // When a timer or an animation frame is due on the host's clock, or null when none waits.
    public TimeSpan? NextWake
    {
        get
        {
            if (_frames.Count > 0)
                return Page.Now;
            while (_queue.TryPeek(out Timer? timer, out (TimeSpan Due, long Sequence) key))
            {
                if (IsLive(timer, key.Sequence))
                    return key.Due;
                _queue.Dequeue();
            }
            return null;
        }
    }

    // The timers the queue holds, cleared ones among them, for tests.
    internal int QueuedTimers => _queue.Count;

    private void AddWindow()
    {
        JsObject global = Realm.GlobalObject;
        var windowPrototype = new JsObject(EventTargetPrototype);
        Interface("Window", windowPrototype, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        global.SetPrototype(windowPrototype);
        _origin = Page.Now;

        global.Add("window", global.AsValue(), PropertyFlags.Enumerable);
        global.Add("document", DocumentValue, PropertyFlags.Enumerable);
        foreach (string name in new[] { "self", "frames", "parent", "top" })
            global.Add(name, global.AsValue(), PropertyFlags.Default);
        global.Add("isSecureContext", true, PropertyFlags.Default);
        global.Add("origin", "null", PropertyFlags.Default);
        global.Add("name", "", PropertyFlags.Default);

        Getter(global, "innerWidth", static (realm, _, _) => (int)Of(realm).Page.Media.ViewportWidth);
        Getter(global, "innerHeight", static (realm, _, _) => (int)Of(realm).Page.Media.ViewportHeight);
        Getter(global, "outerWidth", static (realm, _, _) => (int)Of(realm).Page.Media.ViewportWidth);
        Getter(global, "outerHeight", static (realm, _, _) => (int)Of(realm).Page.Media.ViewportHeight);
        Getter(global, "devicePixelRatio", static (realm, _, _) => Of(realm).Page.DevicePixelRatio);
        Getter(global, "scrollX", static (realm, _, _) => (double)Of(realm).Page.Scroll.X);
        Getter(global, "scrollY", static (realm, _, _) => (double)Of(realm).Page.Scroll.Y);
        Getter(global, "pageXOffset", static (realm, _, _) => (double)Of(realm).Page.Scroll.X);
        Getter(global, "pageYOffset", static (realm, _, _) => (double)Of(realm).Page.Scroll.Y);
        Method(global, "scrollTo", 2, static (realm, _, arguments) => Of(realm).ScrollWindow(arguments, relative: false));
        Method(global, "scroll", 2, static (realm, _, arguments) => Of(realm).ScrollWindow(arguments, relative: false));
        Method(global, "scrollBy", 2, static (realm, _, arguments) => Of(realm).ScrollWindow(arguments, relative: true));

        Method(global, "setTimeout", 1, static (realm, _, arguments) => Of(realm).SetTimer(realm, arguments, repeat: false));
        Method(global, "setInterval", 1, static (realm, _, arguments) => Of(realm).SetTimer(realm, arguments, repeat: true));
        Method(global, "clearTimeout", 1, static (realm, _, arguments) => Of(realm).ClearTimer(realm, arguments));
        Method(global, "clearInterval", 1, static (realm, _, arguments) => Of(realm).ClearTimer(realm, arguments));
        Method(
            global,
            "requestAnimationFrame",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "requestAnimationFrame", "Window");
                if (arguments[0].ObjectOrNull is not { IsCallable: true } callback)
                    throw JsException.Type(
                        "Failed to execute 'requestAnimationFrame' on 'Window': The callback provided as parameter 1 is not a function."
                    );
                DomBindings dom = Of(realm);
                Heap.Allocate(Heap.ValueBytes + 8);
                int id = dom._nextFrame++;
                dom._frames.Add((id, callback));
                return id;
            }
        );
        Method(
            global,
            "cancelAnimationFrame",
            1,
            static (realm, _, arguments) =>
            {
                double id = Operations.ToNumber(realm, Argument(arguments, 0));
                List<(int Id, JsObject Callback)> frames = Of(realm)._frames;
                Heap.Step(frames.Count);
                frames.RemoveAll(frame => frame.Id == id);
                return JsValue.Undefined;
            }
        );
        Method(
            global,
            "queueMicrotask",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "queueMicrotask", "Window");
                if (arguments[0].ObjectOrNull is not JsFunction callback)
                    throw JsException.Type(
                        "Failed to execute 'queueMicrotask' on 'Window': The callback provided as parameter 1 is not a function."
                    );
                realm.Enqueue(new CallbackJob(Of(realm), callback));
                return JsValue.Undefined;
            }
        );
        AddMatchMedia(global);
        AddPerformance(global);
        AddLocation(global);
    }

    // Scrolling the page.
    private JsValue ScrollWindow(ReadOnlySpan<JsValue> arguments, bool relative)
    {
        if (ScrollTarget(arguments, Page.Scroll, relative) is { } to)
            Page.ScrollTo(null, to.X, to.Y);
        return JsValue.Undefined;
    }

    // Where scrollTo(x, y), or an options object's left and top, leads (behavior is always instant); null for neither.
    private (float X, float Y)? ScrollTarget(ReadOnlySpan<JsValue> arguments, (float X, float Y) from, bool relative)
    {
        (float x, float y) = relative ? (0f, 0f) : from;
        if (arguments.Length >= 2)
        {
            x = Coordinate(Realm, arguments[0]);
            y = Coordinate(Realm, arguments[1]);
        }
        else if (Argument(arguments, 0).ObjectOrNull is { } options)
        {
            if (options.HasProperty("left"))
                x = Coordinate(Realm, options.Get("left"));
            if (options.HasProperty("top"))
                y = Coordinate(Realm, options.Get("top"));
        }
        else
            return null;
        return relative ? (from.X + x, from.Y + y) : (x, y);
    }

    private static float Coordinate(Realm realm, JsValue value)
    {
        double number = Operations.ToNumber(realm, value);
        return double.IsFinite(number) ? (float)number : 0;
    }

    // Timers.

    private sealed class Timer(int id, JsObject callback, JsValue[] arguments, TimeSpan delay, bool repeat, int nesting)
    {
        public int Id { get; } = id;
        public JsObject Callback { get; private set; } = callback;
        public JsValue[] Arguments { get; private set; } = arguments;
        public TimeSpan Delay { get; set; } = delay;
        public bool Repeat { get; } = repeat;
        public int Nesting { get; set; } = nesting;
        public long Sequence { get; set; }

        // The queue may hold a cleared timer until its time: what it would have called is let go now.
        public void Clear()
        {
            Callback = null!;
            Arguments = [];
        }
    }

    private bool IsLive(Timer timer, long sequence) =>
        _timers.TryGetValue(timer.Id, out Timer? live) && ReferenceEquals(live, timer) && timer.Sequence == sequence;

    private JsValue SetTimer(Realm realm, ReadOnlySpan<JsValue> arguments, bool repeat)
    {
        int id = _nextTimer++;
        if (Argument(arguments, 0).ObjectOrNull is not { IsCallable: true } callback)
        {
            // A string is code to evaluate, which this engine does not do (D9); it never runs.
            Page.Report(PageIssueKind.Script, ReportClassification.TimerCodeNotRun);
            return id;
        }
        double milliseconds = Operations.ToNumber(realm, Argument(arguments, 1));
        if (!(milliseconds > 0) || milliseconds > int.MaxValue)
            milliseconds = 0;
        int nesting = _nesting + 1;
        if (nesting > 5 && milliseconds < 4)
            milliseconds = 4;
        JsValue[] extra = arguments.Length > 2 ? arguments[2..].ToArray() : [];
        Heap.Allocate(Heap.ObjectBytes + (long)extra.Length * Heap.ValueBytes);
        var timer = new Timer(id, callback, extra, TimeSpan.FromMilliseconds(Math.Floor(milliseconds)), repeat, nesting);
        _timers[id] = timer;
        Schedule(timer, Page.Now + timer.Delay);
        return id;
    }

    private void Schedule(Timer timer, TimeSpan due)
    {
        timer.Sequence = ++_sequence;
        _queue.Enqueue(timer, (due, timer.Sequence));
    }

    private JsValue ClearTimer(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        double id = Operations.ToNumber(realm, Argument(arguments, 0));
        if (id is >= 1 and <= int.MaxValue && id == Math.Floor(id) && _timers.Remove((int)id, out Timer? timer))
        {
            timer.Clear();
            DropCleared();
        }
        return JsValue.Undefined;
    }

    // Each live timer has one entry in the queue; once most entries are cleared timers', it is built again.
    private void DropCleared()
    {
        if (_queue.Count <= 2 * _timers.Count + 64)
            return;
        Heap.Step(_queue.Count);
        (Timer, (TimeSpan, long))[] live =
        [
            .. _queue.UnorderedItems.Where(entry => IsLive(entry.Element, entry.Priority.Sequence)),
        ];
        _queue.Clear();
        _queue.EnqueueRange(live);
    }

    // Runs the timers due by now, in order of due time and then of scheduling, then the animation frames asked for so
    // far. A timer or frame these callbacks add waits for the next update, so a callback that schedules itself with no
    // delay cannot hold the page. Returns whether anything ran.
    public bool RunDue()
    {
        TimeSpan now = Page.Now;
        long last = _sequence;
        bool ran = false;
        while (_queue.TryPeek(out Timer? timer, out (TimeSpan Due, long Sequence) key) && key.Due <= now && key.Sequence <= last)
        {
            _queue.Dequeue();
            if (!IsLive(timer, key.Sequence))
                continue;
            if (timer.Repeat)
            {
                timer.Nesting++;
                if (timer.Nesting > 5 && timer.Delay < TimeSpan.FromMilliseconds(4))
                    timer.Delay = TimeSpan.FromMilliseconds(4);
                Schedule(timer, now + timer.Delay);
            }
            else
                _timers.Remove(timer.Id);
            _nesting = timer.Nesting;
            Call(timer.Callback, JsValue.Undefined, timer.Arguments);
            _nesting = 0;
            ran = true;
        }
        if (_frames.Count > 0)
        {
            List<(int Id, JsObject Callback)> frames = _frames;
            _frames = [];
            JsValue time = Milliseconds(now);
            foreach ((_, JsObject callback) in frames)
                Call(callback, JsValue.Undefined, [time]);
            ran = true;
        }
        return ran;
    }

    // One task of the page: a callback, then the microtask checkpoint; each error goes to the report.
    public void Call(JsObject callback, JsValue thisValue, JsValue[] arguments)
    {
        if (callback is not JsFunction function)
            return;
        ScriptResult result = Engine.RunTask(() => function.Call(thisValue, arguments));
        if (result.Error is { } error)
            Page.Failed(error);
        if (Engine.RunMicrotasks() is { } late)
            Page.Failed(late);
    }

    private double Milliseconds(TimeSpan now) => Math.Floor((now - _origin).TotalMilliseconds * 10) / 10;

    private void TraceWindow(HeapTracer tracer)
    {
        _windowListeners.Trace(tracer);
        tracer.Add((long)(_queue.Count + _frames.Count) * Heap.ObjectBytes);
        foreach (Timer timer in _timers.Values)
        {
            tracer.Visit(timer.Callback);
            foreach (JsValue argument in timer.Arguments)
                tracer.Visit(argument);
        }
        foreach ((_, JsObject callback) in _frames)
            tracer.Visit(callback);
    }

    // queueMicrotask's job: an exception in it is reported, and the jobs after it still run.
    private sealed class CallbackJob(DomBindings dom, JsFunction callback) : Microtask(Heap.ObjectBytes)
    {
        public override void Run(Realm realm)
        {
            try
            {
                callback.Call(JsValue.Undefined, []);
            }
            catch (JsException e)
            {
                dom.Page.Failed(dom.Engine.ErrorOf(e));
            }
        }

        internal override void Trace(HeapTracer tracer)
        {
            tracer.Add(Heap.ObjectBytes);
            tracer.Visit(callback);
        }
    }

    // Listeners: a node's, the window's or a media query list's.
    private EventListeners? ListenersOf(JsValue self, bool create)
    {
        switch (self.ObjectOrNull)
        {
            case DomNode node:
                return create ? node.Listeners ??= new EventListeners() : node.Listeners;
            case MediaList list:
                return list.Listeners;
            case { } obj when ReferenceEquals(obj, Realm.GlobalObject):
                return _windowListeners;
            case null:
                return _windowListeners;
            default:
                throw JsException.Type("Illegal invocation");
        }
    }

    // matchMedia: a MediaQueryList whose matches is evaluated against the page's media when read. Its change events
    // are dispatched from phase 32; addListener keeps the callback until then.
    private void AddMatchMedia(JsObject global)
    {
        _mediaListPrototype = new JsObject(EventTargetPrototype);
        Interface("MediaQueryList", _mediaListPrototype, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        Getter(_mediaListPrototype, "matches", static (realm, self, _) => MediaThis(self).Query.Matches(Of(realm).Page.Media));
        Getter(_mediaListPrototype, "media", static (_, self, _) => MediaThis(self).Text);
        Method(
            _mediaListPrototype,
            "addListener",
            1,
            static (_, self, arguments) =>
            {
                MediaList list = MediaThis(self);
                Heap.Step(list.Listeners.Items.Count);
                if (
                    Argument(arguments, 0).ObjectOrNull is { } callback
                    && !list.Listeners.Items.Exists(l => ReferenceEquals(l.Callback, callback))
                )
                {
                    Heap.Allocate(EventListener.Bytes);
                    list.Listeners.Items.Add(new EventListener("change", callback, false, false, false));
                }
                return JsValue.Undefined;
            }
        );
        Method(
            _mediaListPrototype,
            "removeListener",
            1,
            static (_, self, arguments) =>
            {
                MediaList list = MediaThis(self);
                JsObject? callback = Argument(arguments, 0).ObjectOrNull;
                Heap.Step(list.Listeners.Items.Count);
                list.Listeners.Items.RemoveAll(l => l.Type == "change" && ReferenceEquals(l.Callback, callback));
                return JsValue.Undefined;
            }
        );
        Method(
            global,
            "matchMedia",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "matchMedia", "Window");
                string text = Text(realm, arguments[0]).Trim();
                ChargeCss(text);
                MediaQueryList query = MediaQueryList.Parse(CssDeclarationParser.Components(text));
                var list = new MediaList(Of(realm)._mediaListPrototype, query, text);
                list.Add("onchange", JsValue.Null, PropertyFlags.Default);
                return list.AsValue();
            }
        );
    }

    private static MediaList MediaThis(JsValue self) =>
        self.ObjectOrNull as MediaList ?? throw JsException.Type("Illegal invocation");

    private sealed class MediaList(JsObject prototype, MediaQueryList query, string text) : JsObject(prototype)
    {
        public MediaQueryList Query { get; } = query;

        public string Text { get; } = text;

        public EventListeners Listeners { get; } = new();

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.VisitReference(Text);
            Listeners.Trace(tracer);
        }
    }

    // performance.now: milliseconds since the page's scripts started, to a tenth of a millisecond.
    private void AddPerformance(JsObject global)
    {
        var performance = new JsObject(Realm.ObjectPrototype);
        performance.Add(Realm.SymbolToStringTag, "Performance", PropertyFlags.Configurable);
        Method(performance, "now", 0, static (realm, _, _) => Of(realm).Milliseconds(Of(realm).Page.Now));
        performance.Add(
            "timeOrigin",
            Math.Floor((Realm.WallClock() - DateTimeOffset.UnixEpoch).TotalMilliseconds * 10) / 10,
            PropertyFlags.Enumerable
        );
        global.Add("performance", performance.AsValue(), PropertyFlags.Default);
    }

    // location: another address asks the host to leave the page, a fragment scrolls it.
    private void AddLocation(JsObject global)
    {
        var location = new JsObject(Realm.ObjectPrototype);
        location.Add(Realm.SymbolToStringTag, "Location", PropertyFlags.Configurable);
        Getter(location, "href", static (realm, _, _) => Of(realm).Href(), Navigate);
        Method(location, "assign", 1, Navigate);
        Method(location, "replace", 1, Navigate);
        Method(
            location,
            "reload",
            0,
            static (realm, _, _) =>
            {
                Of(realm).Page.Navigate(Of(realm).Page.Address);
                return JsValue.Undefined;
            }
        );
        Getter(location, "protocol", static (realm, _, _) => Of(realm).AddressUri() is { } uri ? uri.Scheme + ":" : "about:");
        Getter(location, "host", static (_, _, _) => "");
        Getter(location, "hostname", static (_, _, _) => "");
        Getter(location, "port", static (_, _, _) => "");
        Getter(location, "origin", static (realm, _, _) => Of(realm).AddressUri() is { } uri ? uri.Scheme + "://" : "null");
        Getter(location, "pathname", static (realm, _, _) => Of(realm).AddressUri() is { } uri ? uri.AbsolutePath : "blank");
        Getter(location, "search", static (_, _, _) => "");
        Getter(
            location,
            "hash",
            static (realm, _, _) => Of(realm).Hash,
            static (realm, _, arguments) =>
            {
                Of(realm).Page.Navigate("#" + Fragment(Text(realm, Argument(arguments, 0))));
                return JsValue.Undefined;
            }
        );
        Method(location, "toString", 0, static (realm, _, _) => Of(realm).Href());
        Getter(global, "location", (_, _, _) => location.AsValue(), Navigate);
    }

    private static JsValue Navigate(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        Of(realm).Page.Navigate(Text(realm, Argument(arguments, 0)));
        return JsValue.Undefined;
    }

    private string Href() => Page.Address + Hash;

    private Uri? AddressUri() => Uri.TryCreate(Page.Address, UriKind.Absolute, out Uri? uri) && uri.IsFile ? uri : null;
}
