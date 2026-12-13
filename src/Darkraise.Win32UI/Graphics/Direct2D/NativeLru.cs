namespace Darkraise.Win32UI.Graphics.Direct2D;

using System;
using System.Collections.Generic;

/// <summary>
/// Bounded least-recently-used cache of native handles. A hit moves its entry to the front, so the
/// entry evicted when the cache is full is the one nothing has asked for in longest — not merely the
/// one added first. Eviction invokes <c>release</c> so the caller can free the underlying native
/// resource; a plain dictionary would leak them.
/// <para>
/// The distinction matters for anything painted every frame: under insertion-order eviction a hot
/// entry created early is thrown away while a colder one created later survives, and the next frame
/// pays to rebuild it.
/// </para>
/// </summary>
internal class NativeLru<TKey, THandle>
    where TKey : notnull
{
    private readonly int _capacity;
    private readonly LinkedList<(TKey Key, THandle Handle)> _order = new();
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, THandle Handle)>> _map = [];
    private readonly Action<THandle>? _release;

    public NativeLru(int capacity, Action<THandle>? release = null)
    {
        _capacity = capacity;
        _release = release;
    }

    public int Count => _map.Count;

    /// <summary>
    /// The cached handle for <paramref name="key"/>, built through <paramref name="factory"/> when
    /// the cache does not hold one. <paramref name="wasNew"/> reports which of the two happened.
    /// </summary>
    public THandle GetOrCreate(TKey key, Func<THandle> factory, out bool wasNew)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            wasNew = false;
            return node.Value.Handle;
        }

        THandle handle = factory();
        Add(key, handle);
        wasNew = true;
        return handle;
    }

    /// <summary>The cached handle for <paramref name="key"/>; a hit moves the entry to the front.</summary>
    public bool TryGet(TKey key, out THandle value)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            value = node.Value.Handle;
            return true;
        }

        value = default!;
        return false;
    }

    /// <summary>
    /// A reference to the cached handle for <paramref name="key"/>, whose entry moves to the front, or
    /// a null reference on a miss (<see cref="System.Runtime.CompilerServices.Unsafe.IsNullRef{T}"/>).
    /// The reference is valid until the next call that changes the cache.
    /// </summary>
    public ref THandle Find(TKey key)
    {
        if (!_map.TryGetValue(key, out var node))
            return ref System.Runtime.CompilerServices.Unsafe.NullRef<THandle>();
        _order.Remove(node);
        _order.AddFirst(node);
        return ref node.ValueRef.Handle;
    }

    /// <summary>The handle that adding an absent key would evict; false while the cache has room.</summary>
    public bool TryPeekEvicted(out THandle value)
    {
        if (_map.Count < _capacity || _order.Last is not { } last)
        {
            value = default!;
            return false;
        }
        value = last.Value.Handle;
        return true;
    }

    /// <summary>
    /// Store <paramref name="value"/> at the front, evicting the least recently used entry when the
    /// cache is full. A key already present is replaced, its old handle released.
    /// </summary>
    public void Add(TKey key, THandle value)
    {
        if (_map.TryGetValue(key, out var existing))
        {
            _order.Remove(existing);
            _release?.Invoke(existing.Value.Handle);
        }

        _map[key] = _order.AddFirst((key, value));

        while (_map.Count > _capacity)
        {
            var last = _order.Last!;
            _order.RemoveLast();
            _map.Remove(last.Value.Key);
            _release?.Invoke(last.Value.Handle);
        }
    }

    /// <summary>Release every cached entry through <c>release</c> and empty the cache. Call on owner disposal.</summary>
    public void Clear()
    {
        foreach (var node in _order)
            _release?.Invoke(node.Handle);
        _order.Clear();
        _map.Clear();
    }
}
