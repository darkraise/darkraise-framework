using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Css.Cascade;

/// <summary>
/// An element's custom properties as the few that differ from a table it shares with others: a sheet that gives the root hundreds
/// and an element one costs the element one.
/// </summary>
internal sealed class CustomTable : IReadOnlyDictionary<string, CustomValue>
{
    private readonly Dictionary<string, CustomValue> _shared;

    // A property of the shared table that the element has not is null here.
    private readonly Dictionary<string, CustomValue?> _own;

    private CustomTable(Dictionary<string, CustomValue> shared, Dictionary<string, CustomValue?> own)
    {
        (_shared, _own) = (shared, own);
        Count = shared.Count;
        foreach ((string name, CustomValue? value) in own)
            Count += (value is null ? 0 : 1) - (shared.ContainsKey(name) ? 1 : 0);
    }

    public int Count { get; }

    // A table with other values for some names, null for those it has no more, and how many entries were written for it.
    internal static IReadOnlyDictionary<string, CustomValue> Change(
        IReadOnlyDictionary<string, CustomValue> table,
        IReadOnlyCollection<KeyValuePair<string, CustomValue?>> changes,
        out int written
    )
    {
        var before = table as CustomTable;
        Dictionary<string, CustomValue>? shared = before?._shared ?? table as Dictionary<string, CustomValue>;
        if (shared is null || ((before?._own.Count ?? 0) + changes.Count) * 2 > shared.Count)
        {
            var whole = new Dictionary<string, CustomValue>(table, StringComparer.Ordinal);
            foreach ((string name, CustomValue? value) in changes)
                if (value is null)
                    whole.Remove(name);
                else
                    whole[name] = value;
            written = whole.Count;
            return whole;
        }
        var own = new Dictionary<string, CustomValue?>(StringComparer.Ordinal);
        foreach ((string name, CustomValue? value) in before?._own ?? [])
            own.Add(name, value);
        foreach ((string name, CustomValue? value) in changes)
            own[name] = value;
        written = own.Count;
        return new CustomTable(shared, own);
    }

    // The table that this one is a few changes of: itself when it has none.
    internal static IReadOnlyDictionary<string, CustomValue> Shared(IReadOnlyDictionary<string, CustomValue> table) =>
        (table as CustomTable)?._shared ?? table;

    // The names that it may have another value for than the shared one.
    internal static IReadOnlyCollection<string> Changed(IReadOnlyDictionary<string, CustomValue> table) =>
        table is CustomTable changed ? changed._own.Keys : [];

    // What a table takes with the one it shares and their values, but for what was seen: it keeps that one after the style that
    // made it is gone.
    internal static long Held(IReadOnlyDictionary<string, CustomValue> table, HashSet<object> seen)
    {
        long bytes = 0;
        if (table is CustomTable changed)
        {
            Count(changed._own);
            table = changed._shared;
        }
        Count(table!);
        return bytes;

        void Count(IReadOnlyCollection<KeyValuePair<string, CustomValue?>> entries)
        {
            if (!seen.Add(entries))
                return;
            bytes += (long)entries.Count * CssMemory.Entry;
            foreach ((_, CustomValue? value) in entries)
                if (value is not null && seen.Add(value.Values))
                    bytes += CssMemory.Object + value.Bytes;
        }
    }

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out CustomValue value)
    {
        if (_own.TryGetValue(key, out value))
            return value is not null;
        return _shared.TryGetValue(key, out value);
    }

    public CustomValue this[string key] => TryGetValue(key, out CustomValue? value) ? value : throw new KeyNotFoundException(key);

    public bool ContainsKey(string key) => TryGetValue(key, out _);

    public IEnumerable<string> Keys => this.Select(entry => entry.Key);

    public IEnumerable<CustomValue> Values => this.Select(entry => entry.Value);

    public IEnumerator<KeyValuePair<string, CustomValue>> GetEnumerator()
    {
        foreach (KeyValuePair<string, CustomValue> entry in _shared)
            if (!_own.ContainsKey(entry.Key))
                yield return entry;
        foreach ((string name, CustomValue? value) in _own)
            if (value is not null)
                yield return new KeyValuePair<string, CustomValue>(name, value);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
