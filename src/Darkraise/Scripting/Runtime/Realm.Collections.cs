using System.Runtime.CompilerServices;

namespace Darkraise.Scripting.Runtime;

// Map, Set and WeakMap.
internal sealed partial class Realm
{
    private JsObject? _mapPrototype;
    private JsObject? _setPrototype;
    private JsObject? _weakMapPrototype;
    private JsObject? _mapIteratorPrototype;
    private JsObject? _setIteratorPrototype;
    private NativeFunction? _mapSet;
    private NativeFunction? _setAdd;
    private NativeFunction? _weakMapSet;

    private void AddCollections()
    {
        _mapPrototype = new JsObject(ObjectPrototype);
        _setPrototype = new JsObject(ObjectPrototype);
        _weakMapPrototype = new JsObject(ObjectPrototype);
        _mapIteratorPrototype = new JsObject(IteratorPrototype);
        _setIteratorPrototype = new JsObject(IteratorPrototype);
        AddIteratorPrototype(_mapIteratorPrototype, "Map Iterator");
        AddIteratorPrototype(_setIteratorPrototype, "Set Iterator");

        NativeFunction map = Constructor(
            "Map",
            0,
            _mapPrototype,
            static (_, _, _) => throw JsException.Type("Constructor Map requires 'new'"),
            static (realm, arguments, newTarget) =>
            {
                var created = new JsMap(PrototypeFor(newTarget, realm._mapPrototype!), withValues: true);
                realm.FillCollection(created, Argument(arguments, 0), "set", realm._mapSet!, pairs: true);
                return created.AsValue();
            }
        );
        Accessor(map, SymbolSpecies, "[Symbol.species]", static (_, self, _) => self);
        Method(map, "groupBy", 2, MapGroupBy);
        CollectionMethod(_mapPrototype, "Map", "clear", 0, static (_, table, self, _) => Clear(table));
        CollectionMethod(
            _mapPrototype,
            "Map",
            "delete",
            1,
            static (_, table, _, arguments) => table.Delete(Argument(arguments, 0))
        );
        NativeFunction mapEntries = CollectionMethod(
            _mapPrototype,
            "Map",
            "entries",
            0,
            static (realm, table, _, _) => new TableIterator(realm._mapIteratorPrototype!, table, IterationKind.Entries).AsValue()
        );
        CollectionMethod(
            _mapPrototype,
            "Map",
            "forEach",
            1,
            static (realm, table, self, arguments) => ForEachEntry(table, self, arguments)
        );
        CollectionMethod(_mapPrototype, "Map", "get", 1, static (_, table, _, arguments) => table.Get(Argument(arguments, 0)));
        CollectionMethod(_mapPrototype, "Map", "has", 1, static (_, table, _, arguments) => table.Has(Argument(arguments, 0)));
        CollectionMethod(
            _mapPrototype,
            "Map",
            "keys",
            0,
            static (realm, table, _, _) => new TableIterator(realm._mapIteratorPrototype!, table, IterationKind.Keys).AsValue()
        );
        _mapSet = CollectionMethod(
            _mapPrototype,
            "Map",
            "set",
            2,
            static (_, table, self, arguments) =>
            {
                table.Set(Argument(arguments, 0), Argument(arguments, 1));
                return self;
            }
        );
        CollectionAccessor(_mapPrototype, "Map", "size");
        CollectionMethod(
            _mapPrototype,
            "Map",
            "values",
            0,
            static (realm, table, _, _) => new TableIterator(realm._mapIteratorPrototype!, table, IterationKind.Values).AsValue()
        );
        _mapPrototype.Add(SymbolIterator, mapEntries.AsValue(), PropertyFlags.Hidden);
        _mapPrototype.Add(SymbolToStringTag, "Map", PropertyFlags.Configurable);

        NativeFunction set = Constructor(
            "Set",
            0,
            _setPrototype,
            static (_, _, _) => throw JsException.Type("Constructor Set requires 'new'"),
            static (realm, arguments, newTarget) =>
            {
                var created = new JsMap(PrototypeFor(newTarget, realm._setPrototype!), withValues: false);
                realm.FillCollection(created, Argument(arguments, 0), "add", realm._setAdd!, pairs: false);
                return created.AsValue();
            }
        );
        Accessor(set, SymbolSpecies, "[Symbol.species]", static (_, self, _) => self);
        _setAdd = CollectionMethod(
            _setPrototype,
            "Set",
            "add",
            1,
            static (_, table, self, arguments) =>
            {
                table.Set(Argument(arguments, 0), JsValue.Undefined);
                return self;
            }
        );
        CollectionMethod(_setPrototype, "Set", "clear", 0, static (_, table, _, _) => Clear(table));
        CollectionMethod(
            _setPrototype,
            "Set",
            "delete",
            1,
            static (_, table, _, arguments) => table.Delete(Argument(arguments, 0))
        );
        CollectionMethod(
            _setPrototype,
            "Set",
            "entries",
            0,
            static (realm, table, _, _) => new TableIterator(realm._setIteratorPrototype!, table, IterationKind.Entries).AsValue()
        );
        CollectionMethod(
            _setPrototype,
            "Set",
            "forEach",
            1,
            static (_, table, self, arguments) => ForEachEntry(table, self, arguments)
        );
        CollectionMethod(_setPrototype, "Set", "has", 1, static (_, table, _, arguments) => table.Has(Argument(arguments, 0)));
        CollectionAccessor(_setPrototype, "Set", "size");
        NativeFunction setValues = CollectionMethod(
            _setPrototype,
            "Set",
            "values",
            0,
            static (realm, table, _, _) => new TableIterator(realm._setIteratorPrototype!, table, IterationKind.Values).AsValue()
        );
        _setPrototype.Add("keys", setValues.AsValue(), PropertyFlags.Hidden);
        AddSetAlgebra(_setPrototype);
        _setPrototype.Add(SymbolIterator, setValues.AsValue(), PropertyFlags.Hidden);
        _setPrototype.Add(SymbolToStringTag, "Set", PropertyFlags.Configurable);

        Constructor(
            "WeakMap",
            0,
            _weakMapPrototype,
            static (_, _, _) => throw JsException.Type("Constructor WeakMap requires 'new'"),
            static (realm, arguments, newTarget) =>
            {
                var created = new JsWeakMap(PrototypeFor(newTarget, realm._weakMapPrototype!));
                realm.FillCollection(created, Argument(arguments, 0), "set", realm._weakMapSet!, pairs: true);
                return created.AsValue();
            }
        );
        WeakMapMethod("delete", 1, static (_, map, _, arguments) => map.Delete(Argument(arguments, 0)));
        WeakMapMethod("get", 1, static (_, map, _, arguments) => map.Get(Argument(arguments, 0)));
        WeakMapMethod("has", 1, static (_, map, _, arguments) => map.Has(Argument(arguments, 0)));
        _weakMapSet = WeakMapMethod(
            "set",
            2,
            static (realm, map, self, arguments) =>
            {
                map.Set(realm, Argument(arguments, 0), Argument(arguments, 1));
                return self;
            }
        );
        _weakMapPrototype.Add(SymbolToStringTag, "WeakMap", PropertyFlags.Configurable);
    }

