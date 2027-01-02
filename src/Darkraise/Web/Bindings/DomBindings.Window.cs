using System.Globalization;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// The window's members of the DOM surface on the global object, its timers and animation frames. Timers, frames and queued
// events run when the page updates (WebPage.Update), against the host's clock; NextWake says when they are due.
internal sealed partial class DomBindings
{
    private readonly Dictionary<int, Timer> _timers = [];
    private readonly PriorityQueue<Timer, (TimeSpan Due, long Sequence)> _queue = new();
    private EventListeners _windowListeners = new();

    // How long one update runs what is due before it returns to the host, which paints and passes on input in between, and
    // how far apart the tasks of held timers start.
    private static readonly TimeSpan TurnTime = TimeSpan.FromMilliseconds(8);
    private static readonly TimeSpan HeldInterval = TimeSpan.FromSeconds(1);

    // The animation frames asked for, by id and in order; a cancelled one's id waits in the order for its turn.
    private readonly Dictionary<int, JsObject> _frames = [];
    private readonly Queue<int> _frameOrder = new();

    // The media query lists something listens to.
    private readonly List<MediaList> _watched = [];
    private (double Width, double Height) _viewport;
    private (double Width, double Height, double Ratio, CssColorScheme Scheme) _mediaSeen;
    private TimeSpan _nextTurn;

    // The window's load event waits for the images, style sheets and scripts the scripts asked for.
    private bool _awaitsLoad;
    private bool _hasLoaded;
    private JsObject _mediaListPrototype = null!;
    private TimeSpan _origin;
    private int _nextTimer = 1;
    private readonly Queue<(Action Run, object?[] Held, long Arrived)> _requestTasks = new();
    private int _nextFrame = 1;
    private long _sequence;

    // The nesting level of the timer whose callback runs (HTML's timer nesting level), else 0.
    private int _nesting;

    // The fragment of the page's address, with its '#', or "".
    public string Hash
    {
        get => Page.Identity.Hash;
        private set => Page.Identity.Hash = value;
    }

    public bool HasLoaded => _hasLoaded;

    // Whether a script a script made runs as soon as its file is there, and not after those before it.
    public bool IsAsyncScript(HtmlElement script) => script.HasAttribute("async") || WrapperOf(script) is { ForcesAsync: true };

    // When an event, a timer or an animation frame is due on the host's clock, or null when none waits.
    public TimeSpan? NextWake
    {
        get
        {
            if (!IsRunnable)
                return null;
            if (
                _events.Count > 0
                || _requestTasks.Count > 0
                || _linkTasks.Count > 0
                || Page.ReadScriptArrival is not null
                || Page.HasDocumentTask
                || _awaitsLoad && !Page.IsReading
                || Page.HasScrolled
                // What the pointer hovers is laid out after the scripts ran.
                || IsObserving && _measured.Layout is not null && Page.IsLaidOutSince(_measured.Layout, _measured.Styles)
            )
                return Page.Now;
            TimeSpan? requests = Page.Requests?.Due;
            if (requests <= Page.Now)
                return requests;
            TimeSpan? due = _frames.Count > 0 || _idle.Count > 0 || _mustMeasure ? Page.Now : null;
            while (due is null && _queue.TryPeek(out Timer? timer, out (TimeSpan Due, long Sequence) key))
            {
                if (IsLive(timer, key.Sequence))
                    due = key.Due;
                else
                    _queue.Dequeue();
            }
            if (AnimationsDue() is { } animations && !(due <= animations))
                due = animations;
            if (due < _nextTurn && Page.AreTimersHeld)
                due = _nextTurn;
            return requests < due || due is null ? requests : due;
        }
    }

    // The timers the queue holds, cleared ones among them, for tests.
    internal int QueuedTimers => _queue.Count;

