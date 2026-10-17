namespace Darkraise.Git.Objects;

// Least-recently-used cache of resolved pack entries, bounded by the total bytes it holds.
internal sealed class DeltaBaseCache(long limit)
{
    private readonly Dictionary<(PackFile Pack, long Offset), LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _order = new();

    public long Limit { get; } = limit;

    public long Size { get; private set; }

    public int Count => _entries.Count;

    public bool TryGet(PackFile pack, long offset, out GitObjectType type, out byte[] data)
    {
        if (_entries.TryGetValue((pack, offset), out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            type = node.Value.Type;
            data = node.Value.Data;
            return true;
        }

        type = default;
        data = [];
        return false;
    }

    public void Add(PackFile pack, long offset, GitObjectType type, byte[] data)
    {
        if (data.Length > Limit || _entries.ContainsKey((pack, offset)))
            return;

        _entries[(pack, offset)] = _order.AddFirst(new Entry(pack, offset, type, data));
        Size += data.Length;
        while (Size > Limit)
        {
            var oldest = _order.Last!;
            _order.RemoveLast();
            _entries.Remove((oldest.Value.Pack, oldest.Value.Offset));
            Size -= oldest.Value.Data.Length;
        }
    }

    public void Clear()
    {
        _entries.Clear();
        _order.Clear();
        Size = 0;
    }

    private sealed record Entry(PackFile Pack, long Offset, GitObjectType Type, byte[] Data);
}