    // The set methods of ES2025, over any object with a size, has() and keys().
    private void AddSetAlgebra(JsObject prototype)
    {
        CollectionMethod(
            prototype,
            "Set",
            "difference",
            1,
            static (realm, table, _, arguments) =>
            {
                SetRecord other = SetRecord.From(realm, Argument(arguments, 0));
                JsMap result = realm.CopySet(table);
                if (table.Count <= other.Size)
                {
                    foreach (JsValue item in Snapshot(table))
                    {
                        if (other.Has(item))
                            result.Table.Delete(item);
                    }
                }
                else
                    other.ForEachKey(key =>
                    {
                        result.Table.Delete(key);
                        return true;
                    });
                return result.AsValue();
            }
        );
        CollectionMethod(
            prototype,
            "Set",
            "intersection",
            1,
            static (realm, table, _, arguments) =>
            {
                SetRecord other = SetRecord.From(realm, Argument(arguments, 0));
                var result = new JsMap(realm._setPrototype!, withValues: false);
                if (table.Count <= other.Size)
                {
                    foreach (JsValue item in Snapshot(table))
                    {
                        if (other.Has(item))
                            result.Table.Set(item, JsValue.Undefined);
                    }
                }
                else
                {
                    other.ForEachKey(key =>
                    {
                        if (table.Has(key))
                            result.Table.Set(key, JsValue.Undefined);
                        return true;
                    });
                }
                return result.AsValue();
            }
        );
        CollectionMethod(
            prototype,
            "Set",
            "isDisjointFrom",
            1,
            static (realm, table, _, arguments) =>
            {
                SetRecord other = SetRecord.From(realm, Argument(arguments, 0));
                if (table.Count <= other.Size)
                    return Snapshot(table).All(item => !other.Has(item));
                return other.ForEachKey(key => !table.Has(key));
            }
        );
        CollectionMethod(
            prototype,
            "Set",
            "isSubsetOf",
            1,
            static (realm, table, _, arguments) =>
            {
                SetRecord other = SetRecord.From(realm, Argument(arguments, 0));
                return table.Count <= other.Size && Snapshot(table).All(other.Has);
            }
        );
        CollectionMethod(
            prototype,
            "Set",
            "isSupersetOf",
            1,
            static (realm, table, _, arguments) =>
            {
                SetRecord other = SetRecord.From(realm, Argument(arguments, 0));
                return table.Count >= other.Size && other.ForEachKey(table.Has);
            }
        );
        CollectionMethod(
            prototype,
            "Set",
            "symmetricDifference",
            1,
            static (realm, table, _, arguments) =>
            {
                SetRecord other = SetRecord.From(realm, Argument(arguments, 0));
                JsMap result = realm.CopySet(table);
                other.ForEachKey(key =>
                {
                    if (table.Has(key))
                        result.Table.Delete(key);
                    else
                        result.Table.Set(key, JsValue.Undefined);
                    return true;
                });
                return result.AsValue();
            }
        );
        CollectionMethod(
            prototype,
            "Set",
            "union",
            1,
            static (realm, table, _, arguments) =>
            {
                SetRecord other = SetRecord.From(realm, Argument(arguments, 0));
                JsMap result = realm.CopySet(table);
                other.ForEachKey(key =>
                {
                    result.Table.Set(key, JsValue.Undefined);
                    return true;
                });
                return result.AsValue();
            }
        );
    }

