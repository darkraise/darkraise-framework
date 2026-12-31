namespace Darkraise.Web;

// What a page's scripts keep with localStorage and sessionStorage: one area per page file, in memory for as long as the
// WebPage lives, so it survives reloads and nothing is written to disk.
internal sealed class StorageArea
{
    // Of keys and values together, in UTF-16.
    internal const long MaxBytes = 5 * 1024 * 1024;

    private readonly OrderedDictionary<string, string> _items = new(StringComparer.Ordinal);

    internal long Bytes { get; private set; }

    internal int Count => _items.Count;

    internal IEnumerable<string> Keys => _items.Keys;

    internal string KeyAt(int index) => _items.GetAt(index).Key;

    internal string? Get(string key) => _items.GetValueOrDefault(key);

    // False, with nothing changed, when the area would pass its cap.
    internal bool Set(string key, string value)
    {
        long bytes = _items.TryGetValue(key, out string? old)
            ? Bytes + 2L * (value.Length - old.Length)
            : Bytes + 2L * (key.Length + value.Length);
        if (bytes > MaxBytes)
            return false;
        _items[key] = value;
        Bytes = bytes;
        return true;
    }

    internal bool Remove(string key)
    {
        if (!_items.Remove(key, out string? value))
            return false;
        Bytes -= 2L * (key.Length + value.Length);
        return true;
    }

    internal void Clear()
    {
        _items.Clear();
        Bytes = 0;
    }
}
