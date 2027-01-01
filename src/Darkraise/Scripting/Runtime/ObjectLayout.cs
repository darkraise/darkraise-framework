namespace Darkraise.Scripting.Runtime;

/// <summary>
/// The keys of objects built alike, in the order they were added: such an object holds this and its values only. Every
/// property of theirs is a plain one, writable, enumerable and configurable; an object with any other, or that lost one,
/// has a <see cref="PropertyMap"/> of its own. A layout never changes. The one with another key is found from it, and the
/// empty one from the prototype of the objects, so objects with the same layout have the same prototype.
/// </summary>
internal sealed class ObjectLayout
{
    public const int MaxCount = 32;

    // A script can name properties without end: past this many layouts under one prototype, objects get their own maps.
    private const int MaxLayouts = 4096;
    private const int MaxKeyLength = 64;
    private const int LayoutBytes = 80;
    private const int KeyBytes = 8;

    // In the index of a layout that several keys follow.
    private const int IndexBytes = 40;

    private static long s_lastId;

    private readonly PropertyKey[] _keys;
    private readonly ObjectLayout _empty;
    private ObjectLayout? _next;
    private Dictionary<PropertyKey, ObjectLayout>? _others;

    // Of the empty layout: how many there are under it with what they take, and the most keys one has.
    private int _layouts;
    private long _bytes;
    private int _mostKeys;

    // The empty layout of a prototype.
    public ObjectLayout()
    {
        Heap.Allocate(LayoutBytes);
        _keys = [];
        _empty = this;
        _bytes = LayoutBytes;
    }

    private ObjectLayout(ObjectLayout before, in PropertyKey key)
    {
        _keys = [.. before._keys, key];
        _empty = before._empty;
        HasSymbols = before.HasSymbols || key.IsSymbol;
    }

    // Never zero and never used again, whatever engine the layout is of.
    public long Id { get; } = Interlocked.Increment(ref s_lastId);

    public int Count => _keys.Length;

    public ObjectLayout Empty => _empty;

    public bool HasSymbols { get; }

    public ReadOnlySpan<PropertyKey> Keys => _keys;

    // The size of the values an object that gets its first property probably needs.
    public int Capacity => Math.Clamp(_empty._mostKeys, 2, 8);

    // What the empty layout's prototype holds with it.
    public long Bytes => _bytes;

    // Keys an object without a map may have: an array index is ordered by its number.
    public static bool Takes(in PropertyKey key) =>
        key.Reference is not string name || name.Length is > 0 and <= MaxKeyLength && name[0] is not (>= '0' and <= '9');

    public int Find(in PropertyKey key)
    {
        PropertyKey[] keys = _keys;
        for (int i = 0; i < keys.Length; i++)
        {
            if (ReferenceEquals(keys[i].Reference, key.Reference))
                return i;
        }
        if (key.Reference is not string name)
            return -1;
        for (int i = 0; i < keys.Length; i++)
        {
            if (
                keys[i].Reference is string own
                && own.Length == name.Length
                && string.Equals(own, name, StringComparison.Ordinal)
            )
                return i;
        }
        return -1;
    }

    // The layout with one more key, which it does not have yet; null when objects do not share that one.
    public ObjectLayout? With(in PropertyKey key)
    {
        if (_next is { } next && next._keys[^1].Equals(key))
            return next;
        if (_others is not null && _others.TryGetValue(key, out ObjectLayout? other))
            return other;
        if (Count == MaxCount || _empty._layouts == MaxLayouts || !Takes(key))
            return null;
        long bytes = LayoutBytes + (Count + 1) * KeyBytes + Heap.StringBytes(key.Text?.Length ?? 0);
        if (_next is not null)
            bytes += IndexBytes;
        Heap.Allocate(bytes);
        var made = new ObjectLayout(this, key);
        _empty._layouts++;
        _empty._bytes += bytes;
        _empty._mostKeys = Math.Max(_empty._mostKeys, made.Count);
        if (_next is null)
            _next = made;
        else
            (_others ??= [])[key] = made;
        return made;
    }
}