    private JsMap CopySet(OrderedTable table)
    {
        var copy = new JsMap(_setPrototype!, withValues: false);
        foreach (JsValue item in Snapshot(table))
            copy.Table.Set(item, JsValue.Undefined);
        return copy;
    }

    // The keys as they are now: a step of the other set may change this one.
    private static List<JsValue> Snapshot(OrderedTable table)
    {
        var items = new List<JsValue>(table.Count);
        var cursor = new TableCursor(table);
        while (cursor.MoveNext(out JsValue key, out _))
        {
            Heap.Step();
            items.Add(key);
        }
        return items;
    }

    // GetSetRecord.
    private sealed class SetRecord
    {
        private JsObject _set = null!;
        private JsFunction _has = null!;
        private JsFunction _keys = null!;

        public double Size { get; private set; }

        public static SetRecord From(Realm realm, JsValue value)
        {
            if (value.ObjectOrNull is not { } obj)
                throw JsException.Type($"{Operations.DescribeTyped(value)} is not an object");
            double size = Operations.ToNumber(realm, obj.Get("size"));
            if (double.IsNaN(size))
                throw JsException.Type("The 'size' property must be a number");
            size = Operations.ToIntegerOrInfinity(size);
            if (size < 0)
                throw JsException.Range("'size' must be a non-negative number");
            return new SetRecord
            {
                _set = obj,
                Size = size,
                _has =
                    obj.Get("has").ObjectOrNull as JsFunction ?? throw JsException.Type("The 'has' property must be a function"),
                _keys =
                    obj.Get("keys").ObjectOrNull as JsFunction
                    ?? throw JsException.Type("The 'keys' property must be a function"),
            };
        }

