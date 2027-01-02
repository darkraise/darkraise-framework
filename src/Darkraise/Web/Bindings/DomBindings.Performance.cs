using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// performance (High Resolution Time, Performance Timeline, User Timing 3) with the entries of the page itself and of the scripts'
// marks; those of its files and of what was painted are left out. Times count from the start of the page's scripts, as now() does.
internal sealed partial class DomBindings
{
    // More marks than a page makes to be read; the oldest are forgotten.
    private const int MaxMarks = 10_000;

    private readonly List<DomPerformanceEntry> _marks = [];
    private readonly PageTimes _times = new();
    private JsObject? _performance;
    private DomPerformanceEntry? _pageEntry;
    private JsObject _navigationTimingPrototype = null!;
    private JsObject _markPrototype = null!;
    private JsObject _measurePrototype = null!;
    private double _timeOrigin;

    // When the page came to each stage of its load; 0 before.
    private sealed class PageTimes
    {
        public double Interactive { get; set; }

        public double ContentStart { get; set; }

        public double ContentEnd { get; set; }

        public double Complete { get; set; }

        public double LoadStart { get; set; }

        public double LoadEnd { get; set; }
    }

    private double Time => Milliseconds(Page.Now);

    private void AddPerformance(JsObject global)
    {
        _timeOrigin = Math.Floor((Realm.WallClock() - DateTimeOffset.UnixEpoch).TotalMilliseconds * 10) / 10;
        AddEntries();
        AddPerformanceObserver();
        var p = new JsObject(EventTargetPrototype);
        Interface("Performance", p, (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!, null);
        _performance = new ListenerTarget(p);
        Method(p, "now", 0, static (realm, _, _) => Of(realm).Time);
        Getter(p, "timeOrigin", static (realm, _, _) => Of(realm)._timeOrigin);
        Method(p, "getEntries", 0, static (realm, _, _) => Of(realm).Entries(static _ => true));
        Method(
            p,
            "getEntriesByType",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "getEntriesByType", "Performance");
                string type = Text(realm, arguments[0]);
                return Of(realm).Entries(entry => entry.EntryType == type);
            }
        );
        Method(
            p,
            "getEntriesByName",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "getEntriesByName", "Performance");
                string name = Text(realm, arguments[0]);
                string? type = Argument(arguments, 1).IsUndefined ? null : Text(realm, arguments[1]);
                return Of(realm).Entries(entry => entry.Name == name && (type is null || entry.EntryType == type));
            }
        );
        Method(p, "mark", 1, static (realm, _, arguments) => Of(realm).NewMark(arguments).AsValue());
        Method(p, "measure", 1, static (realm, _, arguments) => Of(realm).NewMeasure(arguments).AsValue());
        Method(p, "clearMarks", 0, static (realm, _, arguments) => Of(realm).Forget("mark", arguments));
        Method(p, "clearMeasures", 0, static (realm, _, arguments) => Of(realm).Forget("measure", arguments));
        foreach (string name in new[] { "clearResourceTimings", "setResourceTimingBufferSize" })
            Method(p, name, 0, static (_, _, _) => JsValue.Undefined);
        Method(
            p,
            "toJSON",
            0,
            static (realm, _, _) =>
            {
                var json = new JsObject(realm.ObjectPrototype);
                json.Add("timeOrigin", Of(realm)._timeOrigin, PropertyFlags.Default);
                return json.AsValue();
            }
        );
        global.Add("performance", _performance.AsValue(), PropertyFlags.Default);
        AddOldTiming(p);
    }

    // PerformanceTiming and PerformanceNavigation, which older pages read: moments since 1970, 0 for what did not happen yet.
    private void AddOldTiming(JsObject performance)
    {
        var timing = new JsObject(Realm.ObjectPrototype);
        foreach ((string name, Func<PageTimes, double> time) in NavigationTimes)
            Getter(
                timing,
                name,
                (realm, _, _) =>
                    time(Of(realm)._times) is > 0 and var at ? Math.Floor(Of(realm)._timeOrigin + at)
                    : StartsLater.Contains(name) ? 0
                    : Math.Floor(Of(realm)._timeOrigin)
            );
        Getter(timing, "navigationStart", static (realm, _, _) => Math.Floor(Of(realm)._timeOrigin));
        performance.Add("timing", timing.AsValue(), PropertyFlags.Enumerable);
        var navigation = new JsObject(Realm.ObjectPrototype);
        navigation.Add("type", 0, PropertyFlags.Enumerable);
        navigation.Add("redirectCount", 0, PropertyFlags.Enumerable);
        performance.Add("navigation", navigation.AsValue(), PropertyFlags.Enumerable);
    }

    // The page was there when its scripts began, so what is before that is at 0.
    private static readonly (string Name, Func<PageTimes, double> Time)[] NavigationTimes =
    [
        ("fetchStart", static _ => 0),
        ("domainLookupStart", static _ => 0),
        ("domainLookupEnd", static _ => 0),
        ("connectStart", static _ => 0),
        ("connectEnd", static _ => 0),
        ("requestStart", static _ => 0),
        ("responseStart", static _ => 0),
        ("responseEnd", static _ => 0),
        ("domInteractive", static times => times.Interactive),
        ("domContentLoadedEventStart", static times => times.ContentStart),
        ("domContentLoadedEventEnd", static times => times.ContentEnd),
        ("domComplete", static times => times.Complete),
        ("loadEventStart", static times => times.LoadStart),
        ("loadEventEnd", static times => times.LoadEnd),
    ];

    private static readonly HashSet<string> StartsLater =
    [
        "domInteractive",
        "domContentLoadedEventStart",
        "domContentLoadedEventEnd",
        "domComplete",
        "loadEventStart",
        "loadEventEnd",
    ];

    private void AddEntries()
    {
        var p = new JsObject(Realm.ObjectPrototype);
        NativeFunction entry = Interface("PerformanceEntry", p, null, null);
        Getter(p, "name", static (_, self, _) => EntryThis(self).Name);
        Getter(p, "entryType", static (_, self, _) => EntryThis(self).EntryType);
        Getter(p, "startTime", static (_, self, _) => EntryThis(self).Start);
        Getter(
            p,
            "duration",
            static (realm, self, _) => EntryThis(self) is { IsPage: false } own ? own.Duration : Of(realm)._times.LoadEnd
        );
        Method(
            p,
            "toJSON",
            0,
            static (realm, self, _) =>
            {
                DomPerformanceEntry entry = EntryThis(self);
                var json = new JsObject(realm.ObjectPrototype);
                foreach (string name in (ReadOnlySpan<string>)["name", "entryType", "startTime", "duration"])
                    json.Add(name, entry.Get(name), PropertyFlags.Default);
                if (entry.IsPage)
                    foreach (string name in NavigationTimes.Select(static time => time.Name))
                        json.Add(name, entry.Get(name), PropertyFlags.Default);
                return json.AsValue();
            }
        );
        _navigationTimingPrototype = new JsObject(p);
        Interface("PerformanceNavigationTiming", _navigationTimingPrototype, entry, null);
        foreach ((string name, Func<PageTimes, double> time) in NavigationTimes)
            Getter(_navigationTimingPrototype, name, (realm, _, _) => time(Of(realm)._times));
        Getter(_navigationTimingPrototype, "type", static (_, _, _) => "navigate");
        Getter(_navigationTimingPrototype, "initiatorType", static (_, _, _) => "navigation");
        foreach (string name in new[] { "redirectCount", "redirectStart", "redirectEnd", "unloadEventStart", "unloadEventEnd" })
            Getter(_navigationTimingPrototype, name, static (_, _, _) => 0);
        _markPrototype = new JsObject(p);
        Interface(
            "PerformanceMark",
            _markPrototype,
            entry,
            static (realm, arguments, _) => Of(realm).NewMark(arguments, isKept: false).AsValue()
        );
        _measurePrototype = new JsObject(p);
        Interface("PerformanceMeasure", _measurePrototype, entry, null);
        foreach (JsObject made in new[] { _markPrototype, _measurePrototype })
            Getter(made, "detail", static (_, self, _) => EntryThis(self).Detail);
    }

    private static DomPerformanceEntry EntryThis(JsValue self) =>
        self.ObjectOrNull as DomPerformanceEntry ?? throw JsException.Type("Illegal invocation");

    private JsValue Entries(Func<DomPerformanceEntry, bool> wanted) =>
        new JsArray(Realm.ArrayPrototype, EntriesOf(wanted)).AsValue();

    private JsValue[] EntriesOf(Func<DomPerformanceEntry, bool> wanted)
    {
        Heap.Step(_marks.Count);
        return
        [
            .. _marks
                .Append(PageEntry)
                .Where(wanted)
                .OrderBy(static entry => entry.Start)
                .Select(static entry => entry.AsValue()),
        ];
    }

    private DomPerformanceEntry PageEntry =>
        _pageEntry ??= new DomPerformanceEntry(_navigationTimingPrototype, Page.Identity.Address, "navigation", 0, 0)
        {
            IsPage = true,
        };

    private DomPerformanceEntry NewMark(ReadOnlySpan<JsValue> arguments, bool isKept = true)
    {
        RequireArguments(arguments, 1, "mark", "Performance");
        string name = Text(Realm, arguments[0]);
        JsObject? options = Argument(arguments, 1).ObjectOrNull;
        double start = options?.Get("startTime") is { IsUndefined: false } at ? Operations.ToNumber(Realm, at) : Time;
        if (!(start >= 0))
            throw JsException.Type(
                $"Failed to execute 'mark' on 'Performance': '{RuntimeIssues.Cut(name)}' cannot have a negative start time."
            );
        return Kept(new DomPerformanceEntry(_markPrototype, name, "mark", start, 0) { Detail = DetailOf(options) }, isKept);
    }

    // User Timing 3 §3.1.3: from a mark or a moment to another, given one by one or as an object.
    private DomPerformanceEntry NewMeasure(ReadOnlySpan<JsValue> arguments)
    {
        RequireArguments(arguments, 1, "measure", "Performance");
        string name = Text(Realm, arguments[0]);
        JsValue from = Argument(arguments, 1);
        JsValue to = Argument(arguments, 2);
        JsValue length = JsValue.Undefined;
        JsObject? options = from.ObjectOrNull;
        if (options is not null)
            (from, to, length) = (options.Get("start"), options.Get("end"), options.Get("duration"));
        double? lasts = length.IsUndefined ? null : Operations.ToNumber(Realm, length);
        double end =
            !to.IsUndefined ? MomentOf(to)
            : lasts is { } after && !from.IsUndefined ? MomentOf(from) + after
            : Time;
        double start =
            !from.IsUndefined ? MomentOf(from)
            : lasts is { } before && !to.IsUndefined ? end - before
            : 0;
        return Kept(
            new DomPerformanceEntry(_measurePrototype, name, "measure", start, end - start) { Detail = DetailOf(options) },
            isKept: true
        );
    }

    private double MomentOf(JsValue value)
    {
        if (value.IsNumber)
            return value.AsNumber();
        string name = Text(Realm, value);
        if (_marks.FindLast(entry => entry.EntryType == "mark" && entry.Name == name) is { } mark)
            return mark.Start;
        foreach ((string known, Func<PageTimes, double> time) in NavigationTimes)
            if (known == name)
                return time(_times);
        return name == "navigationStart"
            ? 0
            : throw Realm.DomException(
                "SyntaxError",
                $"Failed to execute 'measure' on 'Performance': The mark '{RuntimeIssues.Cut(name)}' does not exist."
            );
    }

    private JsValue DetailOf(JsObject? options) =>
        options?.Get("detail") is { IsUndefined: false, IsNull: false } detail
            ? Realm.FromData(Realm.ToData(detail, "Failed to execute 'mark' on 'Performance': "))
            : JsValue.Null;

    private DomPerformanceEntry Kept(DomPerformanceEntry entry, bool isKept)
    {
        if (!isKept)
            return entry;
        if (_marks.Count == MaxMarks)
            _marks.RemoveRange(0, MaxMarks / 2);
        _marks.Add(entry);
        ObserveEntry(entry);
        return entry;
    }

    private JsValue Forget(string type, ReadOnlySpan<JsValue> arguments)
    {
        string? name = Argument(arguments, 0).IsUndefined ? null : Text(Realm, arguments[0]);
        Heap.Step(_marks.Count);
        _marks.RemoveAll(entry => entry.EntryType == type && (name is null || entry.Name == name));
        return JsValue.Undefined;
    }

    private void TracePerformance(HeapTracer tracer)
    {
        tracer.Visit(_performance);
        tracer.Visit(_pageEntry);
        foreach (DomPerformanceEntry entry in _marks)
            tracer.Visit(entry);
    }
}

/// <summary>An entry of the performance timeline: the page's own, or one that a script made.</summary>
internal sealed class DomPerformanceEntry : JsObject
{
    public DomPerformanceEntry(JsObject prototype, string name, string type, double start, double duration)
        : base(prototype)
    {
        Heap.Allocate(Heap.StringBytes(name.Length) + 2 * Heap.ValueBytes);
        (Name, EntryType, Start, Duration) = (name, type, start, duration);
    }

    public string Name { get; }

    public string EntryType { get; }

    public double Start { get; }

    public double Duration { get; }

    public JsValue Detail { get; init; } = JsValue.Null;

    /// <summary>Whether it is the page's load, whose times change until it has ended.</summary>
    public bool IsPage { get; init; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(Name);
        tracer.Add(2 * Heap.ValueBytes);
        tracer.Visit(Detail);
    }
}
