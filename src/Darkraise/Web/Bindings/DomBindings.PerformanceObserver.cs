using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// PerformanceObserver (Performance Timeline §4) for the entries there are: marks, measures and the page's load.
internal sealed partial class DomBindings
{
    private static readonly string[] ObservedEntries = ["mark", "measure", "navigation"];

    private readonly List<DomTimeObserver> _timing = [];
    private bool _tellsTimes;

    private void AddPerformanceObserver()
    {
        const string Type = "PerformanceObserver";
        var lists = new JsObject(Realm.ObjectPrototype);
        Interface("PerformanceObserverEntryList", lists, null, null);
        Method(lists, "getEntries", 0, static (_, self, _) => ListOf(self, static _ => true));
        Method(
            lists,
            "getEntriesByType",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "getEntriesByType", "PerformanceObserverEntryList");
                string type = Text(realm, arguments[0]);
                return ListOf(self, entry => entry.EntryType == type);
            }
        );
        Method(
            lists,
            "getEntriesByName",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "getEntriesByName", "PerformanceObserverEntryList");
                string name = Text(realm, arguments[0]);
                string? type = Argument(arguments, 1).IsUndefined ? null : Text(realm, arguments[1]);
                return ListOf(self, entry => entry.Name == name && (type is null || entry.EntryType == type));
            }
        );

        var p = new JsObject(Realm.ObjectPrototype);
        NativeFunction constructor = Interface(
            Type,
            p,
            null,
            (_, arguments, newTarget) =>
                new DomTimeObserver(Realm.PrototypeFor(newTarget, p), ObserverCallback(arguments, Type), lists).AsValue(),
            length: 1
        );
        var types = new JsArray(Realm.ArrayPrototype, [.. ObservedEntries.Select(static type => (JsValue)type)]);
        types.Restrict(freeze: true);
        constructor.Add("supportedEntryTypes", types.AsValue(), PropertyFlags.Enumerable);
        Method(
            p,
            "observe",
            0,
            static (realm, self, arguments) =>
            {
                Of(realm).ObserveTimes(Receiver<DomTimeObserver>(self), Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "disconnect",
            0,
            static (realm, self, _) =>
            {
                DomTimeObserver observer = Receiver<DomTimeObserver>(self);
                Heap.Step(1 + Of(realm)._timing.Count / 16);
                Of(realm)._timing.Remove(observer);
                observer.Stop();
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "takeRecords",
            0,
            static (realm, self, _) =>
                new JsArray(
                    realm.ArrayPrototype,
                    [.. Receiver<DomTimeObserver>(self).Take().Select(static entry => entry.AsValue())]
                ).AsValue()
        );
    }

    private static JsValue ListOf(JsValue self, Func<DomPerformanceEntry, bool> wanted)
    {
        DomTimeList list = Receiver<DomTimeList>(self);
        Heap.Step(1 + list.Entries.Length);
        return new JsArray(
            Of(list.Realm).Realm.ArrayPrototype,
            [.. list.Entries.Where(wanted).Select(static entry => entry.AsValue())]
        ).AsValue();
    }

    private void ObserveTimes(DomTimeObserver observer, JsValue given)
    {
        const string Doing = "Failed to execute 'observe' on 'PerformanceObserver': ";
        JsObject? options = Options(given, Doing + "The provided value is not of type 'PerformanceObserverInit'.");
        JsValue many = options?.Get("entryTypes") ?? JsValue.Undefined;
        JsValue one = options?.Get("type") ?? JsValue.Undefined;
        if (many.IsUndefined && one.IsUndefined)
            throw JsException.Type(Doing + "An observe() call must include either entryTypes or type arguments.");
        if (!many.IsUndefined && !one.IsUndefined)
            throw JsException.Type(Doing + "An observe() call must not include both entryTypes and type arguments.");
        bool isOne = many.IsUndefined;
        if (observer.TakesOne is { } before && before != isOne)
            throw Realm.DomException(
                "InvalidModificationError",
                Doing
                    + (
                        isOne
                            ? "This observer has performed observe({entryTypes:...}, therefore it cannot perform observe({type:...})"
                            : "This PerformanceObserver has performed observe({type:...}, therefore it cannot perform observe({entryTypes:...})"
                    )
            );
        observer.TakesOne = isOne;
        var types = new List<string>();
        if (isOne)
            types.Add(Text(Realm, one));
        else if (many.ObjectOrNull?.Get(Realm.SymbolIterator).ObjectOrNull is JsFunction iterate)
            IteratorRecord
                .From(Realm, many, iterate)
                .ForEach(value =>
                {
                    Heap.Allocate(IntPtr.Size);
                    types.Add(Text(Realm, value));
                });
        else
            throw JsException.Type(Doing + "The provided value cannot be converted to a sequence.");
        if (!types.Exists(ObservedEntries.Contains))
            return;
        if (!isOne)
            observer.Types.Clear();
        observer.Types.UnionWith(types.Where(ObservedEntries.Contains));
        Heap.Step(1 + _timing.Count / 16);
        if (!_timing.Contains(observer))
        {
            Heap.Allocate(IntPtr.Size);
            _timing.Add(observer);
        }
        if (!isOne || !Operations.ToBoolean(options!.Get("buffered")))
            return;
        foreach (JsValue entry in EntriesOf(one => one.EntryType == types[0] && (!one.IsPage || _times.LoadEnd > 0)))
            observer.Add((DomPerformanceEntry)entry.ObjectOrNull!);
        TellTimes();
    }

    private void ObserveEntry(DomPerformanceEntry entry)
    {
        if (_timing.Count == 0)
            return;
        Heap.Step(_timing.Count);
        foreach (DomTimeObserver observer in _timing)
            if (observer.Types.Contains(entry.EntryType))
                observer.Add(entry);
        TellTimes();
    }

    private void TellTimes()
    {
        if (_tellsTimes || !_timing.Exists(static observer => observer.HasEntries))
            return;
        _tellsTimes = true;
        QueueTask(() =>
        {
            _tellsTimes = false;
            foreach (DomTimeObserver observer in _timing.ToArray())
            {
                if (!observer.HasEntries || !IsRunnable)
                    continue;
                ScriptResult result = Engine.RunTask(() =>
                {
                    var list = new DomTimeList(observer.Lists, Realm, observer.Take());
                    var told = new JsObject(Realm.ObjectPrototype);
                    told.Add("droppedEntriesCount", 0, PropertyFlags.Default);
                    return observer.Callback.Call(observer.AsValue(), [list.AsValue(), observer.AsValue(), told.AsValue()]);
                });
                if (result.Error is { } error)
                    Failed(error);
                Checkpoint();
            }
        });
    }
}

internal sealed class DomTimeObserver(JsObject prototype, JsFunction callback, JsObject lists) : JsObject(prototype)
{
    private List<DomPerformanceEntry> _entries = [];

    public JsFunction Callback { get; } = callback;

    /// <summary>Gets the prototype of the lists that the callback is given.</summary>
    public JsObject Lists { get; } = lists;

    public HashSet<string> Types { get; } = [];

    /// <summary>Gets or sets whether it is told its types one by one; null before the first.</summary>
    public bool? TakesOne { get; set; }

    public bool HasEntries => _entries.Count > 0;

    public void Add(DomPerformanceEntry entry)
    {
        Heap.Allocate(IntPtr.Size);
        _entries.Add(entry);
    }

    public DomPerformanceEntry[] Take()
    {
        DomPerformanceEntry[] entries = [.. _entries.OrderBy(static entry => entry.Start)];
        _entries = [];
        return entries;
    }

    public void Stop()
    {
        _entries = [];
        Types.Clear();
        TakesOne = null;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Callback);
        tracer.Visit(Lists);
        tracer.Add((long)_entries.Count * IntPtr.Size);
        foreach (DomPerformanceEntry entry in _entries)
            tracer.Visit(entry);
    }
}

internal sealed class DomTimeList(JsObject prototype, Realm realm, DomPerformanceEntry[] entries) : JsObject(prototype)
{
    public Realm Realm { get; } = realm;

    public DomPerformanceEntry[] Entries { get; } = entries;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((long)Entries.Length * IntPtr.Size);
        foreach (DomPerformanceEntry entry in Entries)
            tracer.Visit(entry);
    }
}
