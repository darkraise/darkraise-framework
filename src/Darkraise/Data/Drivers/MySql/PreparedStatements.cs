using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// A connection's statements keyed by SQL text, least recently used first out, up to Max Auto Prepare (spec §3.4):
// each a server statement id with its parameter count and the parsed column definitions of its last execute, or a
// statement the server refused to prepare, which runs through COM_QUERY. A statement leaving the cache is closed by
// a COM_STMT_CLOSE the connection writes at the head of its next write.
[Experimental("DRDATA001")]
internal sealed class PreparedStatements(int capacity)
{
    private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.Ordinal);

    // The most recently used first.
    private readonly LinkedList<Entry> _order = new();

    internal int Count => _entries.Count;

    // Marks the statement as the most recently used.
    internal bool TryGet(string sql, [NotNullWhen(true)] out Entry? entry)
    {
        if (!_entries.TryGetValue(sql, out LinkedListNode<Entry>? node))
        {
            entry = null;
            return false;
        }

        if (node.Previous is not null)
        {
            _order.Remove(node);
            _order.AddFirst(node);
        }

        entry = node.Value;
        return true;
    }

    // The entry without touching the order, for tests.
    internal Entry? Find(string sql) => _entries.TryGetValue(sql, out LinkedListNode<Entry>? node) ? node.Value : null;

    // A statement the server prepared. With no room the least recently used leaves, its id added to closes; with a
    // capacity of 0 nothing is kept, and the caller closes the returned statement after executing it.
    internal Entry Add(string sql, uint statementId, int parameterCount, List<uint> closes) =>
        Keep(new Entry(sql, statementId, parameterCount, isRefused: false), closes);

    // A statement the server refused to prepare, sent through COM_QUERY from now on.
    internal Entry AddRefused(string sql, List<uint> closes) => Keep(new Entry(sql, 0, 0, isRefused: true), closes);

    // Drops a statement the server no longer knows or wants re-prepared; with close, its id is added to closes.
    internal void Remove(Entry entry, bool close, List<uint> closes)
    {
        if (_entries.TryGetValue(entry.Sql, out LinkedListNode<Entry>? node) && ReferenceEquals(node.Value, entry))
        {
            _entries.Remove(entry.Sql);
            _order.Remove(node);
        }

        if (close && !entry.IsRefused)
        {
            closes.Add(entry.StatementId);
        }
    }

    // Answers the server's statement cap (1461): the least recently used half leaves, at least one statement.
    internal void EvictOlderHalf(List<uint> closes)
    {
        for (int evict = (_entries.Count + 1) / 2; evict > 0; evict--)
        {
            Evict(closes);
        }
    }

    // After a reset that closed every statement on the server: nothing is left to close.
    internal void Clear()
    {
        _entries.Clear();
        _order.Clear();
    }

    private Entry Keep(Entry entry, List<uint> closes)
    {
        if (capacity == 0)
        {
            return entry;
        }

        if (_entries.TryGetValue(entry.Sql, out LinkedListNode<Entry>? existing))
        {
            Remove(existing.Value, close: true, closes);
        }

        while (_entries.Count >= capacity)
        {
            Evict(closes);
        }

        _entries.Add(entry.Sql, _order.AddFirst(entry));
        entry.IsCached = true;
        return entry;
    }

    private void Evict(List<uint> closes)
    {
        LinkedListNode<Entry> oldest = _order.Last!;
        _order.RemoveLast();
        _entries.Remove(oldest.Value.Sql);
        oldest.Value.IsCached = false;
        if (!oldest.Value.IsRefused)
        {
            closes.Add(oldest.Value.StatementId);
        }
    }

    internal sealed class Entry
    {
        private ColumnDefinition[] _columns = [];
        private byte[][] _columnBytes = [];

        internal Entry(string sql, uint statementId, int parameterCount, bool isRefused)
        {
            Sql = sql;
            StatementId = statementId;
            ParameterCount = parameterCount;
            IsRefused = isRefused;
        }

        internal string Sql { get; }

        internal uint StatementId { get; }

        internal int ParameterCount { get; }

        internal bool IsRefused { get; }

        internal bool IsCached { get; set; }

        // How often the first result's column definitions were parsed, for tests.
        internal int ColumnParses { get; private set; }

        // The cached definition of column i when its bytes are those cached, so its name is not decoded again.
        internal ColumnDefinition? Cached(int count, int i, ReadOnlySpan<byte> definition) =>
            _columns.Length == count && _columnBytes[i].AsSpan().SequenceEqual(definition) ? _columns[i] : null;

        // The definitions as a whole when every one matched; the reader then keeps this array.
        internal ColumnDefinition[] Columns => _columns;

        internal byte[][] ColumnBytes => _columnBytes;

        internal void Store(ColumnDefinition[] columns, byte[][] bytes)
        {
            _columns = columns;
            _columnBytes = bytes;
            ColumnParses++;
        }
    }
}