        public bool Has(JsValue value) => Operations.ToBoolean(_has.Call(_set.AsValue(), [value]));

        // Steps through keys() until the step returns false, then closes the iterator; false when it stopped early.
        public bool ForEachKey(Func<JsValue, bool> step)
        {
            if (_keys.Call(_set.AsValue(), []).ObjectOrNull is not { } iterator)
                throw JsException.Type("Result of the keys method is not an object");
            JsValue next = iterator.Get("next");
            if (next.ObjectOrNull is not JsFunction nextFunction)
                throw JsException.Type($"{Operations.Describe(next)} is not a function");
            while (true)
            {
                Heap.Step();
                if (nextFunction.Call(iterator.AsValue(), []).ObjectOrNull is not { } result)
                    throw JsException.Type("Iterator result is not an object");
                if (Operations.ToBoolean(result.Get("done")))
                    return true;
                JsValue key = result.Get("value");
                if (key.IsNumber && key.Number == 0)
                    key = 0;
                if (!step(key))
                {
                    if (iterator.Get("return").ObjectOrNull is JsFunction close)
                        close.Call(iterator.AsValue(), []);
                    return false;
                }
            }
        }
    }

    private void TraceCollections(HeapTracer tracer)
    {
        tracer.Visit(_mapPrototype);
        tracer.Visit(_setPrototype);
        tracer.Visit(_weakMapPrototype);
        tracer.Visit(_mapIteratorPrototype);
        tracer.Visit(_setIteratorPrototype);
        tracer.Visit(_mapSet);
        tracer.Visit(_setAdd);
        tracer.Visit(_weakMapSet);
        TraceWeak(tracer);
    }

    private delegate JsValue TableCall(Realm realm, OrderedTable table, JsValue self, ReadOnlySpan<JsValue> arguments);

    private NativeFunction CollectionMethod(JsObject prototype, string kind, string name, int length, TableCall call) =>
        Method(
            prototype,
            name,
            length,
            (realm, self, arguments) =>
                self.ObjectOrNull is JsMap collection && collection.Table.HasValues == (kind == "Map")
                    ? call(realm, collection.Table, self, arguments)
                    : throw Incompatible(kind, name, self)
        );

    private void CollectionAccessor(JsObject prototype, string kind, string name) =>
        Accessor(
            prototype,
            name,
            name,
            (_, self, _) =>
                self.ObjectOrNull is JsMap collection && collection.Table.HasValues == (kind == "Map")
                    ? collection.Table.Count
                    : throw Incompatible(kind, $"get {name}", self)
        );

    private delegate JsValue WeakMapCall(Realm realm, JsWeakMap map, JsValue self, ReadOnlySpan<JsValue> arguments);

    private NativeFunction WeakMapMethod(string name, int length, WeakMapCall call) =>
        Method(
            _weakMapPrototype!,
            name,
            length,
            (realm, self, arguments) =>
                self.ObjectOrNull is JsWeakMap map ? call(realm, map, self, arguments) : throw Incompatible("WeakMap", name, self)
        );

    private static JsException Incompatible(string kind, string name, JsValue self) =>
        JsException.Type($"Method {kind}.prototype.{name} called on incompatible receiver {Operations.Describe(self)}");

