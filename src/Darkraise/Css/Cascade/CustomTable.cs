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

    // The names two tables may have different values for, when both are a few changes of the same one; else null.
    internal static IEnumerable<string>? Differing(
        IReadOnlyDictionary<string, CustomValue> first,
        IReadOnlyDictionary<string, CustomValue> second
    )
    {
        var one = first as CustomTable;
        var other = second as CustomTable;
        return ReferenceEquals(one?._shared ?? first, other?._shared ?? second)
            ? Enumerable.Concat<string>(one is null ? [] : one._own.Keys, other is null ? [] : other._own.Keys)
            : null;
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
