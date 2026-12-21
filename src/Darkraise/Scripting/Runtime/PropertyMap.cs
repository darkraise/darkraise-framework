using System.Runtime.InteropServices;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// An object's own properties in insertion order. Small maps are searched in place; past eight properties a dictionary
/// indexes them. A removed property leaves a hole that the next growth compacts.
/// </summary>
internal sealed class PropertyMap
{
    private const int IndexedFrom = 8;

    private Slot[] _slots = new Slot[4];
    private int _count;
    private int _removed;
    private Dictionary<PropertyKey, int>? _index;

    public struct Slot
    {
        public PropertyKey Key;
        public JsValue Value;
        public JsObject? Getter;
        public JsObject? Setter;
        public PropertyFlags Flags;
        public bool Removed;
    }

    public int Count => _count - _removed;

    // Whether any key may be an array index, which then comes first in key order.
    public bool HasIndexKeys { get; private set; }

    public int Find(in PropertyKey key)
    {
        if (_index is not null)
            return _index.TryGetValue(key, out int found) ? found : -1;
        for (int i = 0; i < _count; i++)
        {
            ref Slot slot = ref _slots[i];
            if (!slot.Removed && slot.Key.Equals(key))
                return i;
        }
        return -1;
    }

    public ref Slot At(int index) => ref _slots[index];

    public int Add(in PropertyKey key, JsValue value, JsObject? getter, JsObject? setter, PropertyFlags flags)
    {
        if (_count == _slots.Length)
            Grow();
        int index = _count++;
        _slots[index] = new Slot
        {
            Key = key,
            Value = value,
            Getter = getter,
            Setter = setter,
            Flags = flags,
        };
        if (!key.IsSymbol && key.Name.Length > 0 && key.Name[0] is >= '0' and <= '9')
            HasIndexKeys = true;
        if (_index is not null)
            _index.Add(key, index);
        else if (_count > IndexedFrom)
            BuildIndex();
        return index;
    }

    public bool Remove(in PropertyKey key)
    {
        int index = Find(key);
        if (index < 0)
            return false;
        _slots[index] = new Slot { Removed = true };
        _index?.Remove(key);
        _removed++;
        return true;
    }

    // Keys in insertion order: the caller sorts array indices and puts symbols last.
    public void CollectKeys(List<PropertyKey> keys)
    {
        for (int i = 0; i < _count; i++)
        {
            if (!_slots[i].Removed)
                keys.Add(_slots[i].Key);
        }
    }

    private void Grow()
    {
        if (_removed * 2 >= _count)
        {
            Compact();
            if (_count < _slots.Length)
                return;
        }
        Array.Resize(ref _slots, _slots.Length * 2);
    }

    private void Compact()
    {
        int write = 0;
        for (int read = 0; read < _count; read++)
        {
            if (!_slots[read].Removed)
                _slots[write++] = _slots[read];
        }
        Array.Clear(_slots, write, _count - write);
        _count = write;
        _removed = 0;
        if (_index is not null)
            BuildIndex();
    }

    private void BuildIndex()
    {
        _index = new Dictionary<PropertyKey, int>(_count * 2);
        for (int i = 0; i < _count; i++)
        {
            if (!_slots[i].Removed)
                CollectionsMarshal.GetValueRefOrAddDefault(_index, _slots[i].Key, out _) = i;
        }
    }
}
