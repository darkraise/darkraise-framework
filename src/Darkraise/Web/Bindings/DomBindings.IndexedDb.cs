using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// IndexedDB 3.0 in memory: the databases of a page are there as long as the page is. One request or event is one task, and
// the transactions run one after another in the order they were made.
internal sealed partial class DomBindings
{
    // A key that is a number made by a store cannot be past it.
    private const double MaxMadeKey = 9007199254740992;

    private const int MaxStepsAtOnce = 256;

    private const int MaxWaitingNames = 1 << 20;

    private static readonly TimeSpan DatabaseTurn = TimeSpan.FromMilliseconds(8);

    private readonly Dictionary<string, DbDatabase> _databases = new(StringComparer.Ordinal);
    private readonly LinkedList<DomTransaction> _transactions = new();
    private readonly LinkedList<DbOpening> _openings = new();

    // Those made in this task, which may ask for something until it ends.
    private readonly List<DomTransaction> _fresh = [];
    private bool _isPumping;

    private JsObject _stringListPrototype = null!;
    private JsObject _databasePrototype = null!;
    private JsObject _transactionPrototype = null!;
    private JsObject _recordPrototype = null!;
    private JsObject _storePrototype = null!;
    private JsObject _indexPrototype = null!;
    private JsObject _keyRangePrototype = null!;
    private JsObject _cursorPrototype = null!;
    private JsObject _valueCursorPrototype = null!;
    private JsObject _dbRequestPrototype = null!;
    private JsObject _openRequestPrototype = null!;

    private enum OpeningStage : byte
    {
        New,

        // The other connections are asked to close.
        Asking,

        // The one that waits was told that they have not.
        Blocked,
        Upgrading,
    }

    // A database that is asked for, or asked to go.
    private sealed class DbOpening(string name, double? version, bool deletes, DomDbRequest request)
    {
        public string Name => name;
        public double? Version => version;
        public bool Deletes => deletes;
        public DomDbRequest Request => request;
        public OpeningStage Stage { get; set; }
        public DomDatabase? Connection { get; set; }

        // The other connections that are still to be asked.
        public Queue<DomDatabase>? Asked { get; set; }
    }

    private void AddIndexedDb()
    {
        var eventTarget = (JsObject)EventTargetPrototype.Get("constructor").ObjectOrNull!;
        AddStringList();
        AddKeyRange();
        JsObject requests = _dbRequestPrototype = new JsObject(EventTargetPrototype);
        NativeFunction request = Interface("IDBRequest", requests, eventTarget, null);
        Getter(requests, "result", static (realm, self, _) => Of(realm).Settled(self, "result").Result);
        Getter(requests, "error", static (realm, self, _) => Of(realm).Settled(self, "error").Error);
        Getter(requests, "source", static (_, self, _) => Receiver<DomDbRequest>(self).Source?.AsValue() ?? JsValue.Null);
        Getter(
            requests,
            "transaction",
            static (_, self, _) => Receiver<DomDbRequest>(self).Transaction?.AsValue() ?? JsValue.Null
        );
        Getter(requests, "readyState", static (_, self, _) => Receiver<DomDbRequest>(self).IsDone ? "done" : "pending");
        Handlers(requests, "success", "error");
        JsObject opens = _openRequestPrototype = new JsObject(requests);
        Interface("IDBOpenDBRequest", opens, request, null);
        Handlers(opens, "blocked", "upgradeneeded");
        AddDatabase(eventTarget);
        AddTransaction(eventTarget);
        AddRecord();
        AddStore();
        AddIndex();
        AddCursor();
        AddFactory();
    }

    private void Handlers(JsObject target, params ReadOnlySpan<string> types)
    {
        foreach (string type in types)
            AddHandler(target, type);
    }

    private DomDbRequest Settled(JsValue self, string name)
    {
        DomDbRequest request = Receiver<DomDbRequest>(self);
        return request.IsDone
            ? request
            : throw Realm.DomException(
                "InvalidStateError",
                $"Failed to read the '{name}' property from 'IDBRequest': The request has not finished."
            );
    }

    private void AddStringList()
    {
        JsObject p = _stringListPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("DOMStringList", p, null, null);
        Getter(p, "length", static (_, self, _) => Receiver<DomStringList>(self).Items.Length);
        Method(
            p,
            "item",
            1,
            static (realm, self, arguments) =>
            {
                string[] items = Receiver<DomStringList>(self).Items;
                RequireArguments(arguments, 1, "item", "DOMStringList");
                return Operations.ToNumber(realm, arguments[0]) is var at && at >= 0 && at < items.Length
                    ? items[(int)at]
                    : JsValue.Null;
            }
        );
        Method(
            p,
            "contains",
            1,
            static (realm, self, arguments) =>
            {
                string[] items = Receiver<DomStringList>(self).Items;
                RequireArguments(arguments, 1, "contains", "DOMStringList");
                Heap.Step(items.Length);
                return items.Contains(Text(realm, arguments[0]));
            }
        );
        p.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
    }

    private JsValue Names(IEnumerable<string> names) => new DomStringList(_stringListPrototype, names).AsValue();

    // Key ranges.

    private void AddKeyRange()
    {
        JsObject p = _keyRangePrototype = new JsObject(Realm.ObjectPrototype);
        NativeFunction ranges = Interface("IDBKeyRange", p, null, null);
        Getter(
            p,
            "lower",
            static (realm, self, _) => Receiver<DomKeyRange>(self).Range.Lower?.ToValue(realm) ?? JsValue.Undefined
        );
        Getter(
            p,
            "upper",
            static (realm, self, _) => Receiver<DomKeyRange>(self).Range.Upper?.ToValue(realm) ?? JsValue.Undefined
        );
        Getter(p, "lowerOpen", static (_, self, _) => Receiver<DomKeyRange>(self).Range.IsLowerOpen);
        Getter(p, "upperOpen", static (_, self, _) => Receiver<DomKeyRange>(self).Range.IsUpperOpen);
        Method(
            p,
            "includes",
            1,
            static (realm, self, arguments) =>
            {
                DbRange range = Receiver<DomKeyRange>(self).Range;
                RequireArguments(arguments, 1, "includes", "IDBKeyRange");
                DbKey key = Of(realm).KeyOf(arguments[0], "includes", "IDBKeyRange");
                return !range.IsBelow(key) && !range.IsAbove(key);
            }
        );
        Make("only", 1, static (dom, arguments) => DbRange.Only(dom.KeyOf(arguments[0], "only", "IDBKeyRange")));
        Make(
            "lowerBound",
            1,
            static (dom, arguments) =>
                new DbRange(dom.KeyOf(arguments[0], "lowerBound", "IDBKeyRange"), null, IsTrue(arguments, 1), true)
        );
        Make(
            "upperBound",
            1,
            static (dom, arguments) =>
                new DbRange(null, dom.KeyOf(arguments[0], "upperBound", "IDBKeyRange"), true, IsTrue(arguments, 1))
        );
        Make(
            "bound",
            2,
            static (dom, arguments) =>
            {
                DbKey lower = dom.KeyOf(arguments[0], "bound", "IDBKeyRange");
                DbKey upper = dom.KeyOf(arguments[1], "bound", "IDBKeyRange");
                var range = new DbRange(lower, upper, IsTrue(arguments, 2), IsTrue(arguments, 3));
                return lower.CompareTo(upper) switch
                {
                    > 0 => throw dom.Error("DataError", "bound", "IDBKeyRange", "The lower key is greater than the upper key."),
                    0 when range.IsLowerOpen || range.IsUpperOpen => throw dom.Error(
                        "DataError",
                        "bound",
                        "IDBKeyRange",
                        "The lower key and upper key are equal and one of the bounds is open."
                    ),
                    _ => range,
                };
            }
        );

        static bool IsTrue(JsValue[] arguments, int at) => at < arguments.Length && Operations.ToBoolean(arguments[at]);

        void Make(string name, int length, Func<DomBindings, JsValue[], DbRange> make) =>
            Method(
                ranges,
                name,
                length,
                (realm, _, arguments) =>
                {
                    RequireArguments(arguments, length, name, "IDBKeyRange");
                    return new DomKeyRange(Of(realm)._keyRangePrototype, make(Of(realm), arguments.ToArray())).AsValue();
                }
            );
    }