    private void AddWindow()
    {
        JsObject global = Realm.GlobalObject;
        var windowPrototype = new JsObject(new WindowNames(EventTargetPrototype, this));
        Interface("Window", windowPrototype, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        global.SetPrototype(windowPrototype);
        _origin = Page.Now;
        CssMedia media = Page.Media;
        _viewport = (media.ViewportWidth, media.ViewportHeight);
        _mediaSeen = (media.ViewportWidth, media.ViewportHeight, media.DevicePixelRatio, media.ColorScheme);

        global.Add("window", Realm.GlobalThis.AsValue(), PropertyFlags.Enumerable);
        global.Add("document", DocumentValue, PropertyFlags.Enumerable);
        foreach (string name in new[] { "self", "frames" })
            global.Add(name, Realm.GlobalThis.AsValue(), PropertyFlags.Default);
        global.Add("isSecureContext", Page.IsSecure, PropertyFlags.Default);
        Replaceable(global, "origin", static (realm, _, _) => Of(realm).Page.Identity.Origin.ToString());
        AddFrames(global);

        Replaceable(global, "innerWidth", static (realm, _, _) => (int)Of(realm).Page.Media.ViewportWidth);
        Replaceable(global, "innerHeight", static (realm, _, _) => (int)Of(realm).Page.Media.ViewportHeight);
        Replaceable(global, "outerWidth", static (realm, _, _) => (int)Of(realm).Page.Media.ViewportWidth);
        Replaceable(global, "outerHeight", static (realm, _, _) => (int)Of(realm).Page.Media.ViewportHeight);
        Replaceable(global, "devicePixelRatio", static (realm, _, _) => Of(realm).Page.DevicePixelRatio);
        Replaceable(global, "scrollX", static (realm, _, _) => (double)Of(realm).Page.Scroll.X);
        Replaceable(global, "scrollY", static (realm, _, _) => (double)Of(realm).Page.Scroll.Y);
        Replaceable(global, "pageXOffset", static (realm, _, _) => (double)Of(realm).Page.Scroll.X);
        Replaceable(global, "pageYOffset", static (realm, _, _) => (double)Of(realm).Page.Scroll.Y);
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
                dom._frames.Add(id, callback);
                dom._frameOrder.Enqueue(id);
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
                if (id is >= 1 and <= int.MaxValue && id == Math.Floor(id))
                    Of(realm)._frames.Remove((int)id);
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
        AddScreen(global);
        AddLocation(global);
        AddHistory(global);
        AddObservers();
        AddUtilities(global);
    }

    // A member of the window that a script's own value takes the place of (Web IDL's [Replaceable]).
    private void Replaceable(JsObject global, string name, NativeCall get) =>
        Getter(
            global,
            name,
            get,
            (realm, _, arguments) =>
            {
                realm.GlobalObject.DefineOwnProperty(
                    name,
                    PropertyDescriptor.Data(Argument(arguments, 0), PropertyFlags.Default)
                );
                return JsValue.Undefined;
            }
        );

    // Scrolling the page.
    private JsValue ScrollWindow(ReadOnlySpan<JsValue> arguments, bool relative)
    {
        if (BehaviorOf(arguments) is { } behavior && ScrollTarget(arguments, Page.Scroll, relative) is { } to)
            Page.ScrollTo(null, to.X, to.Y, behavior);
        return JsValue.Undefined;
    }

    // The behavior of a scroll method's options; null for a word that is none, with which it does nothing.
    private ScrollBehavior? BehaviorOf(ReadOnlySpan<JsValue> arguments)
    {
        if (arguments.Length > 1 || Argument(arguments, 0).ObjectOrNull is not { } options)
            return ScrollBehavior.Auto;
        JsValue behavior = options.Get("behavior");
        return behavior.IsUndefined
            ? ScrollBehavior.Auto
            : Text(Realm, behavior) switch
            {
                "auto" => ScrollBehavior.Auto,
                "instant" => ScrollBehavior.Instant,
                "smooth" => ScrollBehavior.Smooth,
                _ => null,
            };
    }

    // Where scrollTo(x, y), or an options object's left and top, leads; null for neither.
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
            if (options.Get("left") is { IsUndefined: false } left)
                x = Coordinate(Realm, left);
            if (options.Get("top") is { IsUndefined: false } top)
                y = Coordinate(Realm, top);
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

    // A text that a timer runs as a script, in the name of the script that gave it.
    private sealed record TimerCode(JsValue Text, object? Origin);

    // Either calls a function or runs a text.
    private sealed class Timer(
        int id,
        JsObject? callback,
        TimerCode? code,
        JsValue[] arguments,
        TimeSpan delay,
        bool repeat,
        int nesting
    )
    {
        public int Id { get; } = id;
        public JsObject? Callback { get; private set; } = callback;
        public TimerCode? Code { get; private set; } = code;
        public JsValue[] Arguments { get; private set; } = arguments;
        public TimeSpan Delay { get; set; } = delay;
        public bool Repeat { get; } = repeat;
        public int Nesting { get; set; } = nesting;
        public long Sequence { get; set; }

        // The queue may hold a cleared timer until its time: what it would have called is let go now.
        public void Clear()
        {
            Callback = null;
            Code = null;
            Arguments = [];
        }
    }

    private bool IsLive(Timer timer, long sequence) =>
        _timers.TryGetValue(timer.Id, out Timer? live) && ReferenceEquals(live, timer) && timer.Sequence == sequence;

    private JsValue SetTimer(Realm realm, ReadOnlySpan<JsValue> arguments, bool repeat)
    {
        JsObject? callback = Argument(arguments, 0).ObjectOrNull;
        TimerCode? code = null;
        if (callback is not { IsCallable: true })
        {
            callback = null;
            var trusted = Argument(arguments, 0).ObjectOrNull as JsTrustedCode;
            JsValue text = trusted?.Text ?? Operations.ToStringValue(realm, Argument(arguments, 0));
            bool isChecked = trusted is not null;
            if (Page.Identity.CodePolicy is null)
            {
                Page.Report(PageIssueKind.Script, ReportClassification.TimerCodeNotRun);
                return _nextTimer++;
            }
            if (!isChecked && Page.WatchesTrustedTypes)
            {
                text = Checked(realm, text, TrustedKind.Script, "Window", repeat ? "setInterval" : "setTimeout", isMethod: true);
                isChecked = true;
            }
            if (Page.CodeRefusal(text.AsString(), repeat ? "setInterval" : "setTimeout", isChecked) is not null)
                return 0;
            code = new TimerCode(text, realm.Interpreter.CurrentOrigin);
        }
        int id = _nextTimer++;
        double milliseconds = Operations.ToNumber(realm, Argument(arguments, 1));
        if (!(milliseconds > 0) || milliseconds > int.MaxValue)
            milliseconds = 0;
        int nesting = _nesting + 1;
        if (nesting > 5 && milliseconds < 4)
            milliseconds = 4;
        JsValue[] extra = arguments.Length > 2 ? arguments[2..].ToArray() : [];
        Heap.Allocate(Heap.ObjectBytes + (long)extra.Length * Heap.ValueBytes);
        var timer = new Timer(id, callback, code, extra, TimeSpan.FromMilliseconds(Math.Floor(milliseconds)), repeat, nesting);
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

    // Clears the timers and frames and forgets the queued events: the scripts are stopped.
    public void ClearTasks()
    {
        _timers.Clear();
        _queue.Clear();
        _frames.Clear();
        _frameOrder.Clear();
        _events.Clear();
        _linkTasks.Clear();
        _requestTasks.Clear();
        _windowMessages.Clear(isTold: false);
        Page.Requests?.CancelAll();
        _awaitsLoad = false;
        _idle.Clear();
        _idleOrder.Clear();
        _resizing.Clear();
        _sighting.Clear();
    }

    // One turn of the event loop before a frame is painted: the events queued and the timers due by now, each a task, until
    // they have taken the turn's time, and then what the frame brings. What these add waits for the next update, so a
    // callback that schedules itself with no delay cannot hold the page. While the page's scripts take more than their
    // share of the time, their timers and frames get one task a second.
    public void RunDue()
    {
        _updates++;
        _isUpdating = true;
        try
        {
            RunTurn();
        }
        finally
        {
            _isUpdating = false;
        }
    }

    // What came by now for requests, and the scripts that were read, in the order in which they came; one of them at least.
    private bool RunArrived(TimeSpan until)
    {
        long now = Page.NextArrival();
        bool worked = false;
        while (IsRunnable && !(worked && Page.Now >= until))
        {
            long script = Page.ReadScriptArrival ?? long.MaxValue;
            long task = _requestTasks.TryPeek(out var next) ? next.Arrived : long.MaxValue;
            if (task < now && task < script)
                _requestTasks.Dequeue().Run();
            else if (script < now)
                Page.RunReadScript();
            else
                break;
            worked = true;
        }
        return worked;
    }

    // The kinds of tasks in the order in which a turn runs them.
    private enum TaskKind
    {
        Event,
        Arrived,
        Link,
        Document,
        Timer,
    }

    // Where the next turn begins: at the kind that had no time in the last one, for another can be without end.
    private TaskKind _firstKind;

    private void RunTurn()
    {
        const int Kinds = (int)TaskKind.Timer + 1;
        TimeSpan now = Page.Now;
        TimeSpan until = now + TurnTime;
        long last = _sequence;
        bool worked = false;
        bool ranTimer = false;
        TaskKind first = _firstKind;
        _firstKind = TaskKind.Event;
        for (int i = 0; i < Kinds; i++)
        {
            var kind = (TaskKind)(((int)first + i) % Kinds);
            if (!IsRunnable || !(worked && Page.Now >= until))
                worked |= Run(kind);
            else if (IsWaiting(kind))
            {
                _firstKind = kind;
                break;
            }
        }
        TellLoaded();
        bool isHeld = Page.AreTimersHeld;
        if (!isHeld || now >= _nextTurn)
        {
            RunFrame(now, frames: !(ranTimer && isHeld));
            if (_idle.Count > 0 && !(ranTimer && isHeld))
                RunIdle(until);
            if (isHeld)
                _nextTurn = now + HeldInterval;
        }
        else
            RunFrame(now, frames: false);

        bool Run(TaskKind kind)
        {
            switch (kind)
            {
                case TaskKind.Event:
                    return RunEvents(until);
                case TaskKind.Arrived:
                    Page.Requests?.CheckTimes();
                    return RunArrived(until);
                case TaskKind.Link:
                    return RunLinks(until);
                case TaskKind.Document:
                    return Page.HasDocumentTask && IsRunnable && Page.RunDocument(until);
                default:
                    TellLoaded();
                    return ranTimer = RunTimers(now, until, last);
            }
        }

        bool IsWaiting(TaskKind kind) =>
            kind switch
            {
                TaskKind.Event => _events.Count > 0,
                TaskKind.Arrived => _requestTasks.Count > 0 || Page.ReadScriptArrival is not null,
                TaskKind.Link => _linkTasks.Count > 0,
                TaskKind.Document => Page.HasDocumentTask,
                _ => _queue.TryPeek(out _, out (TimeSpan Due, long Sequence) key) && key.Due <= now,
            };
    }

    private bool RunEvents(TimeSpan until)
    {
        bool worked = false;
        for (int events = _events.Count; events > 0 && IsRunnable && !(worked && Page.Now >= until); events--)
        {
            (HtmlNode? target, DomEvent e, Func<bool>? stands, ListenerTarget? other) = _events.Dequeue();
            bool isLatest = stands is null || stands();
            SettleDecoding(target, e.Type == "load", isLatest);
            if (!isLatest)
                continue;
            if (target?.RuntimeData is DomNode { Toggle: { } toggle } node && ReferenceEquals(toggle, e))
            {
                node.Toggle = null;
                // Nobody is told in a document without a page.
                if (target.OwnerDocument is { Inert: not null })
                    continue;
            }
            Dispatch(e, target, other);
            worked = true;
        }
        return worked;
    }

    private bool RunLinks(TimeSpan until)
    {
        bool worked = false;
        for (int links = _linkTasks.Count; links > 0 && IsRunnable && !(worked && Page.Now >= until); links--)
        {
            (string address, HtmlElement? link) = _linkTasks.Dequeue();
            Page.RunLink(address, link);
            worked = true;
        }
        return worked;
    }

    // A blank document is there from the start, and nothing tells of it.
    public void BeginBlank()
    {
        ReadyState = "complete";
        _hasLoaded = true;
    }

    private void TellLoaded()
    {
        if (!_awaitsLoad || _events.Count > 0 || !IsRunnable || Page.IsReading)
            return;
        _awaitsLoad = false;
        SetReady("complete");
        _times.Complete = _times.LoadStart = Time;
        Fire(null, EventInterface.Event, "load", bubbles: false, cancelable: false);
        _hasLoaded = true;
        if (_isClosed)
        {
            (_opened, _isClosed) = (null, false);
            Page.Reopened();
        }
        _times.LoadEnd = Time;
        if (_fontsReady is not null)
            QueueFontTask(SettleReady);
        if (_timing.Count > 0)
            ObserveEntry(PageEntry);
        Fire(null, EventInterface.PageTransition, "pageshow", bubbles: false, cancelable: false);
    }

    // While the scripts take more than their share, one timer in a while.
    private bool RunTimers(TimeSpan now, TimeSpan until, long last)
    {
        bool isHeld = Page.AreTimersHeld;
        if (isHeld && now < _nextTurn)
            return false;
        bool ran = false;
        while (
            IsRunnable
            && !(ran && (isHeld || Page.Now >= until))
            && _queue.TryPeek(out Timer? timer, out (TimeSpan Due, long Sequence) key)
            && key.Due <= now
            && key.Sequence <= last
        )
        {
            _queue.Dequeue();
            if (!IsLive(timer, key.Sequence))
                continue;
            Run(timer, key.Due, now);
            ran = true;
        }
        return ran;
    }

    // The page still shows this document and its scripts were not stopped.
    public bool IsRunnable => Engine.StoppedBy is null && Page.IsShown;

    private void Run(Timer timer, TimeSpan due, TimeSpan now)
    {
        if (timer.Repeat)
        {
            timer.Nesting++;
            if (timer.Nesting > 5 && timer.Delay < TimeSpan.FromMilliseconds(4))
                timer.Delay = TimeSpan.FromMilliseconds(4);
            // From when it was due, as in Chrome: being late does not add up, and the turns it missed are not made up for.
            Schedule(
                timer,
                timer.Delay > TimeSpan.Zero ? now + timer.Delay - TimeSpan.FromTicks((now - due).Ticks % timer.Delay.Ticks) : now
            );
        }
        else
            _timers.Remove(timer.Id);
        _nesting = timer.Nesting;
        if (timer.Callback is { } callback)
            Call(callback, timer.Arguments, Realm.GlobalThis.AsValue());
        else if (timer.Code is { } code)
        {
            if (Engine.EvaluateText(code.Text, code.Origin).Error is { } error)
                Failed(error);
            Checkpoint();
        }
        _nesting = 0;
    }

    // What comes with a frame, in HTML's order (§8.1.7.3, update the rendering): resize, scroll, media queries that turned,
    // and the animation frames asked for before it.
    private void RunFrame(TimeSpan now, bool frames)
    {
        MoveAnimations(now);
        CssMedia media = Page.Media;
        if ((media.ViewportWidth, media.ViewportHeight) is var size && size != _viewport)
        {
            _viewport = size;
            Fire(null, EventInterface.Ui, "resize", bubbles: false, cancelable: false);
        }
        foreach (HtmlElement? scrolled in Page.TakeScrolled())
        {
            _hasScrolled = true;
            Fire(
                scrolled is null ? Document : scrolled,
                EventInterface.Event,
                "scroll",
                bubbles: scrolled is null,
                cancelable: false
            );
        }
        foreach (MediaList list in Turned(media))
            Dispatch(
                Make(
                    EventInterface.MediaChange,
                    "change",
                    bubbles: false,
                    cancelable: false,
                    trusted: true,
                    ("media", list.Text),
                    ("matches", list.Matched)
                ),
                null,
                list
            );
        if (!frames)
            return;
        int limit = _nextFrame;
        TimeSpan until = Page.Now + TurnTime;
        while (IsRunnable && _frameOrder.TryPeek(out int id) && id < limit)
        {
            _frameOrder.Dequeue();
            if (!_frames.Remove(id, out JsObject? callback))
                continue;
            Call(callback, [Milliseconds(now)]);
            if (Page.Now >= until)
                break;
        }
        MeasureObserved(now);
    }

    // The watched media query lists that answer otherwise than before, looked for as a task when the media changed.
    private List<MediaList> Turned(CssMedia media)
    {
        var turned = new List<MediaList>();
        (double, double, double, CssColorScheme) state = (
            media.ViewportWidth,
            media.ViewportHeight,
            media.DevicePixelRatio,
            media.ColorScheme
        );
        if (state == _mediaSeen)
            return turned;
        _mediaSeen = state;
        ScriptResult result = Engine.RunTask(() =>
        {
            foreach (MediaList list in _watched)
            {
                Heap.Step(1 + list.Text.Length / 16);
                bool matches = list.Query.Matches(media);
                if (matches == list.Matched)
                    continue;
                list.Matched = matches;
                turned.Add(list);
            }
            return JsValue.Undefined;
        });
        if (result.Error is { } error)
            Failed(error);
        return turned;
    }

    // One task of the page: a callback, then the microtask checkpoint; each error goes to the report.
    /// <summary>Something came for a request of a script, which hears of it at the page's next update.</summary>
    internal void Queue(ScriptExchange exchange)
    {
        if (IsRunnable)
            _requestTasks.Enqueue((exchange.Deliver, [], Page.NextArrival()));
    }

    /// <summary>
    /// Whether as few tasks wait as requests may. What a script starts without end, and what can be refused or told at once,
    /// asks for this before it leaves another one.
    /// </summary>
    internal bool HasRoomForTask => _requestTasks.Count < ScriptRequests.MaxWaiting;

    /// <summary>
    /// Leaves something for a task of its own. What the task holds that no script reaches otherwise is
    /// <paramref name="held"/> (objects, strings, byte arrays), for the heap walk does not see into it.
    /// </summary>
    internal void QueueTask(Action task, params ReadOnlySpan<object?> held)
    {
        Heap.Allocate(Heap.ObjectBytes);
        QueueCounted(task, held);
    }

    // The same for a task whose Heap.ObjectBytes are counted already.
    private void QueueCounted(Action task, params ReadOnlySpan<object?> held) =>
        _requestTasks.Enqueue((task, HeldList.Of(held), Page.NextArrival()));

    /// <summary>Runs a task of the page's own.</summary>
    internal void RunTask(Action task)
    {
        ScriptResult result = Engine.RunTask(() =>
        {
            task();
            return JsValue.Undefined;
        });
        if (result.Error is { } error)
            Failed(error);
        Checkpoint();
    }

    private void Call(JsObject callback, JsValue[] arguments, JsValue self = default)
    {
        if (callback is not JsFunction function)
            return;
        ScriptResult result = Engine.RunTask(() => function.Call(self, arguments));
        if (result.Error is { } error)
            Failed(error);
        Checkpoint();
    }

    // Keeps a media query list, for its change events, once something listens to it.
    private void Watch(MediaList list)
    {
        if (list.IsWatched)
            return;
        Heap.Allocate(IntPtr.Size);
        list.IsWatched = true;
        list.Matched = list.Query.Matches(Page.Media);
        _watched.Add(list);
    }

    private double Milliseconds(TimeSpan now) => Math.Floor((now - _origin).TotalMilliseconds * 10) / 10;

    private void TraceWindow(HeapTracer tracer)
    {
        _windowListeners.Trace(tracer);
        tracer.Add((long)(_queue.Count + _frameOrder.Count) * Heap.ObjectBytes);
        foreach (Timer timer in _timers.Values)
        {
            tracer.Visit(timer.Callback);
            tracer.Visit(timer.Code?.Text ?? default);
            foreach (JsValue argument in timer.Arguments)
                tracer.Visit(argument);
        }
        foreach (JsObject callback in _frames.Values)
            tracer.Visit(callback);
        foreach (MediaList list in _watched)
            tracer.Visit(list);
        TraceHistory(tracer);
        TraceObservers(tracer);
        tracer.Visit(_highlights);
        TraceUtilities(tracer);
        TraceEvents(tracer);
        TracePerformance(tracer);
        TraceChained(tracer);
        tracer.Add((long)_requestTasks.Count * Heap.ObjectBytes);
        foreach ((_, object?[] held, _) in _requestTasks)
            HeldList.Trace(tracer, held);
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
                dom.Failed(dom.Engine.ErrorOf(e));
            }
        }

        internal override void Trace(HeapTracer tracer)
        {
            tracer.Add(Heap.ObjectBytes);
            tracer.Visit(callback);
        }
    }

