using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

/// <summary>A <c>DOMStringList</c>: names in order.</summary>
internal sealed class DomStringList : JsObject
{
    public DomStringList(JsObject prototype, IEnumerable<string> items)
        : base(prototype)
    {
        Items = [.. items.Order(StringComparer.Ordinal)];
        Heap.Allocate((long)Items.Length * Heap.ValueBytes);
        for (int i = 0; i < Items.Length; i++)
            Add(NumberFormatter.ToString(i), Items[i], PropertyFlags.Enumerable | PropertyFlags.Configurable);
    }

    public string[] Items { get; }
}

/// <summary>An <c>IDBRequest</c>; the work is done when its turn in the transaction comes, and again for each step of a cursor.</summary>
internal sealed class DomDbRequest(JsObject prototype, JsObject? source, DomTransaction? transaction) : ListenerTarget(prototype)
{
    public JsObject? Source => source;

    public DomTransaction? Transaction { get; set; } = transaction;

    public Func<JsValue>? Work { get; set; }

    // What the work holds that the walk over the heap does not see.
    public long Held { get; set; }

    public bool IsDone { get; set; }

    public JsValue Result { get; set; } = JsValue.Undefined;

    public JsValue Error { get; set; } = JsValue.Null;

    public override ListenerTarget? EventParent => Transaction;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Source);
        tracer.Visit(Transaction);
        tracer.Visit(Result);
        tracer.Visit(Error);
        tracer.Add(Held);
    }
}

/// <summary>An <c>IDBDatabase</c>: a connection to a database.</summary>
internal sealed class DomDatabase(JsObject prototype, DbDatabase data, double version) : ListenerTarget(prototype)
{
    public DbDatabase Data => data;

    public double Version { get; set; } = version;

    public bool IsClosing { get; set; }

    // The transaction that changes the version, while it lasts.
    public DomTransaction? Upgrade { get; set; }

    // How many of its transactions have not ended.
    public int Running { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Upgrade);
    }
}

/// <summary>An <c>IDBTransaction</c>. Each change leaves what takes it back, for a transaction that is aborted.</summary>
internal sealed class DomTransaction(JsObject prototype, DomDatabase database, string mode, string[] scope)
    : ListenerTarget(prototype)
{
    // So few that a task has the time for them.
    private const int ChangesAtOnce = 256;

    private readonly Stack<(Action Undo, long Bytes, Action? Settle)> _changes = new();
    private readonly long _names = scope.Sum(static name => Heap.StringBytes(name.Length));
    private long _held;

    public DomDatabase Database => database;

    public string Mode => mode;

    public bool IsReadOnly => mode == "readonly";

    // The names it was made for; those of the database itself while it changes the version.
    public IEnumerable<string> Scope => mode == "versionchange" ? database.Data.Stores.Keys : scope;

    public string Durability { get; init; } = "default";

    public Queue<DomDbRequest> Requests { get; } = new();

    public Dictionary<DbStore, DomObjectStore> Stores { get; } = [];

    // While the task that made it, or one of its events, runs.
    public bool IsActive { get; set; } = true;

    public bool IsCommitting { get; set; }

    public bool IsAborted { get; private set; }

    public bool HasEnded { get; private set; }

    public bool IsFinished => IsCommitting || IsAborted || HasEnded;

    public JsValue Error { get; private set; } = JsValue.Null;

    public override ListenerTarget? EventParent => database;

    // What settles it is done once the transaction has ended well.
    public void Changed(Action undo, long bytes = 0, Action? settle = null)
    {
        Heap.Allocate(Heap.ObjectBytes);
        _changes.Push((undo, bytes, settle));
        _held += bytes;
    }

    // The first reason stays; a script that aborts it gives none.
    public void Abort(JsValue error)
    {
        if (!HasEnded && Error.IsNull)
            (IsAborted, IsActive, Error) = (true, false, error);
    }

    /// <summary>
    /// Takes back some of the changes; false once there are none left. One that was interrupted is taken back again.
    /// </summary>
    public bool Undo()
    {
        for (int i = 0; i < ChangesAtOnce && _changes.TryPeek(out var change); i++)
        {
            change.Undo();
            _changes.Pop();
            _held -= change.Bytes;
        }
        return _changes.Count > 0;
    }

    public void End()
    {
        HasEnded = true;
        foreach ((_, _, Action? settle) in _changes)
            settle?.Invoke();
        _changes.Clear();
        _held = 0;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Database);
        tracer.Visit(Error);
        tracer.Add(_names + _held + (long)_changes.Count * Heap.ObjectBytes);
        foreach (DomDbRequest request in Requests)
            tracer.Visit(request);
        foreach (DomObjectStore store in Stores.Values)
            tracer.Visit(store);
    }
}

/// <summary>What is read with a key or a cursor: a store or an index of one.</summary>
internal abstract class DomDbSource(JsObject prototype, DomTransaction transaction) : JsObject(prototype)
{
    public DomTransaction Transaction => transaction;

    public abstract DbStore Store { get; }

    public abstract DbRecords Records { get; }

    public abstract string Type { get; }

    // Taken away by the transaction that changes the version.
    public abstract bool IsDeleted { get; }

    public ClonedData DataOf(DbRecord record) => record.Data ?? Store.Records.Find(record.Primary)!.Value.Data!;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Transaction);
    }
}