    private DbKey KeyOf(JsValue value, string method, string type) =>
        DbKey.From(value) ?? throw Error("DataError", method, type, "The parameter is not a valid key.");

    private DbRange RangeOf(JsValue value, string method, string type, bool isRequired) =>
        value.ObjectOrNull is DomKeyRange given ? given.Range
        : !value.IsNullish ? DbRange.Only(KeyOf(value, method, type))
        : isRequired ? throw Error("DataError", method, type, "No key or key range specified.")
        : DbRange.All;

    // The factory.

    private void AddFactory()
    {
        const string Type = "IDBFactory";
        var p = new JsObject(Realm.ObjectPrototype);
        Interface(Type, p, null, null);
        var factory = new JsObject(p);
        Getter(Realm.GlobalObject, "indexedDB", Always(factory));
        Method(
            p,
            "open",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "open", Type);
                string name = Text(realm, arguments[0]);
                double? version = null;
                if (Argument(arguments, 1) is { IsUndefined: false } given)
                {
                    double number = Math.Truncate(Operations.ToNumber(realm, given));
                    if (!double.IsFinite(number) || number is < 0 or > 9007199254740991)
                        throw JsException.Type(
                            "Failed to execute 'open' on 'IDBFactory': Value is outside the 'unsigned long long' value range."
                        );
                    if (number == 0)
                        throw JsException.Type("Failed to execute 'open' on 'IDBFactory': The version provided must not be 0.");
                    version = number;
                }
                return Of(realm).Ask(name, version, deletes: false, "open");
            }
        );
        Method(
            p,
            "deleteDatabase",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "deleteDatabase", Type);
                return Of(realm).Ask(Text(realm, arguments[0]), null, deletes: true, "deleteDatabase");
            }
        );
        Method(
            p,
            "cmp",
            2,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 2, "cmp", Type);
                return Of(realm).KeyOf(arguments[0], "cmp", Type).CompareTo(Of(realm).KeyOf(arguments[1], "cmp", Type));
            }
        );
        Method(
            p,
            "databases",
            0,
            static (realm, _, _) =>
            {
                var found = new List<JsValue>();
                foreach (DbDatabase database in Of(realm)._databases.Values.Where(static database => database.Version > 0))
                {
                    var shown = new JsObject(realm.ObjectPrototype);
                    shown.Add("name", database.Name, PropertyFlags.Default);
                    shown.Add("version", database.Version, PropertyFlags.Default);
                    found.Add(shown.AsValue());
                }
                var promise = new JsPromise(realm.PromisePrototype);
                realm.ResolvePromise(promise, new JsArray(realm.ArrayPrototype, [.. found]).AsValue());
                return promise.AsValue();
            }
        );
    }

    private JsValue Ask(string name, double? version, bool deletes, string method)
    {
        if (Page.HasOpaqueOrigin)
            throw Error("SecurityError", method, "IDBFactory", "access to the Indexed Database API is denied in this context.");
        // Each step looks the names up.
        if (
            _openings.Count >= ScriptRequests.MaxWaiting
            || _openings.Sum(static opening => (long)opening.Name.Length) + name.Length > MaxWaitingNames
        )
            throw Error("QuotaExceededError", method, "IDBFactory", "Too many databases are asked for at once.");
        Heap.Allocate(2 * Heap.ObjectBytes + Heap.StringBytes(name.Length));
        var request = new DomDbRequest(_openRequestPrototype, null, null);
        _openings.AddLast(new DbOpening(name, version, deletes, request));
        Pump();
        return request.AsValue();
    }

    // Databases.

    private void AddDatabase(JsObject eventTarget)
    {
        const string Type = "IDBDatabase";
        JsObject p = _databasePrototype = new JsObject(EventTargetPrototype);
        Interface(Type, p, eventTarget, null);
        Getter(p, "name", static (_, self, _) => Receiver<DomDatabase>(self).Data.Name);
        Getter(p, "version", static (_, self, _) => Receiver<DomDatabase>(self).Version);
        Getter(p, "objectStoreNames", static (realm, self, _) => Of(realm).Names(Receiver<DomDatabase>(self).Data.Stores.Keys));
        Handlers(p, "abort", "close", "error", "versionchange");
        Method(
            p,
            "close",
            0,
            static (realm, self, _) =>
            {
                DomDatabase database = Receiver<DomDatabase>(self);
                database.IsClosing = true;
                Of(realm).LetGo(database);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "transaction",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "transaction", Type);
                return Of(realm).Begin(Receiver<DomDatabase>(self), arguments);
            }
        );
        Method(
            p,
            "createObjectStore",
            1,
            static (realm, self, arguments) =>
            {
                const string Method = "createObjectStore";
                DomDatabase database = Receiver<DomDatabase>(self);
                RequireArguments(arguments, 1, Method, Type);
                DomBindings dom = Of(realm);
                string name = Text(realm, arguments[0]);
                JsObject? options = Options(
                    Argument(arguments, 1),
                    "Failed to execute 'createObjectStore' on 'IDBDatabase': The provided value is not of type 'IDBObjectStoreParameters'."
                );
                string[]? paths = null;
                bool isList = false;
                if (options?.Get("keyPath") is { IsNullish: false } path)
                    (paths, isList) = dom.PathsOf(path);
                bool generates = options?.Get("autoIncrement") is { } auto && Operations.ToBoolean(auto);
                DomTransaction change = dom.ChangeOf(database, Method, Type);
                if (paths is not null && !Array.TrueForAll(paths, IsKeyPath))
                    throw dom.Error("SyntaxError", Method, Type, "The keyPath option is not a valid key path.");
                if (database.Data.Stores.ContainsKey(name))
                    throw dom.Error("ConstraintError", Method, Type, "An object store with the specified name already exists.");
                if (generates && paths is not null && (isList || paths[0].Length == 0))
                    throw dom.Error(
                        "InvalidAccessError",
                        Method,
                        Type,
                        "The autoIncrement option was set but the keyPath option was empty or an array."
                    );
                Heap.Allocate(4 * Heap.ObjectBytes);
                var store = new DbStore(name, paths, isList, generates);
                database.Data.Stores[name] = store;
                change.Changed(() => database.Data.Stores.Remove(name));
                return dom.StoreOf(change, store).AsValue();
            }
        );
        Method(
            p,
            "deleteObjectStore",
            1,
            static (realm, self, arguments) =>
            {
                const string Method = "deleteObjectStore";
                DomDatabase database = Receiver<DomDatabase>(self);
                RequireArguments(arguments, 1, Method, Type);
                DomBindings dom = Of(realm);
                string name = Text(realm, arguments[0]);
                DomTransaction change = dom.ChangeOf(database, Method, Type);
                if (!database.Data.Stores.Remove(name, out DbStore? store))
                    throw dom.Error("NotFoundError", Method, Type, "The specified object store was not found.");
                change.Changed(() => database.Data.Stores[name] = store, store.Bytes, store.Empty);
                return JsValue.Undefined;
            }
        );
    }

    private DomTransaction ChangeOf(DomDatabase database, string method, string type)
    {
        DomTransaction change =
            database.Upgrade
            ?? throw Error("InvalidStateError", method, type, "The database is not running a version change transaction.");
        RequireActive(change, method, type);
        return change;
    }

    private void RequireActive(DomTransaction transaction, string method, string type)
    {
        if (transaction.IsFinished || !transaction.IsActive)
            throw Error(
                "TransactionInactiveError",
                method,
                type,
                transaction.IsFinished ? "The transaction has finished." : "The transaction is not active."
            );
    }

    private (string[] Paths, bool IsList) PathsOf(JsValue given)
    {
        if (given.ObjectOrNull is not JsArray list)
            return ([Text(Realm, given)], false);
        List<JsValue> items = ListOf(list.AsValue());
        return ([.. items.Select(item => Text(Realm, item))], true);
    }

    // §2.5: identifiers with points between them, or nothing.
    private static bool IsKeyPath(string path)
    {
        Heap.StepText(path.Length);
        return path.Length == 0
            || Array.TrueForAll(
                path.Split('.'),
                static part =>
                    part.Length > 0
                    && !char.IsAsciiDigit(part[0])
                    && part.All(static c => c > 127 || c is '_' or '$' || char.IsAsciiLetterOrDigit(c))
            );
    }

    private JsValue PathValue(string[]? paths, bool isList) =>
        paths is null ? JsValue.Null
        : isList ? new JsArray(Realm.ArrayPrototype, [.. paths.Select(static path => (JsValue)path)]).AsValue()
        : paths[0];

    // Transactions.

    private JsValue Begin(DomDatabase database, ReadOnlySpan<JsValue> arguments)
    {
        const string Method = "transaction";
        const string Type = "IDBDatabase";
        string[] names;
        if (arguments[0].ObjectOrNull is { } list && list.Get(Realm.SymbolIterator).ObjectOrNull is JsFunction)
            names = [.. ListOf(arguments[0]).Select(item => Text(Realm, item)).Distinct()];
        else
            names = [Text(Realm, arguments[0])];
        string mode = Argument(arguments, 1) is { IsUndefined: false } given ? Text(Realm, given) : "readonly";
        if (mode is not ("readonly" or "readwrite" or "versionchange"))
            throw JsException.Type(
                $"Failed to execute 'transaction' on 'IDBDatabase': The provided value '{mode}' is not a valid enum value of type IDBTransactionMode."
            );
        string durability =
            Argument(arguments, 2).ObjectOrNull?.Get("durability") is { IsUndefined: false } wanted
            && Text(Realm, wanted) is "strict" or "relaxed"
                ? Text(Realm, wanted)
                : "default";
        if (database.Upgrade is not null)
            throw Error("InvalidStateError", Method, Type, "A version change transaction is running.");
        if (database.IsClosing)
            throw Error("InvalidStateError", Method, Type, "The database connection is closing.");
        if (names.Length == 0)
            throw Error("InvalidAccessError", Method, Type, "The storeNames parameter was empty.");
        if (!Array.TrueForAll(names, database.Data.Stores.ContainsKey))
            throw Error("NotFoundError", Method, Type, "One of the specified object stores was not found.");
        if (mode == "versionchange")
            throw JsException.Type(
                "Failed to execute 'transaction' on 'IDBDatabase': The mode provided ('versionchange') is not one of 'readonly' or 'readwrite'."
            );
        return Begin(database, mode, names, durability).AsValue();
    }

    private DomTransaction Begin(DomDatabase database, string mode, string[] names, string durability = "default")
    {
        Heap.Allocate(3 * Heap.ObjectBytes + (long)names.Length * IntPtr.Size);
        var transaction = new DomTransaction(_transactionPrototype, database, mode, names) { Durability = durability };
        database.Running++;
        _transactions.AddLast(transaction);
        _fresh.Add(transaction);
        Pump();
        return transaction;
    }

    private void AddTransaction(JsObject eventTarget)
    {
        const string Type = "IDBTransaction";
        JsObject p = _transactionPrototype = new JsObject(EventTargetPrototype);
        Interface(Type, p, eventTarget, null);
        Getter(p, "objectStoreNames", static (realm, self, _) => Of(realm).Names(Receiver<DomTransaction>(self).Scope));
        Getter(p, "mode", static (_, self, _) => Receiver<DomTransaction>(self).Mode);
        Getter(p, "durability", static (_, self, _) => Receiver<DomTransaction>(self).Durability);
        Getter(p, "db", static (_, self, _) => Receiver<DomTransaction>(self).Database.AsValue());
        Getter(p, "error", static (_, self, _) => Receiver<DomTransaction>(self).Error);
        Handlers(p, "abort", "complete", "error");
        Method(
            p,
            "objectStore",
            1,
            static (realm, self, arguments) =>
            {
                DomTransaction transaction = Receiver<DomTransaction>(self);
                RequireArguments(arguments, 1, "objectStore", Type);
                string name = Text(realm, arguments[0]);
                DomBindings dom = Of(realm);
                if (transaction.IsFinished)
                    throw dom.Error("InvalidStateError", "objectStore", Type, "The transaction has finished.");
                return transaction.Scope.Contains(name) && transaction.Database.Data.Stores.TryGetValue(name, out DbStore? store)
                    ? dom.StoreOf(transaction, store).AsValue()
                    : throw dom.Error("NotFoundError", "objectStore", Type, "The specified object store was not found.");
            }
        );
        Method(
            p,
            "abort",
            0,
            static (realm, self, _) =>
            {
                DomTransaction transaction = Receiver<DomTransaction>(self);
                if (transaction.IsFinished)
                    throw Of(realm).Error("InvalidStateError", "abort", Type, "The transaction has finished.");
                transaction.Abort(JsValue.Null);
                Of(realm).Pump();
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "commit",
            0,
            static (realm, self, _) =>
            {
                DomTransaction transaction = Receiver<DomTransaction>(self);
                if (transaction.IsFinished || !transaction.IsActive)
                    throw Of(realm)
                        .Error(
                            "InvalidStateError",
                            "commit",
                            Type,
                            transaction.IsFinished ? "The transaction has finished." : "The transaction is not active."
                        );
                transaction.IsCommitting = true;
                Of(realm).Pump();
                return JsValue.Undefined;
            }
        );
    }

    private DomObjectStore StoreOf(DomTransaction transaction, DbStore store)
    {
        if (transaction.Stores.TryGetValue(store, out DomObjectStore? known))
            return known;
        Heap.Allocate(Heap.ObjectBytes);
        return transaction.Stores[store] = new DomObjectStore(_storePrototype, transaction, store);
    }

    private DomDbIndex IndexOf(DomObjectStore store, DbIndex index)
    {
        if (store.Indexes.TryGetValue(index, out DomDbIndex? known))
            return known;
        Heap.Allocate(Heap.ObjectBytes);
        return store.Indexes[index] = new DomDbIndex(_indexPrototype, store, index);
    }

    // Stores and indexes.

    private T Usable<T>(JsValue self, string method, bool writes = false)
        where T : DomDbSource
    {
        T source = Receiver<T>(self);
        if (source.IsDeleted)
            throw Error("InvalidStateError", method, source.Type, "The object store has been deleted.");
        RequireActive(source.Transaction, method, source.Type);
        if (writes && source.Transaction.IsReadOnly)
            throw Error("ReadOnlyError", method, source.Type, "The transaction is read-only.");
        return source;
    }

    private JsValue Place(JsObject source, DomTransaction transaction, Func<JsValue> work, long held = 0)
    {
        Heap.Allocate(3 * Heap.ObjectBytes);
        return Place(new DomDbRequest(_dbRequestPrototype, source, transaction), work, held).AsValue();
    }

    private DomDbRequest Place(DomDbRequest request, Func<JsValue> work, long held = 0)
    {
        (request.Work, request.Held, request.IsDone) = (work, held, false);
        request.Transaction!.Requests.Enqueue(request);
        Pump();
        return request;
    }

    private void AddReading<T>(JsObject p, string type)
        where T : DomDbSource
    {
        Read(
            "get",
            isRequired: true,
            static (dom, source, range) =>
                FirstOf(source, range) is { } record ? dom.Realm.FromData(source.DataOf(record)) : JsValue.Undefined
        );
        Read(
            "getKey",
            isRequired: true,
            static (dom, source, range) => FirstOf(source, range)?.Primary.ToValue(dom.Realm) ?? JsValue.Undefined
        );
        Read("count", isRequired: false, static (_, source, range) => source.Records.To(range) - source.Records.From(range));
        All("getAll", static (dom, source, record) => dom.Realm.FromData(source.DataOf(record)));
        All("getAllKeys", static (dom, _, record) => record.Primary.ToValue(dom.Realm));
        All(
            "getAllRecords",
            static (dom, source, record) =>
                new DomDbRecord(
                    dom._recordPrototype,
                    record.Key.ToValue(dom.Realm),
                    record.Primary.ToValue(dom.Realm),
                    dom.Realm.FromData(source.DataOf(record))
                ).AsValue(),
            takesKey: false
        );
        Cursor("openCursor", hasValue: true);
        Cursor("openKeyCursor", hasValue: false);

        void Read(string name, bool isRequired, Func<DomBindings, DomDbSource, DbRange, JsValue> read) =>
            Method(
                p,
                name,
                isRequired ? 1 : 0,
                (realm, self, arguments) =>
                {
                    DomBindings dom = Of(realm);
                    Receiver<T>(self);
                    RequireArguments(arguments, isRequired ? 1 : 0, name, type);
                    T source = dom.Usable<T>(self, name);
                    DbRange range = dom.RangeOf(Argument(arguments, 0), name, type, isRequired);
                    return dom.Place(source, source.Transaction, () => read(dom, source, range), range.Bytes);
                }
            );

        void All(string name, Func<DomBindings, DomDbSource, DbRecord, JsValue> read, bool takesKey = true) =>
            Method(
                p,
                name,
                0,
                (realm, self, arguments) =>
                {
                    DomBindings dom = Of(realm);
                    T source = dom.Usable<T>(self, name);
                    (DbRange range, double most, string direction) = dom.AllOf(arguments, name, type, takesKey);
                    return dom.Place(
                        source,
                        source.Transaction,
                        () =>
                        {
                            var found = new List<JsValue>();
                            foreach (DbRecord record in InOrder(source.Records, range, direction))
                            {
                                Heap.Step();
                                Heap.Allocate(Heap.ValueBytes);
                                found.Add(read(dom, source, record));
                                if (found.Count == most)
                                    break;
                            }
                            return new JsArray(realm.ArrayPrototype, [.. found]).AsValue();
                        },
                        range.Bytes
                    );
                }
            );

        void Cursor(string name, bool hasValue) =>
            Method(
                p,
                name,
                0,
                (realm, self, arguments) =>
                {
                    DomBindings dom = Of(realm);
                    T source = dom.Usable<T>(self, name);
                    string direction = Argument(arguments, 1) is { IsUndefined: false } given ? Text(realm, given) : "next";
                    if (direction is not ("next" or "nextunique" or "prev" or "prevunique"))
                        throw JsException.Type(
                            $"Failed to execute '{name}' on '{type}': The provided value '{direction}' is not a valid enum value of type IDBCursorDirection."
                        );
                    DbRange range = dom.RangeOf(Argument(arguments, 0), name, type, isRequired: false);
                    Heap.Allocate(3 * Heap.ObjectBytes);
                    var request = new DomDbRequest(dom._dbRequestPrototype, source, source.Transaction);
                    var cursor = new DomCursor(
                        hasValue ? dom._valueCursorPrototype : dom._cursorPrototype,
                        realm,
                        source,
                        request,
                        range,
                        direction,
                        hasValue
                    );
                    return dom.Place(request, () => cursor.Move(1, null, null)).AsValue();
                }
            );
    }

    // IDBGetAllOptions, in whose place a key or a range can stand with the count behind it. A count of 0 is none.
    private (DbRange Range, double Most, string Direction) AllOf(
        ReadOnlySpan<JsValue> arguments,
        string method,
        string type,
        bool takesKey
    )
    {
        JsValue first = Argument(arguments, 0);
        if (
            first.ObjectOrNull is { } options
            && (!takesKey || options is not (DomKeyRange or JsDate or JsArray or JsArrayBuffer or JsBufferView))
        )
        {
            string failed = $"Failed to execute '{method}' on '{type}': Failed to read the ";
            double most = options.Get("count") is { IsUndefined: false } count ? Operations.ToNumber(Realm, count) : 0;
            if (Math.Truncate(most) is not (>= 0 and <= uint.MaxValue))
                throw JsException.Type(
                    $"{failed}'count' property from 'IDBGetAllOptions': Value is outside the 'unsigned long' value range."
                );
            string direction = options.Get("direction") is { IsUndefined: false } given ? Text(Realm, given) : "next";
            if (direction is not ("next" or "nextunique" or "prev" or "prevunique"))
                throw JsException.Type(
                    $"{failed}'direction' property from 'IDBGetAllOptions': The provided value '{RuntimeIssues.Cut(direction)}' is not a valid enum value of type IDBCursorDirection."
                );
            return (RangeOf(options.Get("query"), method, type, isRequired: false), Math.Truncate(most), direction);
        }
        if (!takesKey && !first.IsNullish)
            throw JsException.Type(
                $"Failed to execute '{method}' on '{type}': The provided value is not of type 'IDBGetAllOptions'."
            );
        double limit = Argument(arguments, 1) is { IsUndefined: false } number ? Operations.ToNumber(Realm, number) : 0;
        return (RangeOf(first, method, type, isRequired: false), limit >= 1 ? Math.Truncate(limit) : 0, "next");
    }

    // The records of a range as a cursor of that direction comes by them.
    private static IEnumerable<DbRecord> InOrder(DbRecords records, DbRange range, string direction)
    {
        (int from, int to) = (records.From(range), records.To(range));
        bool isUnique = direction.EndsWith("unique", StringComparison.Ordinal);
        if (!direction.StartsWith("prev", StringComparison.Ordinal))
        {
            for (int at = from; at < to; at = isUnique ? records.After(records[at].Key, null) : at + 1)
                yield return records[at];
            yield break;
        }
        for (int at = to - 1; at >= from; at--)
        {
            // Of those with one key, the first.
            if (isUnique)
                at = records.Before(records[at].Key, null) + 1;
            yield return records[at];
        }
    }

    private static DbRecord? FirstOf(DomDbSource source, DbRange range)
    {
        int at = source.Records.From(range);
        return at < source.Records.To(range) ? source.Records[at] : null;
    }

    private void AddRecord()
    {
        JsObject p = _recordPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("IDBRecord", p, null, null);
        Getter(p, "key", static (_, self, _) => Receiver<DomDbRecord>(self).Key);
        Getter(p, "primaryKey", static (_, self, _) => Receiver<DomDbRecord>(self).Primary);
        Getter(p, "value", static (_, self, _) => Receiver<DomDbRecord>(self).Value);
    }

    private void AddStore()
    {
        const string Type = "IDBObjectStore";
        JsObject p = _storePrototype = new JsObject(Realm.ObjectPrototype);
        Interface(Type, p, null, null);
        Getter(
            p,
            "name",
            static (_, self, _) => Receiver<DomObjectStore>(self).Store.Name,
            static (realm, self, arguments) =>
            {
                DomObjectStore store = Receiver<DomObjectStore>(self);
                Dictionary<string, DbStore> all = store.Transaction.Database.Data.Stores;
                return Of(realm)
                    .Rename(
                        store,
                        Text(realm, Argument(arguments, 0)),
                        "The object store has been deleted.",
                        "An object store with the specified name already exists.",
                        all,
                        store.Store,
                        store.Store.Name,
                        static (renamed, name) => renamed.Name = name
                    );
            }
        );
        Getter(
            p,
            "keyPath",
            static (realm, self, _) =>
                Receiver<DomObjectStore>(self).Store is var store ? Of(realm).PathValue(store.Paths, store.IsList) : default
        );
        Getter(p, "autoIncrement", static (_, self, _) => Receiver<DomObjectStore>(self).Store.Generates);
        Getter(p, "transaction", static (_, self, _) => Receiver<DomObjectStore>(self).Transaction.AsValue());
        Getter(p, "indexNames", static (realm, self, _) => Of(realm).Names(Receiver<DomObjectStore>(self).Store.Indexes.Keys));
        AddReading<DomObjectStore>(p, Type);
        foreach (string name in new[] { "put", "add" })
            Method(
                p,
                name,
                1,
                (realm, self, arguments) =>
                {
                    DomBindings dom = Of(realm);
                    Receiver<DomObjectStore>(self);
                    RequireArguments(arguments, 1, name, Type);
                    DomObjectStore store = dom.Usable<DomObjectStore>(self, name, writes: true);
                    JsValue key = Argument(arguments, 1);
                    return dom.Write(store, store, arguments[0], key, null, name, Type, replaces: name == "put");
                }
            );
        Method(
            p,
            "delete",
            1,
            static (realm, self, arguments) =>
            {
                DomBindings dom = Of(realm);
                Receiver<DomObjectStore>(self);
                RequireArguments(arguments, 1, "delete", Type);
                DomObjectStore store = dom.Usable<DomObjectStore>(self, "delete", writes: true);
                DbRange range = dom.RangeOf(arguments[0], "delete", Type, isRequired: true);
                return dom.Place(
                    store,
                    store.Transaction,
                    () =>
                    {
                        while (FirstOf(store, range) is { } record)
                            dom.Remove(store, record);
                        return JsValue.Undefined;
                    },
                    range.Bytes
                );
            }
        );
        Method(
            p,
            "clear",
            0,
            static (realm, self, _) =>
            {
                DomObjectStore store = Of(realm).Usable<DomObjectStore>(self, "clear", writes: true);
                return Of(realm)
                    .Place(
                        store,
                        store.Transaction,
                        () =>
                        {
                            Clear(store);
                            return JsValue.Undefined;
                        }
                    );
            }
        );
        Method(
            p,
            "index",
            1,
            static (realm, self, arguments) =>
            {
                DomObjectStore store = Receiver<DomObjectStore>(self);
                DomBindings dom = Of(realm);
                RequireArguments(arguments, 1, "index", Type);
                if (store.IsDeleted)
                    throw dom.Error("InvalidStateError", "index", Type, "The object store has been deleted.");
                if (store.Transaction.IsFinished)
                    throw dom.Error("InvalidStateError", "index", Type, "The transaction has finished.");
                return store.Store.Indexes.TryGetValue(Text(realm, arguments[0]), out DbIndex? index)
                    ? dom.IndexOf(store, index).AsValue()
                    : throw dom.Error("NotFoundError", "index", Type, "The specified index was not found.");
            }
        );
        Method(
            p,
            "createIndex",
            2,
            static (realm, self, arguments) =>
            {
                DomObjectStore store = Receiver<DomObjectStore>(self);
                RequireArguments(arguments, 2, "createIndex", Type);
                return Of(realm).CreateIndex(store, arguments);
            }
        );
        Method(
            p,
            "deleteIndex",
            1,
            static (realm, self, arguments) =>
            {
                DomObjectStore store = Receiver<DomObjectStore>(self);
                DomBindings dom = Of(realm);
                RequireArguments(arguments, 1, "deleteIndex", Type);
                string name = Text(realm, arguments[0]);
                DomTransaction change = dom.ChangeOf(store.Transaction.Database, "deleteIndex", Type);
                if (store.IsDeleted)
                    throw dom.Error("InvalidStateError", "deleteIndex", Type, "The object store has been deleted.");
                if (!store.Store.Indexes.Remove(name, out DbIndex? index))
                    throw dom.Error("NotFoundError", "deleteIndex", Type, "The specified index was not found.");
                change.Changed(() => store.Store.Indexes[name] = index, index.Bytes, () => index.Records = new DbRecords());
                return JsValue.Undefined;
            }
        );
    }

    // Gives a store or an index another name while the version changes, until the transaction is taken back.
    private JsValue Rename<T>(
        DomDbSource source,
        string name,
        string gone,
        string taken,
        Dictionary<string, T> all,
        T item,
        string old,
        Action<T, string> set
    )
    {
        DomTransaction transaction = source.Transaction;
        if (source.IsDeleted)
            throw Refused("InvalidStateError", gone);
        if (transaction.Mode != "versionchange")
            throw Refused("InvalidStateError", "The database is not running a version change transaction.");
        if (transaction.IsFinished || !transaction.IsActive)
            throw Refused(
                "TransactionInactiveError",
                transaction.IsFinished ? "The transaction has finished." : "The transaction is not active."
            );
        if (name == old)
            return JsValue.Undefined;
        if (all.ContainsKey(name))
            throw Refused("ConstraintError", taken);
        Take(old, name);
        transaction.Changed(() => Take(name, old), Heap.StringBytes(old.Length));
        return JsValue.Undefined;

        void Take(string from, string to)
        {
            all.Remove(from);
            all[to] = item;
            set(item, to);
        }

        JsException Refused(string error, string message) =>
            Realm.DomException(error, $"Failed to set the 'name' property on '{source.Type}': {message}");
    }

    private static void Clear(DomObjectStore store)
    {
        DbStore data = store.Store;
        DbRecords records = data.Records;
        (DbIndex Index, DbRecords Records)[] indexes = [.. data.Indexes.Values.Select(index => (index, index.Records))];
        store.Transaction.Changed(
            () =>
            {
                data.Records = records;
                foreach ((DbIndex index, DbRecords old) in indexes)
                    index.Records = old;
            },
            data.Bytes
        );
        data.Records = new DbRecords();
        foreach ((DbIndex index, _) in indexes)
            index.Records = new DbRecords();
    }

    private JsValue CreateIndex(DomObjectStore store, ReadOnlySpan<JsValue> arguments)
    {
        const string Method = "createIndex";
        const string Type = "IDBObjectStore";
        string name = Text(Realm, arguments[0]);
        (string[] paths, bool isList) = PathsOf(arguments[1]);
        JsObject? options = Options(
            Argument(arguments, 2),
            "Failed to execute 'createIndex' on 'IDBObjectStore': The provided value is not of type 'IDBIndexParameters'."
        );
        bool isUnique = options?.Get("unique") is { } unique && Operations.ToBoolean(unique);
        bool isMulti = options?.Get("multiEntry") is { } multi && Operations.ToBoolean(multi);
        DomTransaction change = ChangeOf(store.Transaction.Database, Method, Type);
        if (store.IsDeleted)
            throw Error("InvalidStateError", Method, Type, "The object store has been deleted.");
        if (store.Store.Indexes.ContainsKey(name))
            throw Error("ConstraintError", Method, Type, "An index with the specified name already exists.");
        if (!Array.TrueForAll(paths, IsKeyPath))
            throw Error("SyntaxError", Method, Type, "The keyPath argument contains an invalid key path.");
        if (isMulti && isList)
            throw Error(
                "InvalidAccessError",
                Method,
                Type,
                "The keyPath argument was an array and the multiEntry option is true."
            );
        Heap.Allocate(4 * Heap.ObjectBytes);
        var index = new DbIndex(name, paths, isList, isUnique, isMulti);
        store.Store.Indexes[name] = index;
        change.Changed(() => store.Store.Indexes.Remove(name));
        for (int i = 0; i < store.Records.Count; i++)
        {
            DbRecord record = store.Records[i];
            foreach (DbKey key in KeysOf(index, Realm.FromData(record.Data!)))
            {
                if (isUnique && index.Records.Find(key) is not null)
                {
                    change.Abort(Realm.Materialize(NotUnique(index)));
                    Pump();
                    return IndexOf(store, index).AsValue();
                }
                index.Records.Add(new DbRecord(key, record.Primary, null));
            }
        }
        return IndexOf(store, index).AsValue();
    }

    private JsException NotUnique(DbIndex index) =>
        Realm.DomException(
            "ConstraintError",
            $"Unable to add key to index '{index.Name}': at least one key does not satisfy the uniqueness requirements."
        );

    private void AddIndex()
    {
        const string Type = "IDBIndex";
        JsObject p = _indexPrototype = new JsObject(Realm.ObjectPrototype);
        Interface(Type, p, null, null);
        Getter(
            p,
            "name",
            static (_, self, _) => Receiver<DomDbIndex>(self).Index.Name,
            static (realm, self, arguments) =>
            {
                DomDbIndex index = Receiver<DomDbIndex>(self);
                return Of(realm)
                    .Rename(
                        index,
                        Text(realm, Argument(arguments, 0)),
                        "The index or its object store has been deleted.",
                        "An index with the specified name already exists.",
                        index.Store.Indexes,
                        index.Index,
                        index.Index.Name,
                        static (renamed, name) => renamed.Name = name
                    );
            }
        );
        Getter(p, "objectStore", static (_, self, _) => Receiver<DomDbIndex>(self).ObjectStore.AsValue());
        Getter(
            p,
            "keyPath",
            static (realm, self, _) =>
                Receiver<DomDbIndex>(self).Index is var index ? Of(realm).PathValue(index.Paths, index.IsList) : default
        );
        Getter(p, "multiEntry", static (_, self, _) => Receiver<DomDbIndex>(self).Index.IsMulti);
        Getter(p, "unique", static (_, self, _) => Receiver<DomDbIndex>(self).Index.IsUnique);
        AddReading<DomDbIndex>(p, Type);
    }

    // The value at a path of a copied object, or null where there is none (§7.1).
    private static JsValue? Evaluate(JsValue value, string path)
    {
        if (path.Length == 0)
            return value;
        Heap.StepText(path.Length);
        foreach (string part in path.Split('.'))
        {
            Heap.Step();
            if (value.IsString && part == "length")
                value = value.StringLength;
            else if (
                value.ObjectOrNull is { } item
                && item.TryGetOwnProperty(part, out PropertyDescriptor found)
                && !found.IsAccessor
            )
                value = found.Value;
            else
                return null;
        }
        return value;
    }

    private JsValue? Evaluate(JsValue value, string[] paths, bool isList)
    {
        if (!isList)
            return Evaluate(value, paths[0]);
        var found = new JsValue[paths.Length];
        for (int i = 0; i < paths.Length; i++)
        {
            if (Evaluate(value, paths[i]) is not { } item)
                return null;
            found[i] = item;
        }
        return new JsArray(Realm.ArrayPrototype, found).AsValue();
    }

    private List<DbKey> KeysOf(DbIndex index, JsValue value)
    {
        var keys = new List<DbKey>();
        if (Evaluate(value, index.Paths, index.IsList) is not { } found)
            return keys;
        if (DbKey.From(found) is { } whole && !(index.IsMulti && whole.Items is not null))
            keys.Add(whole);
        else if (index.IsMulti && found.ObjectOrNull is JsArray)
        {
            var seen = new SortedSet<DbKey>();
            foreach (JsValue item in ListOf(found))
                if (DbKey.From(item) is { } key && seen.Add(key))
                    keys.Add(key);
        }
        return keys;
    }

    // Puts a value into a store for a store's method or a cursor, whose record it then replaces.
    private JsValue Write(
        JsObject source,
        DomObjectStore store,
        JsValue value,
        JsValue given,
        DbKey? cursorKey,
        string method,
        string type,
        bool replaces
    )
    {
        DbStore data = store.Store;
        DbKey? key = cursorKey;
        if (key is null)
        {
            if (data.Paths is not null && !given.IsUndefined)
                throw Error("DataError", method, type, "The object store uses in-line keys and the key parameter was provided.");
            if (data.Paths is null && !data.Generates && given.IsUndefined)
                throw Error(
                    "DataError",
                    method,
                    type,
                    "The object store uses out-of-line keys and has no key generator and the key parameter was not provided."
                );
            if (!given.IsUndefined)
                key = KeyOf(given, method, type);
        }
        ClonedData copy = Realm.ToData(value, $"Failed to execute '{method}' on '{type}': ");
        if (data.Paths is { } paths)
        {
            JsValue seen = Realm.FromData(copy);
            DbKey? own = null;
            if (Evaluate(seen, paths, data.IsList) is { } found)
                own =
                    DbKey.From(found)
                    ?? throw Error(
                        "DataError",
                        method,
                        type,
                        "Evaluating the object store's key path yielded a value that is not a valid key."
                    );
            else if (!data.Generates || cursorKey is not null)
                throw Error("DataError", method, type, "Evaluating the object store's key path did not yield a value.");
            else if (!CanHold(seen, paths[0]))
                throw Error("DataError", method, type, "A generated key could not be inserted into the value.");
            if (cursorKey is not null && own!.CompareTo(cursorKey) != 0)
                throw Error(
                    "DataError",
                    method,
                    type,
                    "The effective object store of this cursor uses in-line keys and evaluating the key path of the value parameter results in a different value than the cursor's effective key."
                );
            key = own;
        }
        return Place(source, store.Transaction, () => Put(store, copy, key, replaces), copy.Bytes + (key?.Bytes ?? 0));
    }

    private static bool CanHold(JsValue value, string path)
    {
        Heap.StepText(path.Length);
        string[] parts = path.Split('.');
        for (int i = 0; i < parts.Length; i++)
        {
            Heap.Step();
            if (value.ObjectOrNull is not { } item)
                return false;
            if (i == parts.Length - 1 || !item.TryGetOwnProperty(parts[i], out PropertyDescriptor found))
                return true;
            value = found.Value;
        }
        return false;
    }

    private JsValue Put(DomObjectStore store, ClonedData copy, DbKey? key, bool replaces)
    {
        DbStore data = store.Store;
        if (key is null)
        {
            if (data.Next > MaxMadeKey)
                throw Realm.DomException("ConstraintError", "Maximum key generator value reached.");
            key = DbKey.Of(data.Next);
            if (data.Paths is { } paths)
                copy = WithKey(copy, paths[0], key);
        }
        DbRecord? old = data.Records.Find(key);
        if (old is not null && !replaces)
            throw Realm.DomException("ConstraintError", "Key already exists in the object store.");
        var entries = new List<(DbIndex Index, DbKey Key)>();
        if (data.Indexes.Count > 0)
        {
            JsValue value = Realm.FromData(copy);
            foreach (DbIndex index in data.Indexes.Values)
            foreach (DbKey entry in KeysOf(index, value))
            {
                if (index.IsUnique && index.Records.Find(entry) is { } other && other.Primary.CompareTo(key) != 0)
                    throw NotUnique(index);
                entries.Add((index, entry));
            }
        }
        if (old is { } gone)
            Remove(store, gone);
        var record = new DbRecord(key, key, copy);
        store.Transaction.Changed(() => TakeOut(data, record, entries));
        data.Records.Add(record);
        foreach ((DbIndex index, DbKey entry) in entries)
            index.Records.Add(new DbRecord(entry, key, null));
        if (data.Generates && key.Number is { } number && number >= data.Next)
            SetNext(store, number >= MaxMadeKey ? double.PositiveInfinity : Math.Floor(number) + 1);
        return key.ToValue(Realm);
    }

    private static void SetNext(DomObjectStore store, double next)
    {
        double before = store.Store.Next;
        store.Store.Next = next;
        store.Transaction.Changed(() => store.Store.Next = before);
    }

    private ClonedData WithKey(ClonedData copy, string path, DbKey key)
    {
        JsValue value = Realm.FromData(copy);
        JsObject at = value.AsObject;
        string[] parts = path.Split('.');
        foreach (string part in parts[..^1])
        {
            if (!at.TryGetOwnProperty(part, out PropertyDescriptor found))
            {
                var made = new JsObject(Realm.ObjectPrototype);
                at.Add(part, made.AsValue(), PropertyFlags.Default);
                at = made;
            }
            else
                at = found.Value.AsObject;
        }
        at.Add(parts[^1], key.ToValue(Realm), PropertyFlags.Default);
        return Realm.ToData(value, "");
    }

    private void Remove(DomObjectStore store, DbRecord record)
    {
        DbStore data = store.Store;
        var entries = new List<(DbIndex Index, DbKey Key)>();
        if (data.Indexes.Count > 0)
        {
            JsValue value = Realm.FromData(record.Data!);
            foreach (DbIndex index in data.Indexes.Values)
            foreach (DbKey entry in KeysOf(index, value))
                entries.Add((index, entry));
        }
        store.Transaction.Changed(
            () =>
            {
                data.Records.Add(record);
                foreach ((DbIndex index, DbKey entry) in entries)
                    index.Records.Add(new DbRecord(entry, record.Primary, null));
            },
            record.Bytes + entries.Sum(static entry => entry.Key.Bytes)
        );
        TakeOut(data, record, entries);
    }

    private static void TakeOut(DbStore data, DbRecord record, List<(DbIndex Index, DbKey Key)> entries)
    {
        data.Records.Remove(record.Key, record.Primary);
        foreach ((DbIndex index, DbKey entry) in entries)
            index.Records.Remove(entry, record.Primary);
    }

    // Cursors.

    private void AddCursor()
    {
        const string Type = "IDBCursor";
        JsObject p = _cursorPrototype = new JsObject(Realm.ObjectPrototype);
        NativeFunction cursors = Interface(Type, p, null, null);
        Getter(p, "source", static (_, self, _) => Receiver<DomCursor>(self).Source.AsValue());
        Getter(p, "direction", static (_, self, _) => Receiver<DomCursor>(self).Direction);
        Getter(p, "key", static (_, self, _) => Receiver<DomCursor>(self).KeyValue);
        Getter(p, "primaryKey", static (_, self, _) => Receiver<DomCursor>(self).PrimaryValue);
        Getter(p, "request", static (_, self, _) => Receiver<DomCursor>(self).Request.AsValue());
        Method(
            p,
            "advance",
            1,
            static (realm, self, arguments) =>
            {
                DomCursor cursor = Receiver<DomCursor>(self);
                RequireArguments(arguments, 1, "advance", Type);
                double count = Math.Truncate(Operations.ToNumber(realm, arguments[0]));
                if (!(count is >= 0 and <= uint.MaxValue))
                    throw JsException.Type(
                        "Failed to execute 'advance' on 'IDBCursor': Value is outside the 'unsigned long' value range."
                    );
                if (count == 0)
                    throw JsException.Type(
                        "Failed to execute 'advance' on 'IDBCursor': A count argument with value 0 (zero) was supplied, must be greater than 0."
                    );
                return Of(realm).Go(cursor, "advance", count, null, null);
            }
        );
        Method(
            p,
            "continue",
            0,
            static (realm, self, arguments) =>
            {
                DomCursor cursor = Receiver<DomCursor>(self);
                DomBindings dom = Of(realm);
                dom.RequireThere(cursor, "continue");
                if (Argument(arguments, 0) is not { IsUndefined: false } given)
                    return dom.Go(cursor, "continue", 1, null, null);
                DbKey key = dom.KeyOf(given, "continue", Type);
                if (!cursor.IsAhead(key))
                    throw dom.Error("DataError", "continue", Type, Behind(cursor));
                return dom.Go(cursor, "continue", 1, key, null);
            }
        );
        Method(
            p,
            "continuePrimaryKey",
            2,
            static (realm, self, arguments) =>
            {
                const string Method = "continuePrimaryKey";
                DomCursor cursor = Receiver<DomCursor>(self);
                DomBindings dom = Of(realm);
                RequireArguments(arguments, 2, Method, Type);
                if (cursor.Source is not DomDbIndex || cursor.Direction is not ("next" or "prev"))
                    throw dom.Error(
                        "InvalidAccessError",
                        Method,
                        Type,
                        cursor.Source is DomDbIndex
                            ? "The cursor's direction is not 'next' or 'prev'."
                            : "The cursor's source is not an index."
                    );
                dom.RequireThere(cursor, Method);
                DbKey key = dom.KeyOf(arguments[0], Method, Type);
                DbKey primary = dom.KeyOf(arguments[1], Method, Type);
                int order = key.CompareTo(cursor.Key);
                int second = primary.CompareTo(cursor.Primary);
                bool isAhead =
                    cursor.Direction == "next" ? order > 0 || order == 0 && second > 0 : order < 0 || order == 0 && second < 0;
                if (!isAhead)
                    throw dom.Error("DataError", Method, Type, Behind(cursor));
                return dom.Go(cursor, Method, 1, key, primary);
            }
        );
        Method(
            p,
            "update",
            1,
            static (realm, self, arguments) =>
            {
                DomCursor cursor = Receiver<DomCursor>(self);
                DomBindings dom = Of(realm);
                RequireArguments(arguments, 1, "update", Type);
                DomObjectStore store = dom.RequireWritable(cursor, "update");
                return dom.Write(cursor, store, arguments[0], JsValue.Undefined, cursor.Primary, "update", Type, replaces: true);
            }
        );
        Method(
            p,
            "delete",
            0,
            static (realm, self, _) =>
            {
                DomCursor cursor = Receiver<DomCursor>(self);
                DomBindings dom = Of(realm);
                DomObjectStore store = dom.RequireWritable(cursor, "delete");
                DbKey key = cursor.Primary!;
                return dom.Place(
                    cursor,
                    store.Transaction,
                    () =>
                    {
                        if (store.Records.Find(key) is { } record)
                            dom.Remove(store, record);
                        return JsValue.Undefined;
                    }
                );
            }
        );
        JsObject withValue = _valueCursorPrototype = new JsObject(p);
        Interface("IDBCursorWithValue", withValue, cursors, null);
        Getter(withValue, "value", static (_, self, _) => Receiver<DomCursor>(self).Value);
    }

    private static string Behind(DomCursor cursor) =>
        $"The parameter is {(cursor.Direction.StartsWith("prev", StringComparison.Ordinal) ? "greater" : "less")} than or equal to this cursor's position.";

    private void RequireThere(DomCursor cursor, string method)
    {
        RequireActive(cursor.Source.Transaction, method, "IDBCursor");
        if (cursor.Source.IsDeleted)
            throw Error(
                "InvalidStateError",
                method,
                "IDBCursor",
                "The cursor's source or effective object store has been deleted."
            );
        if (!cursor.IsThere)
            throw Error("InvalidStateError", method, "IDBCursor", "The cursor is being iterated or has iterated past its end.");
    }

    private DomObjectStore RequireWritable(DomCursor cursor, string method)
    {
        RequireActive(cursor.Source.Transaction, method, "IDBCursor");
        if (cursor.Source.Transaction.IsReadOnly)
            throw Error("ReadOnlyError", method, "IDBCursor", $"The record may not be {method}d inside a read-only transaction.");
        RequireThere(cursor, method);
        if (!cursor.HasValue)
            throw Error("InvalidStateError", method, "IDBCursor", "The cursor is a key cursor.");
        return cursor.Source as DomObjectStore ?? ((DomDbIndex)cursor.Source).ObjectStore;
    }

    private JsValue Go(DomCursor cursor, string method, double count, DbKey? to, DbKey? toPrimary)
    {
        RequireThere(cursor, method);
        cursor.IsThere = false;
        Place(cursor.Request, () => cursor.Move(count, to, toPrimary), (to?.Bytes ?? 0) + (toPrimary?.Bytes ?? 0));
        return JsValue.Undefined;
    }

    // The order of things.

    private void Pump()
    {
        if (_isPumping || _transactions.Count + _openings.Count == 0)
            return;
        _isPumping = true;
        QueueTask(RunDatabases);
    }

    // Some tasks at once: a page that asks for a database a hundred times does not wait a hundred turns.
    private void RunDatabases()
    {
        TimeSpan until = Page.Now + DatabaseTurn;
        bool works = true;
        for (int i = 0; works && i < MaxStepsAtOnce && IsRunnable && (i == 0 || Page.Now < until); i++)
            works = RunStep();
        _isPumping = false;
        if (works && IsRunnable)
            Pump();
    }

    // One step: what an opening waits for, or the next request of the first transaction. False when there is none.
    private bool RunStep()
    {
        foreach (DomTransaction transaction in _fresh)
            transaction.IsActive = false;
        _fresh.Clear();
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (LinkedListNode<DbOpening>? node = _openings.First; node is not null; node = node.Next)
            if (names.Add(node.Value.Name) && Open(node))
                return true;
        if (_transactions.First is not { } first)
            return false;
        Run(first);
        return true;
    }

    private DomEvent Tell(
        ListenerTarget target,
        string type,
        EventInterface kind,
        params ReadOnlySpan<(string Name, JsValue Value)> values
    )
    {
        DomEvent e = Make(kind, type, bubbles: false, cancelable: false, trusted: true, values);
        Hear(e, target);
        return e;
    }

    // False when a listener canceled it.
    private bool Hear(DomEvent e, ListenerTarget target)
    {
        bool stands = Dispatch(e, null, target);
        Checkpoint();
        return stands;
    }

    private DomEvent ErrorEvent() => Make(EventInterface.Event, "error", bubbles: true, cancelable: true);

    private void Run(LinkedListNode<DomTransaction> node)
    {
        DomTransaction transaction = node.Value;
        if (transaction.IsAborted)
        {
            // One that a limit ends goes on in the next step.
            bool hasMore = true;
            RunTask(() => hasMore = transaction.Undo());
            if (hasMore)
                return;
            if (transaction.Requests.TryDequeue(out DomDbRequest? stopped))
            {
                (stopped.IsDone, stopped.Work, stopped.Result) = (true, null, JsValue.Undefined);
                stopped.Error = AbortedError();
                Hear(ErrorEvent(), stopped);
                return;
            }
            End(node);
            Hear(Make(EventInterface.Event, "abort", bubbles: true, cancelable: false), transaction);
            return;
        }
        if (!transaction.Requests.TryDequeue(out DomDbRequest? request))
        {
            End(node);
            Hear(Make(EventInterface.Event, "complete", bubbles: false, cancelable: false), transaction);
            return;
        }
        (Func<JsValue> work, request.Work) = (request.Work!, null);
        JsValue? refusal = null;
        ScriptResult result = Engine.RunTask(() =>
        {
            try
            {
                return work();
            }
            catch (JsException e)
            {
                refusal = Realm.Materialize(e);
                return JsValue.Undefined;
            }
        });
        request.Held = 0;
        if (result.Error is { } ended)
        {
            Failed(ended);
            refusal = AbortedError();
        }
        (request.IsDone, request.Result, request.Error) = (true, result.Value, refusal ?? JsValue.Null);
        // Its handlers may go on with the transaction.
        transaction.IsActive = !transaction.IsCommitting;
        DomEvent told = refusal is null ? Make(EventInterface.Event, "success", bubbles: false, cancelable: false) : ErrorEvent();
        bool stands = Hear(told, request);
        if (told.HasThrown && !transaction.IsCommitting)
            transaction.Abort(UncaughtError());
        // One that a limit has ended can have written a part, so no listener keeps its transaction.
        else if (refusal is { } error && (stands || result.Error is not null))
            transaction.Abort(error);
        transaction.IsActive = false;
    }

    // §5.9: what a listener throws ends the transaction.
    private JsValue UncaughtError() =>
        Realm.NewDomException(Realm.DomExceptionPrototype, "AbortError", "Uncaught exception in event handler.");

    private JsValue AbortedError() =>
        Realm.NewDomException(
            Realm.DomExceptionPrototype,
            "AbortError",
            "The transaction was aborted, so the request cannot be fulfilled."
        );

    private void End(LinkedListNode<DomTransaction> node)
    {
        DomTransaction transaction = node.Value;
        _transactions.Remove(node);
        transaction.End();
        DomDatabase database = transaction.Database;
        database.Running--;
        if (ReferenceEquals(database.Upgrade, transaction))
        {
            database.Upgrade = null;
            if (transaction.IsAborted)
            {
                database.IsClosing = true;
                database.Version = database.Data.Version;
            }
        }
        LetGo(database);
    }

    // A connection that was closed is gone once its last transaction has ended.
    private void LetGo(DomDatabase database)
    {
        if (!database.IsClosing || database.Running > 0)
            return;
        if (database.Data.Connections.Remove(database))
            Pump();
    }

    // Goes on with an opening; false while it waits for others.
    private bool Open(LinkedListNode<DbOpening> node)
    {
        DbOpening opening = node.Value;
        DomDbRequest request = opening.Request;
        DbDatabase? data = _databases.GetValueOrDefault(opening.Name);
        if (opening.Stage == OpeningStage.Upgrading)
        {
            DomDatabase connection = opening.Connection!;
            if (connection.Upgrade is not null)
                return false;
            bool isAborted = request.Transaction!.IsAborted;
            request.Transaction = null;
            if (isAborted && data is { Version: 0 })
                _databases.Remove(opening.Name);
            if (isAborted || connection.IsClosing)
                Refuse(
                    node,
                    "AbortError",
                    isAborted
                        ? "Version change transaction was aborted in upgradeneeded event handler."
                        : "The connection was closed."
                );
            else
                Succeed(node, connection.AsValue(), EventInterface.Event);
            return true;
        }
        double version = opening.Version ?? Math.Max(1, data?.Version ?? 0);
        if (!opening.Deletes && data is not null && data.Version >= version)
        {
            if (data.Version > version)
                Refuse(
                    node,
                    "VersionError",
                    $"The requested version ({NumberFormatter.ToString(version)}) is less than the existing version ({NumberFormatter.ToString(data.Version)})."
                );
            else
                Succeed(node, Connect(data, version).AsValue(), EventInterface.Event);
            return true;
        }
        double before = data?.Version ?? 0;
        JsValue after = opening.Deletes ? JsValue.Null : version;
        if (data is { Connections.Count: > 0 })
        {
            if (opening.Stage == OpeningStage.Blocked)
                return false;
            opening.Stage = OpeningStage.Asking;
            opening.Asked ??= new Queue<DomDatabase>(data.Connections);
            if (!opening.Asked.TryDequeue(out DomDatabase? other))
            {
                opening.Stage = OpeningStage.Blocked;
                Tell(request, "blocked", EventInterface.VersionChange, ("oldVersion", before), ("newVersion", after));
            }
            else if (!other.IsClosing)
                Tell(other, "versionchange", EventInterface.VersionChange, ("oldVersion", before), ("newVersion", after));
            return true;
        }
        if (opening.Deletes)
        {
            if (_databases.Remove(opening.Name, out DbDatabase? gone))
                foreach (DbStore store in gone.Stores.Values)
                    store.Empty();
            Succeed(node, JsValue.Undefined, EventInterface.VersionChange, ("oldVersion", before), ("newVersion", after));
            return true;
        }
        data ??= _databases[opening.Name] = new DbDatabase(opening.Name);
        DomDatabase made = opening.Connection = Connect(data, version);
        DomTransaction change = made.Upgrade = Begin(made, "versionchange", []);
        data.Version = version;
        change.Changed(() => data.Version = before);
        opening.Stage = OpeningStage.Upgrading;
        (request.Transaction, request.Result, request.IsDone) = (change, made.AsValue(), true);
        if (Tell(request, "upgradeneeded", EventInterface.VersionChange, ("oldVersion", before), ("newVersion", after)).HasThrown)
            change.Abort(UncaughtError());
        _fresh.Remove(change);
        change.IsActive = false;
        return true;
    }

    private DomDatabase Connect(DbDatabase data, double version)
    {
        var connection = new DomDatabase(_databasePrototype, data, version);
        data.Connections.Add(connection);
        return connection;
    }

    private void Succeed(
        LinkedListNode<DbOpening> node,
        JsValue result,
        EventInterface kind,
        params ReadOnlySpan<(string Name, JsValue Value)> values
    )
    {
        _openings.Remove(node);
        DomDbRequest request = node.Value.Request;
        (request.IsDone, request.Result) = (true, result);
        Tell(request, "success", kind, values);
    }

    private void Refuse(LinkedListNode<DbOpening> node, string name, string message)
    {
        _openings.Remove(node);
        DomDbRequest request = node.Value.Request;
        (request.IsDone, request.Result) = (true, JsValue.Undefined);
        request.Error = Realm.NewDomException(Realm.DomExceptionPrototype, name, message);
        Hear(ErrorEvent(), request);
    }

    private void TraceDatabases(HeapTracer tracer)
    {
        foreach (DbDatabase database in _databases.Values)
        {
            tracer.Add(database.Bytes);
            foreach (DomDatabase connection in database.Connections)
                tracer.Visit(connection);
        }
        foreach (DomTransaction transaction in _transactions)
            tracer.Visit(transaction);
        foreach (DbOpening opening in _openings)
        {
            tracer.Add(Heap.ObjectBytes + Heap.StringBytes(opening.Name.Length));
            tracer.Visit(opening.Request);
            tracer.Visit(opening.Connection);
            foreach (DomDatabase other in opening.Asked ?? [])
                tracer.Visit(other);
        }
    }
}