    // Listeners: a node's, the window's or another target's.
    private EventListeners? ListenersOf(JsValue self, bool create)
    {
        switch (self.ObjectOrNull)
        {
            case DomNode node:
                return create ? node.Listeners ??= new EventListeners() : node.Listeners;
            case ListenerTarget target:
                return target.Listeners;
            case { } obj when ReferenceEquals(obj, Realm.GlobalThis):
                return _windowListeners;
            case null:
                return _windowListeners;
            default:
                throw JsException.Type("Illegal invocation");
        }
    }

    // matchMedia: a MediaQueryList whose matches is evaluated against the page's media when read, and whose change event
    // comes with the first frame after it turned.
    private void AddMatchMedia(JsObject global)
    {
        _mediaListPrototype = new JsObject(EventTargetPrototype);
        Interface("MediaQueryList", _mediaListPrototype, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        Getter(_mediaListPrototype, "matches", static (realm, self, _) => MediaThis(self).Query.Matches(Of(realm).Page.Media));
        Getter(_mediaListPrototype, "media", static (_, self, _) => MediaThis(self).Text);
        AddHandler(_mediaListPrototype, "change");
        Method(
            _mediaListPrototype,
            "addListener",
            1,
            static (realm, self, arguments) =>
                Argument(arguments, 0).ObjectOrNull is null
                    ? JsValue.Undefined
                    : Listen(realm, MediaThis(self).AsValue(), ["change", arguments[0]], add: true)
        );
        Method(
            _mediaListPrototype,
            "removeListener",
            1,
            static (realm, self, arguments) =>
                Argument(arguments, 0).ObjectOrNull is null
                    ? JsValue.Undefined
                    : Listen(realm, MediaThis(self).AsValue(), ["change", arguments[0]], add: false)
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
                return new MediaList(Of(realm)._mediaListPrototype, query, text).AsValue();
            }
        );
    }

