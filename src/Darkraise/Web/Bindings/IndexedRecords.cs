using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>A key of IndexedDB (§2.4): numbers come before dates, those before texts, bytes and lists of keys.</summary>
internal sealed class DbKey : IComparable<DbKey>
{
    private enum Kind : byte
    {
        Number,
        Date,
        Text,
        Bytes,
        List,
    }

    // A list in a list, as deep as a comparison may call itself.
    private const int MaxDepth = 64;

    private readonly Kind _kind;
    private readonly double _number;
    private readonly string _text = "";
    private readonly byte[] _bytes = [];
    private readonly DbKey[] _items = [];
    private readonly long _itemBytes;

    private DbKey(Kind kind, double number) => (_kind, _number) = (kind, number);

    private DbKey(string text) => (_kind, _text) = (Kind.Text, text);

    private DbKey(byte[] bytes) => (_kind, _bytes) = (Kind.Bytes, bytes);

    private DbKey(DbKey[] items) => (_kind, _items, _itemBytes) = (Kind.List, items, items.Sum(static item => item.Bytes));

    public static DbKey Of(double number) => new(Kind.Number, number);

    /// <summary>Gets the number of a key that is one, or null.</summary>
    public double? Number => _kind == Kind.Number ? _number : null;

    public IReadOnlyList<DbKey>? Items => _kind == Kind.List ? _items : null;

    /// <summary>Gets about how much memory it takes, with what is in a list.</summary>
    public long Bytes => OwnBytes + _itemBytes;

    private long OwnBytes =>
        Heap.ObjectBytes + Heap.StringBytes(_text.Length) + _bytes.Length + (long)_items.Length * IntPtr.Size;

    /// <summary>Reads a key from a value; null when it is none.</summary>
    public static DbKey? From(JsValue value) => From(value, 0);

    private static DbKey? From(JsValue value, int depth)
    {
        Heap.Step();
        DbKey? key = value switch
        {
            { IsNumber: true } => double.IsNaN(value.AsNumber()) ? null : new DbKey(Kind.Number, value.AsNumber()),
            { IsString: true } => new DbKey(value.ToString()),
            _ => value.ObjectOrNull switch
            {
                JsDate date => double.IsNaN(date.Time) ? null : new DbKey(Kind.Date, date.Time),
                JsArrayBuffer buffer => new DbKey([.. buffer.Data]),
                JsBufferView view => new DbKey(view.Buffer.Data.AsSpan(view.Offset, view.ByteLength).ToArray()),
                JsArray list when depth < MaxDepth => FromList(list, depth),
                _ => null,
            },
        };
        if (key is not null)
            Heap.Allocate(key.OwnBytes);
        return key;
    }

    private static DbKey? FromList(JsArray list, int depth)
    {
        double length = list.Get("length").AsNumber();
        var items = new List<DbKey>();
        for (double i = 0; i < length; i++)
        {
            Heap.Allocate(IntPtr.Size);
            if (From(list.Get(NumberFormatter.ToString(i)), depth + 1) is not { } item)
                return null;
            items.Add(item);
        }
        return new DbKey([.. items]);
    }

    public JsValue ToValue(Realm realm)
    {
        Heap.Allocate(OwnBytes);
        return _kind switch
        {
            Kind.Number => _number,
            Kind.Text => _text,
            Kind.Date => realm.FromData(
                new ClonedData
                {
                    Root = new ClonedData.Slot(default, new ClonedData.Node { Kind = ClonedData.NodeKind.Date, Value = _number }),
                }
            ),
            Kind.Bytes => realm.NewBuffer([.. _bytes]).AsValue(),
            _ => new JsArray(realm.ArrayPrototype, Array.ConvertAll(_items, item => item.ToValue(realm))).AsValue(),
        };
    }

    public int CompareTo(DbKey? other)
    {
        Heap.Step();
        if (other is null)
            return 1;
        if (_kind != other._kind)
            return _kind < other._kind ? -1 : 1;
        switch (_kind)
        {
            case Kind.Number or Kind.Date:
                return _number == other._number ? 0 : _number.CompareTo(other._number);
            case Kind.Text:
                Heap.StepText(Math.Min(_text.Length, other._text.Length));
                return Math.Sign(string.CompareOrdinal(_text, other._text));
            case Kind.Bytes:
                Heap.StepText(Math.Min(_bytes.Length, other._bytes.Length));
                return Math.Sign(_bytes.AsSpan().SequenceCompareTo(other._bytes));
        }
        for (int i = 0; i < Math.Min(_items.Length, other._items.Length); i++)
            if (_items[i].CompareTo(other._items[i]) is not 0 and var order)
                return order;
        return _items.Length.CompareTo(other._items.Length);
    }
}

/// <summary>The keys between two (§2.9); a bound that is null leaves that side open.</summary>
internal sealed record DbRange(DbKey? Lower, DbKey? Upper, bool IsLowerOpen, bool IsUpperOpen)
{
    public static readonly DbRange All = new(null, null, false, false);

    public static DbRange Only(DbKey key) => new(key, key, false, false);

