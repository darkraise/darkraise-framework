using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// Pages read from the file, at most Capacity of them; the least recently used goes first. Thread-safe.
[Experimental("DRDATA001")]
internal sealed class PageCache(int capacity)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<uint, LinkedListNode<(uint Number, byte[] Data)>> _pages = [];
    private readonly LinkedList<(uint Number, byte[] Data)> _order = new();

    public int Capacity { get; } = capacity;

    public int Count
    {
        get
        {
            lock (_gate)
                return _pages.Count;
        }
    }

    public bool TryGet(uint number, [NotNullWhen(true)] out byte[]? data)
    {
        lock (_gate)
        {
            if (!_pages.TryGetValue(number, out var node))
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

    public bool Contains(uint number)
    {
        lock (_gate)
            return _pages.ContainsKey(number);
    }

    public void Add(uint number, byte[] data)
    {
        lock (_gate)
        {
            if (_pages.TryGetValue(number, out var existing))
            {
                _order.Remove(existing);
                _pages.Remove(number);
            }
            while (_pages.Count >= Capacity)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                _pages.Remove(last.Value.Number);
            }
            _pages[number] = _order.AddFirst((number, data));
        }
    }

    public void Remove(uint number)
    {
        lock (_gate)
        {
            if (_pages.Remove(number, out var node))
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
