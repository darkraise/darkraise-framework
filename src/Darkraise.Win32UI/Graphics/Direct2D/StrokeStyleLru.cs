namespace Darkraise.Win32UI.Graphics.Direct2D;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Bounded LRU cache of native stroke-style handles keyed by dash parameters. Evicting the
/// least-recently-used entry invokes <c>release</c> so the caller can free the underlying native
/// resource. Generic over the handle type: <see cref="Direct2DDrawingContext"/> instantiates this
/// over the real <c>ID2D1StrokeStyle</c> COM wrapper and releases it via <c>ComHelper.Release</c> —
/// tests exercise the bare eviction mechanics with a <c>nint</c> stand-in instead.
/// </summary>
internal sealed class StrokeStyleLru<THandle>
{
    private readonly int _capacity;
    private readonly LinkedList<(long Key, THandle Style)> _order = new();
    private readonly Dictionary<long, LinkedListNode<(long Key, THandle Style)>> _map = new();
    private readonly Action<THandle>? _release;

    public StrokeStyleLru(int capacity, Action<THandle>? release = null)
    {
        _capacity = capacity;
        _release = release;
    }

    public int Count => _map.Count;

    public THandle GetOrCreate(in DashStyle dash, int lineCap, int lineJoin, Func<THandle> factory, out bool wasNew)
    {
        long key = dash.Key(lineCap, lineJoin);
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            wasNew = false;
            return node.Value.Style;
        }

        THandle style = factory();
        var newNode = _order.AddFirst((key, style));
        _map[key] = newNode;
        wasNew = true;

        while (_map.Count > _capacity)
        {
            var last = _order.Last!;
            _order.RemoveLast();
            _map.Remove(last.Value.Key);
            _release?.Invoke(last.Value.Style);
        }

        return style;
    }

    /// <summary>Release every cached entry through <c>release</c> and empty the cache. Call on owner disposal.</summary>
    public void Clear()
    {
        foreach (var node in _order)
            _release?.Invoke(node.Style);
        _order.Clear();
        _map.Clear();
    }
}