    // An iterator of another collection that is kept in such a table, and the prototype for its kind.
    internal static JsValue Iterate(OrderedTable table, IterationKind kind, JsObject prototype) =>
        new TableIterator(prototype, table, kind).AsValue();

    internal JsObject NewIteratorPrototype(string name)
    {
        var prototype = new JsObject(IteratorPrototype);
        AddIteratorPrototype(prototype, name);
        return prototype;
    }

    private static JsValue Clear(OrderedTable table)
    {
        table.Clear();
        return JsValue.Undefined;
    }

    internal static JsValue ForEachEntry(OrderedTable table, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        JsFunction callback = Callback(arguments);
        JsValue thisArgument = Argument(arguments, 1);
        var cursor = new TableCursor(table);
        while (cursor.MoveNext(out JsValue key, out JsValue value))
        {
            Heap.Step();
            callback.Call(thisArgument, [table.HasValues ? value : key, key, self]);
        }
        return JsValue.Undefined;
    }

    // The constructors' iterable: each value, or each entry's [0] and [1], passed to the adder, which a script may
    // have replaced.
    private void FillCollection(JsObject target, JsValue iterable, string adderName, NativeFunction builtIn, bool pairs)
    {
        if (iterable.IsNullish)
            return;
        JsValue adder = target.Get(adderName);
        if (adder.ObjectOrNull is not JsFunction function)
            throw JsException.Type(
                $"'{Operations.Describe(adder)}' returned for property '{adderName}' of object '{Operations.Describe(target.AsValue())}' is not a function"
            );
        bool direct = ReferenceEquals(function, builtIn);
        IteratorRecord
            .From(this, iterable, default, IterableUse.Argument)
            .ForEach(item =>
            {
                if (!pairs)
                {
                    if (direct && target is JsMap set)
                        set.Table.Set(item, JsValue.Undefined);
                    else if (direct && target is JsWeakSet weakSet)
                        weakSet.Add(this, item);
                    else
                        function.Call(target.AsValue(), [item]);
                    return;
                }
                if (item.ObjectOrNull is not { } entry)
                    throw JsException.Type($"Iterator value {Operations.Describe(item)} is not an entry object");
                JsValue key = entry.Get("0");
                JsValue value = entry.Get("1");
                if (direct && target is JsMap map)
                    map.Table.Set(key, value);
                else if (direct && target is JsWeakMap weak)
                    weak.Set(this, key, value);
                else
                    function.Call(target.AsValue(), [key, value]);
            });
    }

    private static JsValue MapGroupBy(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        JsValue items = Argument(arguments, 0);
        JsFunction callback = Callback(arguments, 1);
        var groups = new JsMap(realm._mapPrototype!, withValues: true);
        long index = 0;
        IteratorRecord
            .From(realm, items, default, IterableUse.Argument)
            .ForEach(item =>
            {
                JsValue key = callback.Call(JsValue.Undefined, [item, index++]);
                JsValue group = groups.Table.Get(key);
                if (group.ObjectOrNull is not JsArray list)
                {
                    list = new JsArray(realm.ArrayPrototype);
                    groups.Table.Set(key, list.AsValue());
                }
                list.TryDefineDense(list.Length, item);
            });
        return groups.AsValue();
    }
}

/// <summary>A Map, or a Set: a table of keys with values or without.</summary>
internal sealed class JsMap(JsObject prototype, bool withValues) : JsObject(prototype)
{
    public OrderedTable Table { get; } = new(withValues);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Table);
    }
}

/// <summary>
/// Keys in insertion order, compared as SameValueZero, with values or without. A deleted entry leaves a hole until
/// the table is rebuilt; the store it leaves records where each entry went, so an iterator on it goes on from the same
/// place, as V8's do.
/// </summary>
internal sealed class OrderedTable : HeapItem
{
    private const int Bytes = 64;
    private const int EntryBytes = 2 * Heap.ValueBytes + 24;

