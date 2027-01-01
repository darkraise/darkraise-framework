using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// MutationObserver (DOM §4.3): each change of a node asks the watches on it and, for a whole subtree, on its ancestors, and
// the observers hear of them in one microtask. Without a watch a change only finds the table of them empty.
internal sealed partial class DomBindings
{
    private const string MutationType = "MutationObserver";

    private const int WatchBytes = 2 * Heap.ObjectBytes;

    private readonly Dictionary<HtmlNode, List<MutationWatch>> _mutationWatches = new(ReferenceEqualityComparer.Instance);

    // The nodes that left a watched subtree, whose changes are heard until the observers are told.
    private readonly List<(HtmlNode Node, MutationWatch Watch)> _leftWatches = [];

    // The observers with records nobody took.
    private readonly List<DomMutationObserver> _toldOf = [];
    private readonly List<(DomMutationObserver Observer, bool KeepsOld)> _interested = [];
    private JsObject _mutationPrototype = null!;
    private JsObject _mutationRecordPrototype = null!;
    private DomList? _noNodes;
    private ChildChange? _change;
    private long _mutationObservers;
    private long _mutationCount;
    private bool _isTellingAsked;

    private void AddMutationObserver()
    {
        JsObject p = _mutationPrototype = new JsObject(Realm.ObjectPrototype);
        Interface(
            MutationType,
            p,
            null,
            static (realm, arguments, newTarget) =>
                new DomMutationObserver(
                    Realm.PrototypeFor(newTarget, Of(realm)._mutationPrototype),
                    ObserverCallback(arguments, MutationType),
                    ++Of(realm)._mutationObservers
                ).AsValue(),
            length: 1
        );
        _mutationRecordPrototype = EntryInterface(
            "MutationRecord",
            "type",
            "target",
            "addedNodes",
            "removedNodes",
            "previousSibling",
            "nextSibling",
            "attributeName",
            "attributeNamespace",
            "oldValue"
        );
        Method(
            p,
            "observe",
            1,
            static (realm, self, arguments) =>
            {
                DomMutationObserver observer = ObserverThis<DomMutationObserver>(self);
                HtmlNode target = NodeArgument(arguments, 0, "observe", MutationType);
                DomBindings dom = Of(realm).HomeOf(target);
                dom.Watch(target, dom.ReadWatch(observer, Argument(arguments, 1)));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "disconnect",
            0,
            static (realm, self, _) =>
            {
                DomMutationObserver observer = ObserverThis<DomMutationObserver>(self);
                foreach ((HtmlNode node, MutationWatch watch) in observer.Watches)
                    Of(realm).HomeOf(node).Unwatch(node, watch);
                observer.Watches.Clear();
                foreach (DomBindings dom in Of(realm).Kin)
                {
                    dom.DropLeft(watch => ReferenceEquals(watch.Observer, observer));
                    dom.TakeRecords(observer);
                }
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "takeRecords",
            0,
            static (realm, self, _) =>
                (Of(realm).TakeRecords(ObserverThis<DomMutationObserver>(self)) ?? new JsArray(realm.ArrayPrototype)).AsValue()
        );
    }

    private MutationWatch ReadWatch(DomMutationObserver observer, JsValue given)
    {
        const string Failed = $"Failed to execute 'observe' on '{MutationType}': ";
        JsObject? options = Options(given, $"{Failed}The provided value is not of type 'MutationObserverInit'.");
        HashSet<string>? filter = ReadFilter(options?.Get("attributeFilter") ?? JsValue.Undefined);
        bool? oldAttributes = Flag("attributeOldValue");
        bool? attributes = Flag("attributes");
        bool? characters = Flag("characterData");
        bool? oldCharacters = Flag("characterDataOldValue");
        var watch = new MutationWatch(observer)
        {
            Children = Flag("childList") ?? false,
            Subtree = Flag("subtree") ?? false,
            Attributes = attributes ?? (oldAttributes is not null || filter is not null),
            OldAttributes = oldAttributes ?? false,
            Filter = filter,
            Characters = characters ?? oldCharacters is not null,
            OldCharacters = oldCharacters ?? false,
        };
        if (watch.OldAttributes && !watch.Attributes)
            throw Refused("may only set 'attributeOldValue' to true when 'attributes' is true or not present.");
        if (filter is not null && !watch.Attributes)
            throw Refused("may only set 'attributeFilter' when 'attributes' is true or not present.");
        if (watch.OldCharacters && !watch.Characters)
            throw Refused("may only set 'characterDataOldValue' to true when 'characterData' is true or not present.");
        if (!watch.Children && !watch.Attributes && !watch.Characters)
            throw Refused("must set at least one of 'attributes', 'characterData', or 'childList' to true.");
        return watch;

        bool? Flag(string name) => options?.Get(name) is { IsUndefined: false } value ? Operations.ToBoolean(value) : null;

        static JsException Refused(string message) => JsException.Type($"{Failed}The options object {message}");
    }

    private HashSet<string>? ReadFilter(JsValue given)
    {
        if (given.IsUndefined)
            return null;
        if (given.ObjectOrNull is not { } list || list.Get(Realm.SymbolIterator).ObjectOrNull is not JsFunction iterate)
            throw JsException.Type(
                $"Failed to execute 'observe' on '{MutationType}': Failed to read the 'attributeFilter' property from 'MutationObserverInit': The provided value cannot be converted to a sequence."
            );
        var names = new HashSet<string>(StringComparer.Ordinal);
        IteratorRecord
            .From(Realm, given, iterate)
            .ForEach(value =>
            {
                Heap.Allocate(Heap.HeaderBytes);
                names.Add(Text(Realm, value));
            });
        return names;
    }

    private void Watch(HtmlNode node, MutationWatch watch)
    {
        Heap.Allocate(WatchBytes);
        if (watch.Observer.Watches.TryGetValue(node, out MutationWatch? known))
        {
            Unwatch(node, known);
            DropLeft(left => ReferenceEquals(left, known));
        }
        watch.Observer.Watches[node] = watch;
        AddWatch(node, watch);
    }

    private void AddWatch(HtmlNode node, MutationWatch watch)
    {
        if (!_mutationWatches.TryGetValue(node, out List<MutationWatch>? watches))
            _mutationWatches.Add(node, watches = []);
        watches.Add(watch);
    }

    private void Unwatch(HtmlNode node, MutationWatch watch)
    {
        if (!_mutationWatches.TryGetValue(node, out List<MutationWatch>? watches))
            return;
        Heap.Step(1 + watches.Count / 16);
        watches.Remove(watch);
        if (watches.Count == 0)
            _mutationWatches.Remove(node);
    }

    private void DropLeft(Predicate<MutationWatch> which)
    {
        Heap.Step(_leftWatches.Count / 4);
        _leftWatches.RemoveAll(left =>
        {
            if (!which(left.Watch))
                return false;
            Unwatch(left.Node, left.Watch);
            return true;
        });
    }

    // What a change tells: the nodes that came and went, between which siblings.
    private readonly record struct MutationDetails(
        string Type,
        HtmlNode Target,
        List<HtmlNode>? Added = null,
        List<HtmlNode>? Removed = null,
        HtmlNode? Previous = null,
        HtmlNode? Next = null,
        string? Attribute = null,
        string? OldValue = null
    );

    private void TellAttribute(HtmlElement element, string name, string? oldValue)
    {
        if (_mutationWatches.Count > 0)
            Tell(new MutationDetails("attributes", element, Attribute: name, OldValue: oldValue));
    }

    private void TellCharacters(HtmlNode node, string? oldValue)
    {
        if (_mutationWatches.Count > 0 && node is HtmlTextNode or HtmlComment)
            Tell(new MutationDetails("characterData", node, OldValue: oldValue));
    }

    private void TellInserted(HtmlNode parent, HtmlNode child)
    {
        if (_mutationWatches.Count == 0)
            return;
        if (_change is { } change && change.TakesInserted(parent, child))
            return;
        Tell(new MutationDetails("childList", parent, Added: [child], Previous: child.PreviousSibling, Next: child.NextSibling));
    }

    private void TellRemoved(HtmlNode parent, HtmlNode child, HtmlNode? previous)
    {
        if (_mutationWatches.Count == 0)
            return;
        // What the removed subtree does until the observers are told is heard as if it had stayed.
        for (HtmlNode? node = parent; node is not null; node = node.ParentNode)
        {
            Heap.Step();
            if (!_mutationWatches.TryGetValue(node, out List<MutationWatch>? watches))
                continue;
            Heap.Step(watches.Count);
            foreach (MutationWatch watch in watches)
            {
                if (!watch.Subtree || IsWatching(child, watch))
                    continue;
                Heap.Allocate(WatchBytes);
                _leftWatches.Add((child, watch));
                AddWatch(child, watch);
                AskTelling();
            }
        }
        if (_change is { } change && change.TakesRemoved(parent, child))
            return;
        HtmlNode? next = previous is null ? parent.FirstChild : previous.NextSibling;
        Tell(new MutationDetails("childList", parent, Removed: [child], Previous: previous, Next: next));
    }

    private bool IsWatching(HtmlNode node, MutationWatch watch)
    {
        if (!_mutationWatches.TryGetValue(node, out List<MutationWatch>? watches))
            return false;
        Heap.Step(1 + watches.Count / 16);
        return watches.Contains(watch);
    }

    private void Tell(in MutationDetails change)
    {
        long count = ++_mutationCount;
        _interested.Clear();
        for (HtmlNode? node = change.Target; node is not null; node = node.ParentNode)
        {
            Heap.Step();
            if (!_mutationWatches.TryGetValue(node, out List<MutationWatch>? watches))
                continue;
            Heap.Step(watches.Count);
            foreach (MutationWatch watch in watches)
            {
                if (!watch.Subtree && !ReferenceEquals(node, change.Target) || !watch.Hears(change.Type, change.Attribute))
                    continue;
                bool keepsOld = change.Type switch
                {
                    "attributes" => watch.OldAttributes,
                    "characterData" => watch.OldCharacters,
                    _ => false,
                };
                DomMutationObserver observer = watch.Observer;
                if (observer.LastChange != count)
                {
                    observer.LastChange = count;
                    observer.Interest = _interested.Count;
                    _interested.Add((observer, keepsOld));
                }
                else if (keepsOld)
                    _interested[observer.Interest] = (observer, true);
            }
        }
        if (_interested.Count == 0)
            return;
        JsValue target = Wrap(change.Target);
        JsValue added = Nodes(change.Added);
        JsValue removed = Nodes(change.Removed);
        JsValue previous = Wrap(change.Previous);
        JsValue next = Wrap(change.Next);
        foreach ((DomMutationObserver observer, bool keepsOld) in _interested)
        {
            var record = new DomEntry(
                _mutationRecordPrototype,
                [
                    change.Type,
                    target,
                    added,
                    removed,
                    previous,
                    next,
                    change.Attribute is { } name ? name : JsValue.Null,
                    JsValue.Null,
                    keepsOld && change.OldValue is { } old ? old : JsValue.Null,
                ]
            );
            if (observer.Records is null)
            {
                observer.Records = new JsArray(Realm.ArrayPrototype);
                Heap.Allocate(IntPtr.Size);
                _toldOf.Add(observer);
            }
            observer.Records.Append(record.AsValue());
        }
        AskTelling();
    }

    private JsValue Nodes(List<HtmlNode>? nodes) =>
        nodes is { Count: > 0 }
            ? DomList.Static(NodeListPrototype, this, nodes).AsValue()
            : (_noNodes ??= DomList.Static(NodeListPrototype, this, [])).AsValue();

    private void AskTelling()
    {
        if (_isTellingAsked)
            return;
        Realm.Enqueue(new MutationJob(this));
        _isTellingAsked = true;
    }

    private JsArray? TakeRecords(DomMutationObserver observer)
    {
        if (observer.Records is not { } records)
            return null;
        observer.Records = null;
        Heap.Step(1 + _toldOf.Count / 16);
        _toldOf.Remove(observer);
        return records;
    }

    private void TellObservers()
    {
        _isTellingAsked = false;
        Heap.Step(_leftWatches.Count + _toldOf.Count);
        foreach ((HtmlNode node, MutationWatch watch) in _leftWatches)
            Unwatch(node, watch);
        _leftWatches.Clear();
        DomMutationObserver[] observers = [.. _toldOf.OrderBy(observer => observer.Order)];
        Heap.Allocate((long)observers.Length * IntPtr.Size);
        foreach (DomMutationObserver observer in observers)
        {
            if (TakeRecords(observer) is not { } records)
                continue;
            try
            {
                observer.Callback.Call(observer.AsValue(), [records.AsValue(), observer.AsValue()]);
            }
            catch (JsException e)
            {
                Failed(Engine.ErrorOf(e));
            }
        }
        TellSlots();
    }

    private void TraceMutations(HeapTracer tracer)
    {
        tracer.Visit(_noNodes);
        tracer.Add((long)(_leftWatches.Count + _toldOf.Capacity) * WatchBytes);
        foreach ((HtmlNode node, List<MutationWatch> watches) in _mutationWatches)
        {
            tracer.Add(WatchBytes);
            TraceTree(tracer, node);
            foreach (MutationWatch watch in watches)
                tracer.Visit(watch.Observer);
        }
        foreach (DomMutationObserver observer in _toldOf)
            tracer.Visit(observer);
    }

    // Children put in or taken out by one call, which observers hear of as one change; null while nobody watches.
    private ChangeScope BeginChange(HtmlNode parent, HtmlNode? node, HtmlNode? previous, HtmlNode? next)
    {
        if (_mutationWatches.Count > 0)
            _change = new ChildChange(this, parent, node as HtmlDocumentFragment, previous, next);
        return new ChangeScope(_mutationWatches.Count > 0 ? _change : null);
    }

    private readonly ref struct ChangeScope(ChildChange? change)
    {
        public void EndRemoval() => change?.EndRemoval();

        public void Dispose() => change?.End();
    }

    private sealed class ChildChange(
        DomBindings dom,
        HtmlNode parent,
        HtmlDocumentFragment? fragment,
        HtmlNode? previous,
        HtmlNode? next
    )
    {
        private readonly List<HtmlNode> _added = [];
        private readonly List<HtmlNode> _removed = [];
        private readonly List<HtmlNode> _moved = [];
        private bool _isRemoving = true;

        // From here on a child that leaves does so to be put in.
        public void EndRemoval() => _isRemoving = false;

        public bool TakesInserted(HtmlNode to, HtmlNode child)
        {
            if (!ReferenceEquals(to, parent))
                return false;
            Heap.Allocate(IntPtr.Size);
            _added.Add(child);
            return true;
        }

        public bool TakesRemoved(HtmlNode from, HtmlNode child)
        {
            List<HtmlNode>? nodes =
                ReferenceEquals(from, fragment) ? _moved
                : _isRemoving && ReferenceEquals(from, parent) ? _removed
                : null;
            if (nodes is null)
                return false;
            Heap.Allocate(IntPtr.Size);
            nodes.Add(child);
            return true;
        }

        public void End()
        {
            dom._change = null;
            if (_moved.Count > 0)
                dom.Tell(new MutationDetails("childList", fragment!, Removed: _moved));
            if (_added.Count == 0 && _removed.Count == 0)
                return;
            // All of a parent's children are taken out from the last one on.
            _removed.Reverse();
            dom.Tell(new MutationDetails("childList", parent, _added, _removed, previous, next));
        }
    }

    private sealed class MutationJob(DomBindings dom) : Microtask(Heap.ObjectBytes)
    {
        public override void Run(Realm realm) => dom.TellObservers();

        internal override void Trace(HeapTracer tracer) => tracer.Add(Heap.ObjectBytes);
    }
}

/// <summary>What an observer asked to hear of a node, and of its subtree.</summary>
internal sealed class MutationWatch(DomMutationObserver observer)
{
    public DomMutationObserver Observer { get; } = observer;

    public bool Children { get; init; }

    public bool Subtree { get; init; }

    public bool Attributes { get; init; }

    public bool OldAttributes { get; init; }

    public HashSet<string>? Filter { get; init; }

    public bool Characters { get; init; }

    public bool OldCharacters { get; init; }

    public bool Hears(string type, string? attribute) =>
        type switch
        {
            "attributes" => Attributes && (Filter is null || Filter.Contains(attribute!)),
            "characterData" => Characters,
            _ => Children,
        };
}

/// <summary>A script's MutationObserver: its callback, the nodes it watches and the records it was not told of yet.</summary>
internal sealed class DomMutationObserver(JsObject prototype, JsFunction callback, long order) : JsObject(prototype)
{
    public JsFunction Callback { get; } = callback;

    // Observers are told in the order they were made.
    public long Order { get; } = order;

    public Dictionary<HtmlNode, MutationWatch> Watches { get; } = new(ReferenceEqualityComparer.Instance);

    public JsArray? Records { get; set; }

    // The change that last asked this observer, and its place among those interested in it.
    public long LastChange { get; set; }

    public int Interest { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Callback);
        tracer.Visit(Records);
        foreach ((HtmlNode node, MutationWatch watch) in Watches)
        {
            tracer.Add(2 * Heap.ObjectBytes);
            DomBindings.TraceTree(tracer, node);
            if (watch.Filter is null)
                continue;
            foreach (string name in watch.Filter)
            {
                tracer.Add(Heap.HeaderBytes);
                tracer.VisitReference(name);
            }
        }
    }
}
