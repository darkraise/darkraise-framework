namespace Darkraise.Git.Objects;

// Least-recently-used cache of resolved pack entries, bounded by the total bytes it holds. Entries are keyed by
// the pack's checksum, not the PackFile, so sessions can share one cache and no entry keeps a disposed session's
// pack reachable.
internal sealed class DeltaBaseCache(long limit)
{
    private readonly Dictionary<(string Pack, long Offset), LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _order = new();

    public long Limit { get; } = limit;

    public long Size { get; private set; }

    public int Count => _entries.Count;

    public bool TryGet(PackFile pack, long offset, out GitObjectType type, out byte[] data)
    {
        if (_entries.TryGetValue((pack.Checksum, offset), out var node))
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
        var key = (pack.Checksum, offset);
        if (data.Length > Limit || _entries.ContainsKey(key))
            return;

        _entries[key] = _order.AddFirst(new Entry(key, type, data));
        Size += data.Length;
        while (Size > Limit)
        {
            var oldest = _order.Last!;
            _order.RemoveLast();
            _entries.Remove(oldest.Value.Key);
            Size -= oldest.Value.Data.Length;
        }
    }

    public void Clear()
    {
        _entries.Clear();
        _order.Clear();
        Size = 0;
    }

    private sealed record Entry((string Pack, long Offset) Key, GitObjectType Type, byte[] Data);
}