    private readonly Dictionary<JsValue, int> _index = new(KeyComparer.Instance);

    public OrderedTable(bool withValues)
        : base(Bytes)
    {
        HasValues = withValues;
        Store = new TableStore(0, withValues);
    }

    public bool HasValues { get; }

    public TableStore Store { get; private set; }

    public int Count => _index.Count;

    public JsValue Get(JsValue key) => _index.TryGetValue(key, out int i) ? Store.Values![i] : JsValue.Undefined;

    public bool Has(JsValue key) => _index.ContainsKey(key);

    public void Set(JsValue key, JsValue value)
    {
        if (key.IsNumber && key.Number == 0)
            key = 0;
        if (_index.TryGetValue(key, out int i))
        {
            if (HasValues)
                Store.Values![i] = value;
            return;
        }
        if (Store.Used == Store.Keys!.Length)
            Rebuild(Math.Max(8, Count < Store.Used / 2 ? Store.Keys.Length : Store.Keys.Length * 2));
        Heap.Allocate(EntryBytes);
        i = Store.Used++;
        Store.Keys![i] = key;
        if (HasValues)
            Store.Values![i] = value;
        _index.Add(key, i);
    }

    public bool Delete(JsValue key)
    {
        if (!_index.Remove(key, out int i))
            return false;
        Store.Keys![i] = JsValue.Empty;
        if (HasValues)
            Store.Values![i] = default;
        return true;
    }

    public void Clear()
    {
        // Nothing to clear: an iterator on this store goes on from where it is either way.
        if (Store.Used == 0)
            return;
        var next = new TableStore(0, HasValues);
        Store.Retire(next, moved: null);
        Store = next;
        _index.Clear();
    }

    private void Rebuild(int capacity)
    {
        Heap.Step(Store.Used);
        Heap.Allocate((long)capacity * (HasValues ? 2 : 1) * Heap.ValueBytes);
        var next = new TableStore(capacity, HasValues);
        Heap.Allocate(Heap.HeaderBytes + sizeof(int) * (Store.Used + 1L));
        var moved = new int[Store.Used + 1];
        for (int i = 0; i < Store.Used; i++)
        {
            moved[i] = next.Used;
            JsValue key = Store.Keys![i];
            if (key.IsEmpty)
                continue;
            next.Keys![next.Used] = key;
            if (HasValues)
                next.Values![next.Used] = Store.Values![i];
            if (next.Used != i)
                _index[key] = next.Used;
            next.Used++;
        }
        moved[Store.Used] = next.Used;
        Store.Retire(next, moved);
        Store = next;
    }

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes + (long)Count * EntryBytes);
        for (int i = 0; i < Store.Used; i++)
        {
            tracer.Visit(Store.Keys![i]);
            if (HasValues)
                tracer.Visit(Store.Values![i]);
        }
    }

    private sealed class KeyComparer : IEqualityComparer<JsValue>
    {
        public static readonly KeyComparer Instance = new();

        public bool Equals(JsValue a, JsValue b) => Operations.SameValueZero(a, b);

        public int GetHashCode(JsValue value)
        {
            switch (value.Tag)
            {
                case JsTag.Number:
                    return double.IsNaN(value.Number) ? 1 : (value.Number + 0.0).GetHashCode();
                case JsTag.String:
                    Heap.StepText(value.StringLength);
                    return StringComparer.Ordinal.GetHashCode(value.AsStringUnchecked);
                case JsTag.BigInt:
                    return value.GetHashCode();
                case JsTag.Symbol or JsTag.Object:
                    return RuntimeHelpers.GetHashCode(value.Ref!);
                default:
                    return HashCode.Combine(value.Tag, value.Number);
            }
        }
    }
}

/// <summary>One generation of a table's entries; once retired, only where its entries went.</summary>
internal sealed class TableStore : HeapItem
{
    private const int Bytes = 64;