    public long Bytes => (Lower?.Bytes ?? 0) + (Upper?.Bytes ?? 0);

    public bool IsBelow(DbKey key) =>
        Lower is not null && key.CompareTo(Lower) is var order && (order < 0 || order == 0 && IsLowerOpen);

    public bool IsAbove(DbKey key) =>
        Upper is not null && key.CompareTo(Upper) is var order && (order > 0 || order == 0 && IsUpperOpen);
}

/// <summary>A record of a store, or of an index, whose primary key is that of the store's record; its data is there then.</summary>
internal readonly record struct DbRecord(DbKey Key, DbKey Primary, ClonedData? Data)
{
    public long Bytes => 3 * IntPtr.Size + Key.Bytes + (Data?.Bytes ?? 0);
}

/// <summary>Records in the order of their keys, and of their primary keys where those are the same.</summary>
internal sealed class DbRecords
{
    private readonly List<DbRecord> _items = [];

    public int Count => _items.Count;

    public long Bytes { get; private set; }

    public DbRecord this[int index] => _items[index];

    // The first record that is not before a key, or not before one with a primary key.
    private int Place(DbKey key, DbKey? primary, bool after)
    {
        int low = 0;
        int high = _items.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            int order = _items[middle].Key.CompareTo(key);
            if (order == 0 && primary is not null)
                order = _items[middle].Primary.CompareTo(primary);
            if (order < 0 || order == 0 && after)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }

    public DbRecord? Find(DbKey key) =>
        Place(key, null, after: false) is var at && at < Count && _items[at].Key.CompareTo(key) == 0 ? _items[at] : null;

    // The first record of a range, and the one behind its last.
    public int From(DbRange range) => range.Lower is { } lower ? Place(lower, null, range.IsLowerOpen) : 0;

    public int To(DbRange range) =>
        range.Upper is { } upper ? Math.Max(From(range), Place(upper, null, !range.IsUpperOpen)) : Count;

    public int After(DbKey key, DbKey? primary) => Place(key, primary, after: true);

    public int Before(DbKey key, DbKey? primary) => Place(key, primary, after: false) - 1;

    // One with the same keys is replaced.
    public void Add(DbRecord record)
    {
        Remove(record.Key, record.Primary);
        Heap.Allocate(record.Bytes);
        // What moves to make room counts too.
        int at = Place(record.Key, record.Primary, after: false);
        Heap.Step(1 + (Count - at) / 64);
        _items.Insert(at, record);
        Bytes += record.Bytes;
    }

    public bool Remove(DbKey key, DbKey primary)
    {
        int at = Place(key, primary, after: false);
        if (at >= Count || _items[at].Key.CompareTo(key) != 0 || _items[at].Primary.CompareTo(primary) != 0)
            return false;
        Heap.Step(1 + (Count - at) / 64);
        Bytes -= _items[at].Bytes;
        _items.RemoveAt(at);
        return true;
    }
}

/// <summary>An index of a store. Its key path is a text or a list of texts.</summary>
internal sealed class DbIndex(string name, string[] paths, bool isList, bool isUnique, bool isMulti)
{
    public string Name { get; set; } = name;

    public string[] Paths { get; } = paths;

    public bool IsList { get; } = isList;

    public bool IsUnique { get; } = isUnique;

    public bool IsMulti { get; } = isMulti;

    public DbRecords Records { get; set; } = new();

    public long Bytes => Heap.ObjectBytes + Records.Bytes + NameBytes(Name, Paths);

    internal static long NameBytes(string name, string[]? paths) =>
        Heap.StringBytes(name.Length) + (paths?.Sum(static path => Heap.StringBytes(path.Length)) ?? 0);
}

internal sealed class DbStore(string name, string[]? paths, bool isList, bool generates)
{
    public string Name { get; set; } = name;

    public string[]? Paths { get; } = paths;

    public bool IsList { get; } = isList;

    public bool Generates { get; } = generates;

    // The next key that it makes.
    public double Next { get; set; } = 1;

    public DbRecords Records { get; set; } = new();

    public Dictionary<string, DbIndex> Indexes { get; } = new(StringComparer.Ordinal);

    public long Bytes =>
        Heap.ObjectBytes + Records.Bytes + DbIndex.NameBytes(Name, Paths) + Indexes.Values.Sum(static index => index.Bytes);

    // It is gone for good: an object of a script that still names it holds none of its records.
    public void Empty()
    {
        Records = new DbRecords();
        foreach (DbIndex index in Indexes.Values)
            index.Records = new DbRecords();
    }
}

/// <summary>A database of the page; it is there as long as the page is.</summary>
internal sealed class DbDatabase(string name)
{
    public string Name { get; } = name;

    // 0 until the first transaction that makes it has ended.
    public double Version { get; set; }

    public Dictionary<string, DbStore> Stores { get; } = new(StringComparer.Ordinal);

    public List<DomDatabase> Connections { get; } = [];

    public long Bytes => Heap.ObjectBytes + Heap.StringBytes(Name.Length) + Stores.Values.Sum(static store => store.Bytes);
}