/// <summary>An <c>IDBObjectStore</c>.</summary>
internal sealed class DomObjectStore(JsObject prototype, DomTransaction transaction, DbStore store)
    : DomDbSource(prototype, transaction)
{
    public Dictionary<DbIndex, DomDbIndex> Indexes { get; } = [];

    public override DbStore Store => store;

    public override DbRecords Records => store.Records;

    public override string Type => "IDBObjectStore";

    public override bool IsDeleted => !ReferenceEquals(Transaction.Database.Data.Stores.GetValueOrDefault(store.Name), store);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        foreach (DomDbIndex index in Indexes.Values)
            tracer.Visit(index);
    }
}

/// <summary>An <c>IDBIndex</c>.</summary>
internal sealed class DomDbIndex(JsObject prototype, DomObjectStore store, DbIndex index)
    : DomDbSource(prototype, store.Transaction)
{
    public DomObjectStore ObjectStore => store;

    public DbIndex Index => index;

    public override DbStore Store => store.Store;

    public override DbRecords Records => index.Records;

    public override string Type => "IDBIndex";

    public override bool IsDeleted =>
        store.IsDeleted || !ReferenceEquals(store.Store.Indexes.GetValueOrDefault(index.Name), index);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(ObjectStore);
    }
}

/// <summary>An <c>IDBRecord</c>, one of those <c>getAllRecords</c> gives.</summary>
internal sealed class DomDbRecord(JsObject prototype, JsValue key, JsValue primary, JsValue value) : JsObject(prototype)
{
    public JsValue Key => key;

    public JsValue Primary => primary;

    public JsValue Value => value;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Key);
        tracer.Visit(Primary);
        tracer.Visit(Value);
    }
}

/// <summary>An <c>IDBKeyRange</c>.</summary>
internal sealed class DomKeyRange(JsObject prototype, DbRange range) : JsObject(prototype)
{
    public DbRange Range => range;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Range.Bytes);
    }
}

/// <summary>An <c>IDBCursor</c>, which goes over the records of a range one by one.</summary>
internal sealed class DomCursor(
    JsObject prototype,
    Realm realm,
    DomDbSource source,
    DomDbRequest request,
    DbRange range,
    string direction,
    bool hasValue
) : JsObject(prototype)
{
    private bool IsBackwards => direction.StartsWith("prev", StringComparison.Ordinal);

    private bool IsUnique => direction.EndsWith("unique", StringComparison.Ordinal);

    public DomDbSource Source => source;

    public DomDbRequest Request => request;

    public string Direction => direction;

    public bool HasValue => hasValue;

    public DbKey? Key { get; private set; }

    public DbKey? Primary { get; private set; }

    public JsValue KeyValue { get; private set; } = JsValue.Undefined;

    public JsValue PrimaryValue { get; private set; } = JsValue.Undefined;

    public JsValue Value { get; private set; } = JsValue.Undefined;

    // At a record, and not on the way to another one.
    public bool IsThere { get; set; }

    // Whether a key lies on the way of the cursor, and not behind it.
    public bool IsAhead(DbKey key) => key.CompareTo(Key) is var order && (IsBackwards ? order < 0 : order > 0);

    /// <summary>Goes on by some records, or to the first one from a key on; the value is the cursor, or null at the end.</summary>
    public JsValue Move(double count, DbKey? to, DbKey? toPrimary)
    {
        DbRecords records = source.Records;
        while (true)
        {
            Heap.Step();
            if (Next(records, to, toPrimary) is not { } record)
            {
                (Key, Primary, KeyValue, PrimaryValue, Value) = (
                    null,
                    null,
                    JsValue.Undefined,
                    JsValue.Undefined,
                    JsValue.Undefined
                );
                return JsValue.Null;
            }
            (Key, Primary) = (record.Key, record.Primary);
            if (--count > 0)
                continue;
            KeyValue = Key.ToValue(realm);
            PrimaryValue = Primary.ToValue(realm);
            if (hasValue)
                Value = realm.FromData(source.DataOf(record));
            IsThere = true;
            return AsValue();
        }
    }

    private DbRecord? Next(DbRecords records, DbKey? to, DbKey? toPrimary)
    {
        int at;
        if (!IsBackwards)
        {
            at = Key is null ? records.From(range) : records.After(Key, IsUnique ? null : Primary);
            if (to is not null)
                at = Math.Max(at, records.Before(to, toPrimary) + 1);
            return at < records.Count && !range.IsAbove(records[at].Key) ? records[at] : null;
        }
        at = Key is null ? records.To(range) - 1 : records.Before(Key, IsUnique ? null : Primary);
        if (to is not null)
            at = Math.Min(at, records.After(to, toPrimary) - 1);
        if (at < 0 || range.IsBelow(records[at].Key))
            return null;
        // Of those with one key, the first in either direction.
        return records[IsUnique ? records.Before(records[at].Key, null) + 1 : at];
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Source);
        tracer.Visit(Request);
        tracer.Visit(KeyValue);
        tracer.Visit(PrimaryValue);
        tracer.Visit(Value);
        tracer.Add(range.Bytes + (Key?.Bytes ?? 0) + (Primary?.Bytes ?? 0));
    }
}