    public TableStore(int capacity, bool withValues)
        : base(Bytes)
    {
        Keys = new JsValue[capacity];
        Values = withValues ? new JsValue[capacity] : null;
    }

    public JsValue[]? Keys;
    public JsValue[]? Values;
    public int Used;

    // The store that replaced this one, and the new position of each old one (null: the table was cleared).
    public TableStore? Successor;
    public int[]? Moved;

    // The store itself and, once retired, where its entries went; the table counts the entries of its current store.
    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Bytes + sizeof(int) * (Moved?.Length ?? 0L));
        tracer.Visit(Successor);
    }

    public void Retire(TableStore successor, int[]? moved)
    {
        Successor = successor;
        Moved = moved;
        Keys = null;
        Values = null;
    }
}

/// <summary>A place in a table that follows it through rebuilds.</summary>
internal struct TableCursor(OrderedTable table)
{
    private TableStore _store = table.Store;
    private int _index;

    public bool MoveNext(out JsValue key, out JsValue value)
    {
        while (_store.Successor is { } next)
        {
            _index = _store.Moved is { } moved ? moved[Math.Min(_index, moved.Length - 1)] : 0;
            _store = next;
        }
        while (_index < _store.Used)
        {
            int i = _index++;
            key = _store.Keys![i];
            if (key.IsEmpty)
                continue;
            value = _store.Values is { } values ? values[i] : key;
            return true;
        }
        key = value = default;
        return false;
    }

    public readonly TableStore Store => _store;
}

/// <summary>A Map or Set iterator.</summary>
internal sealed class TableIterator(JsObject prototype, OrderedTable table, IterationKind kind) : JsIterator(prototype)
{
    private TableCursor _cursor = new(table);
    private bool _done;

    public override bool MoveNext(Realm realm, out JsValue value)
    {
        value = default;
        if (_done || !_cursor.MoveNext(out JsValue key, out JsValue entryValue))
        {
            _done = true;
            return false;
        }
        value = kind switch
        {
            IterationKind.Keys => key,
            IterationKind.Values => entryValue,
            _ => new JsArray(realm.ArrayPrototype, [key, entryValue]).AsValue(),
        };
        return true;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        if (_done)
            return;
        tracer.Visit(table);
        // The retired stores between the iterator and the table, which it holds until its next step.
        tracer.Visit(_cursor.Store);
    }
}

/// <summary>A WeakMap: a value per object or unregistered symbol, held while its key is.</summary>
internal sealed class JsWeakMap(JsObject prototype) : JsObject(prototype)
{
    private readonly ConditionalWeakTable<object, StrongBox<JsValue>> _entries = [];

    public JsValue Get(JsValue key) =>
        IsKeyKind(key) && _entries.TryGetValue(key.Ref!, out StrongBox<JsValue>? box) ? box.Value : JsValue.Undefined;

    public bool Has(JsValue key) => IsKeyKind(key) && _entries.TryGetValue(key.Ref!, out _);

    public bool Delete(JsValue key) => IsKeyKind(key) && _entries.Remove(key.Ref!);

    public void Set(Realm realm, JsValue key, JsValue value)
    {
        if (!realm.CanBeHeldWeakly(key))
            throw JsException.Type($"Invalid value used as weak map key");
        if (_entries.TryGetValue(key.Ref!, out StrongBox<JsValue>? box))
        {
            box.Value = value;
            return;
        }
        Heap.Allocate(2 * Heap.ValueBytes + 24);
        _entries.Add(key.Ref!, new StrongBox<JsValue>(value));
    }

    private static bool IsKeyKind(JsValue key) => key.Tag is JsTag.Object or JsTag.Symbol;

    // Counted as held while the .NET collector keeps the key: an estimate from above.
    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        foreach (KeyValuePair<object, StrongBox<JsValue>> entry in _entries)
        {
            tracer.Add(2 * Heap.ValueBytes + 24);
            tracer.Visit(entry.Value.Value);
        }
    }
}
