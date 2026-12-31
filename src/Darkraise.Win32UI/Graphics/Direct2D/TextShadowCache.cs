namespace Darkraise.Win32UI.Graphics.Direct2D;

// The finished pictures of text shadows, as native bitmaps, bounded by the bytes of their pixels and, for those no longer
// drawn, by their number.
internal sealed class TextShadowCache(long budget, Action<IntPtr> release)
{
    internal const int MostIdleFrames = 60;

    // Each is a texture of its own, which takes much more than its pixels when it is small.
    internal const int MostPictures = 1024;

    internal readonly record struct Key(ShapedText Text, int Color, float Deviation, TextShadowArea Area);

    private sealed class Entry(Key key, IntPtr picture, long bytes)
    {
        internal Key Key { get; } = key;

        internal IntPtr Picture { get; } = picture;

        internal long Bytes { get; } = bytes;

        internal long LastFrame { get; set; }
    }

    // Least recently drawn first.
    private readonly LinkedList<Entry> _order = new();
    private readonly Dictionary<Key, LinkedListNode<Entry>> _entries = [];
    private long _frame;

    internal int Count => _entries.Count;

    internal long Bytes { get; private set; }

    // Lets go of the pictures whose text is gone or was not drawn for a while.
    internal void BeginFrame()
    {
        _frame++;
        LinkedListNode<Entry>? node = _order.First;
        while (node is not null)
        {
            LinkedListNode<Entry>? next = node.Next;
            if (node.Value.Key.Text.IsDisposed || _frame - node.Value.LastFrame > MostIdleFrames)
                Remove(node);
            node = next;
        }
    }

    // The picture stays the cache's: it is not to be released.
    internal bool TryGet(Key key, out IntPtr picture)
    {
        if (!_entries.TryGetValue(key, out LinkedListNode<Entry>? node))
        {
            picture = IntPtr.Zero;
            return false;
        }
        node.Value.LastFrame = _frame;
        _order.Remove(node);
        _order.AddLast(node);
        picture = node.Value.Picture;
        return true;
    }

    // False when the picture stays the caller's, because what this frame and the last one drew fills the budget: letting go of
    // those would have a page with more shadows than fit make all of them again in every frame.
    internal bool Add(Key key, IntPtr picture, long bytes)
    {
        while (
            (Count >= MostPictures || Bytes + bytes > budget)
            && _order.First is { } oldest
            && _frame - oldest.Value.LastFrame >= 2
        )
            Remove(oldest);
        if (Bytes + bytes > budget)
            return false;
        _entries.Add(key, _order.AddLast(new Entry(key, picture, bytes) { LastFrame = _frame }));
        Bytes += bytes;
        return true;
    }

    internal void Clear()
    {
        while (_order.First is { } node)
            Remove(node);
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        _order.Remove(node);
        _entries.Remove(node.Value.Key);
        Bytes -= node.Value.Bytes;
        release(node.Value.Picture);
    }
}
