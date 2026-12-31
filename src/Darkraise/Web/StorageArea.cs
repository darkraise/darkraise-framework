namespace Darkraise.Web;

/// <summary>
/// The items that the pages of one origin keep with <c>localStorage</c>, or that a tab keeps with <c>sessionStorage</c>: 5 Mi
/// characters of keys and values at most, in the order they came.
/// </summary>
internal sealed class StorageArea
{
    private readonly WebStorage _storage;
    private readonly Func<KeyValuePair<string, string>[]> _copy;
    private readonly OrderedDictionary<string, string> _items = new(StringComparer.Ordinal);

    internal StorageArea(WebStorage storage, WebStorageKey key, IEnumerable<KeyValuePair<string, string>> items)
    {
        _storage = storage;
        Key = key;
        _copy = () => [.. _items];
        foreach ((string name, string value) in items)
        {
            long bytes = Bytes + 2L * (name.Length + value.Length);
            if (bytes <= WebStorage.MaxAreaBytes && _items.TryAdd(name, value))
                Bytes = bytes;
        }
    }

    internal WebStorageKey Key { get; }

    internal long Bytes { get; private set; }

    // By WebStorage's count of uses.
    internal long LastUse { get; set; }

    internal int Count => _items.Count;

    internal IEnumerable<string> Keys => _items.Keys;

    internal string KeyAt(int index) => _items.GetAt(index).Key;

    internal string? Get(string key) => _items.GetValueOrDefault(key);

    // `source` is the page that hears nothing of the change. False, with nothing changed, when there is no room.
    internal bool Set(string key, string value, object? source = null)
    {
        _items.TryGetValue(key, out string? old);
        if (old == value)
            return true;
        long more = old is null ? 2L * (key.Length + value.Length) : 2L * (value.Length - old.Length);
        if (Bytes + more > WebStorage.MaxAreaBytes || !_storage.MakeRoom(this, more))
            return false;
        _items[key] = value;
        Bytes += more;
        _storage.Changed(this, more, new WebStorageChange(key, old, value), source, _copy);
        return true;
    }

    internal void Remove(string key, object? source = null)
    {
        if (!_items.Remove(key, out string? old))
            return;
        long less = 2L * (key.Length + old.Length);
        Bytes -= less;
        _storage.Changed(this, -less, new WebStorageChange(key, old, null), source, _copy);
    }

    internal void Clear(object? source = null)
    {
        if (_items.Count == 0)
            return;
        long less = Bytes;
        Empty();
        _storage.Changed(this, -less, default, source, _copy);
    }

    // Without a word to anybody.
    internal void Empty()
    {
        _items.Clear();
        Bytes = 0;
    }
}

// An item before and after: null where there is none, and all three of them once an area was cleared.
internal readonly record struct WebStorageChange(string? Key, string? OldValue, string? NewValue);
