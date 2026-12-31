namespace Darkraise.Browser.Model;

/// <summary>What pages did to an area and its file does not have yet: the last of each item, over what it held or over nothing.</summary>
internal sealed class StorageChanges
{
    // Of items, in bytes. A page that makes new names without end and removes them has all items written instead.
    private const long MaxBytes = 10 * 1024 * 1024;

    // What an entry takes besides its texts, roughly.
    private const int EntryBytes = 64;

    private readonly Dictionary<string, string?> _items = new(StringComparer.Ordinal);
    private bool _replacesAll;
    private long _bytes;
    private long _limit = MaxBytes;

    public bool IsEmpty => !_replacesAll && _items.Count == 0;

    public void Set(string name, string? value)
    {
        if (_items.TryGetValue(name, out string? old))
            _bytes -= SizeOf(name, old);
        _items[name] = value;
        _bytes += SizeOf(name, value);
    }

    public bool IsTooMuch => _bytes > _limit;

    public void Replace(IEnumerable<KeyValuePair<string, string>> all)
    {
        _items.Clear();
        _bytes = 0;
        _replacesAll = true;
        foreach ((string name, string value) in all)
            Set(name, value);
        _limit = _bytes + MaxBytes;
    }

    /// <summary>Adds those that came after.</summary>
    public void Add(StorageChanges later)
    {
        if (later._replacesAll)
            Replace([]);
        foreach ((string name, string? value) in later._items)
            Set(name, value);
        _limit = Math.Max(_limit, later._limit);
    }

    /// <summary>Gives the items after the changes.</summary>
    public Dictionary<string, string> Over(Dictionary<string, string> before)
    {
        var after = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!_replacesAll)
            foreach ((string name, string value) in before)
                if (!_items.TryGetValue(name, out string? changed))
                    after.Add(name, value);
                else if (changed is not null)
                    after.Add(name, changed);
        foreach ((string name, string? value) in _items)
            if (value is not null)
                after[name] = value;
        return after;
    }

    private static long SizeOf(string name, string? value) => EntryBytes + 2L * (name.Length + (value?.Length ?? 0));
}
