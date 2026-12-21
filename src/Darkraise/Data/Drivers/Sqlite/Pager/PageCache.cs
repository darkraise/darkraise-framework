using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// Pages of the database file, by number, and pages of the write-ahead log, by frame (Frame gives the key), at most
// Capacity of them together; the least recently used goes first. Thread-safe.
[Experimental("DRDATA001")]
internal sealed class PageCache(int capacity)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<long, LinkedListNode<(long Key, byte[] Data)>> _pages = [];
    private readonly LinkedList<(long Key, byte[] Data)> _order = new();

    public int Capacity { get; } = capacity;

    public int Count
    {
        get
        {
            lock (_gate)
                return _pages.Count;
        }
    }

    public static long Frame(uint frame) => -(long)frame;

    public bool TryGet(long key, [NotNullWhen(true)] out byte[]? data)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(key, out var node))
            {
                data = null;
                return false;
            }
            _order.Remove(node);
            _order.AddFirst(node);
            data = node.Value.Data;
            return true;
        }
    }

    public bool Contains(long key)
    {
        lock (_gate)
            return _pages.ContainsKey(key);
    }

    public void Add(long key, byte[] data)
    {
        lock (_gate)
        {
            if (_pages.TryGetValue(key, out var existing))
            {
                _order.Remove(existing);
                _pages.Remove(key);
            }
            while (_pages.Count >= Capacity)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                _pages.Remove(last.Value.Key);
            }
            _pages[key] = _order.AddFirst((key, data));
        }
    }

    public void Remove(long key)
    {
        lock (_gate)
        {
            if (_pages.Remove(key, out var node))
                _order.Remove(node);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _pages.Clear();
            _order.Clear();
        }
    }
}