    private static MediaList MediaThis(JsValue self) =>
        self.ObjectOrNull as MediaList ?? throw JsException.Type("Illegal invocation");

    internal sealed class MediaList(JsObject prototype, MediaQueryList query, string text) : ListenerTarget(prototype)
    {
        // Whether it is among those a change is looked for, and what it answered last.
        public bool IsWatched { get; set; }

        public bool Matched { get; set; }

        public MediaQueryList Query { get; } = query;

        public string Text { get; } = text;

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.VisitReference(Text);
            // The parsed query, about.
            tracer.Add(32L * Text.Length);
        }
    }

    // The screen is known by the page's view alone: which screen the user has is nobody's business.
    private void AddScreen(JsObject global)
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface("Screen", p, null, null);
        var screen = new JsObject(p);
        foreach (string name in new[] { "width", "availWidth" })
            Getter(p, name, static (realm, _, _) => (int)Of(realm).Page.Media.ViewportWidth);
        foreach (string name in new[] { "height", "availHeight" })
            Getter(p, name, static (realm, _, _) => (int)Of(realm).Page.Media.ViewportHeight);
        foreach (string name in new[] { "availLeft", "availTop" })
            Getter(p, name, static (_, _, _) => 0);
        foreach (string name in new[] { "colorDepth", "pixelDepth" })
            Getter(p, name, static (_, _, _) => 24);
        Getter(p, "isExtended", static (_, _, _) => false);
        AddOrientation(p);
        Replaceable(global, "screen", Always(screen));
        foreach (string name in new[] { "screenX", "screenY", "screenLeft", "screenTop" })
            Replaceable(global, name, static (_, _, _) => 0);
    }

    // location: another address asks the host to leave the page, a fragment scrolls it.
    private void AddLocation(JsObject global)
    {
        var location = new JsObject(Realm.ObjectPrototype);
        location.Add(Realm.SymbolToStringTag, "Location", PropertyFlags.Configurable);
        Getter(location, "href", static (realm, _, _) => Of(realm).Href(), Navigate);
        Method(location, "assign", 1, Navigate);
        Method(
            location,
            "replace",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "replace", "Location");
                Of(realm).MoveLocation(Text(realm, arguments[0]), isReplacing: true);
                return JsValue.Undefined;
            }
        );
        Method(
            location,
            "reload",
            0,
            static (realm, _, _) =>
            {
                Of(realm).Page.Navigate("", NavigationMode.Reload);
                return JsValue.Undefined;
            }
        );
        // A file has no port and stays a file: setting these leads to the page itself, as in Chrome.
        Func<PageIdentity, string, string> itself = static (page, _) => page.Location;
        Func<PageIdentity, string, string> host = static (page, value) =>
            IsFile(page) ? $"file://{value.Split('/', '\\', '?', '#')[0]}{page.Own.Path}" : page.Location;
        Part("protocol", static page => page.Own.Scheme + ":", itself);
        Part("host", static page => page.Own.Host, host);
        Part("hostname", static page => page.Own.Hostname ?? "", host);
        Part("port", static page => page.Own.Port?.ToString(CultureInfo.InvariantCulture) ?? "", itself);
        Getter(location, "origin", static (realm, _, _) => Of(realm).Page.Identity.Own.Origin);
        Part(
            "pathname",
            static page => page.Own.Path,
            static (page, value) =>
                !IsFile(page)
                    ? page.Location
                    : $"file://{(value.StartsWith('/') ? "" : "/")}{EscapeHash(value).Replace("?", "%3F", StringComparison.Ordinal)}"
        );
        Part(
            "search",
            static page => page.Search is { Length: > 1 } search ? search : "",
            static (page, value) => $"{page.Location}?{EscapeHash(value.StartsWith('?') ? value[1..] : value)}"
        );
        Getter(
            location,
            "hash",
            static (realm, _, _) => Of(realm).Hash is { Length: > 1 } hash ? hash : "",
            static (realm, _, arguments) =>
            {
                string fragment = Fragment(Text(realm, Argument(arguments, 0)));
                DomBindings dom = Of(realm);
                if (fragment != (dom.Hash.Length == 0 ? "" : dom.Hash[1..]))
                    dom.MoveLocation("#" + fragment);
                return JsValue.Undefined;
            }
        );
        Method(location, "toString", 0, static (realm, _, _) => Of(realm).Href());
        Getter(global, "location", Always(location), Navigate);

        // A part of the address, whose setter leaves the page for the address with another one there.
        void Part(string name, Func<PageIdentity, string> read, Func<PageIdentity, string, string> offline) =>
            Getter(
                location,
                name,
                (realm, _, _) => read(Of(realm).Page.Identity),
                (realm, _, arguments) =>
                {
                    DomBindings dom = Of(realm);
                    string value = Text(realm, Argument(arguments, 0));
                    PageIdentity page = dom.Page.Identity;
                    if (!page.IsWeb)
                        dom.Page.Navigate(offline(page, value));
                    else if (WebAddress.Parse(dom.Href(), null)?.With(name, value) is { Scheme: "http" or "https" } changed)
                        dom.MoveLocation(changed.ToString());
                    return JsValue.Undefined;
                }
            );
    }

    private static JsValue Navigate(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        Of(realm).MoveLocation(Text(realm, Argument(arguments, 0)));
        return JsValue.Undefined;
    }

    private static string EscapeHash(string part) => part.Replace("#", "%23", StringComparison.Ordinal);

    private string Href() => Page.Identity.Address + Hash;

    // As the page's own until a base element names another.
    private string BaseUri() =>
        Page.Identity is var page && ReferenceEquals(page.BaseAddress, page.Own) ? Href() : page.BaseAddress.ToString();

    private static bool IsFile(PageIdentity page) => page.Own.Scheme == "file";
}
