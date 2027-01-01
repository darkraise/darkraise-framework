using System.Runtime.InteropServices;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// An object's own properties in insertion order. Small maps are searched in place; past eight properties a dictionary
/// indexes them. A removed property leaves a hole that the next growth compacts.
/// </summary>
internal sealed class PropertyMap
{
    private const int IndexedFrom = 8;
    private const int InitialSlots = 4;

    // The map itself, a slot, and a slot's entry in the index.
    private const int MapBytes = 56 + Heap.HeaderBytes;
    private const int SlotBytes = 40;
    private const int AccessorBytes = 32;
    private const int IndexBytes = 40;

    private Slot[] _slots;
    private int _count;
    private int _removed;
    private Dictionary<PropertyKey, int>? _index;

    public PropertyMap()
    {
        Heap.Allocate(MapBytes + InitialSlots * SlotBytes);
        _slots = new Slot[InitialSlots];
    }

    public struct Slot
    {
        public PropertyKey Key;
        public JsValue Value;
        public PropertyFlags Flags;
        public bool Removed;

        // Kept in the value's place, which no accessor property has, so that the many slots of data stay small.
        public JsObject? Getter
        {
            readonly get => (Value.Ref as Accessors)?.Getter;
            set => SetAccessors(value, Setter);
        }

        public JsObject? Setter
        {
            readonly get => (Value.Ref as Accessors)?.Setter;
            set => SetAccessors(Getter, value);
        }

        private void SetAccessors(JsObject? getter, JsObject? setter)
        {
            if (getter is null && setter is null)
            {
                Value = default;
                return;
            }
            Heap.Allocate(AccessorBytes);
            Value = JsValue.Internal(new Accessors(getter, setter));
        }
    }

    private sealed record Accessors(JsObject? Getter, JsObject? Setter);

    public int Count => _count - _removed;

    // The slots a walk over the map reads, those of removed properties included.
    public int SlotCount => _count;

    // Whether any key may be an array index, which then comes first in key order.
    public bool HasIndexKeys { get; private set; }

    public int Find(in PropertyKey key)
    {
        // Hashing or comparing a long key reads all of it, once per map on the way up a prototype chain.
        if (key.Reference is string { Length: >= 256 } text)
            Heap.StepText(text.Length);
        if (_index is not null)
            return _index.TryGetValue(key, out int found) ? found : -1;
        ReadOnlySpan<Slot> slots = _slots.AsSpan(0, _count);
        for (int i = 0; i < slots.Length; i++)
        {
            if (ReferenceEquals(slots[i].Key.Reference, key.Reference))
                return i;
        }
        for (int i = 0; i < slots.Length; i++)
        {
            if (!slots[i].Removed && slots[i].Key.Equals(key))
                return i;
        }
        return -1;
    }

    // Find for one place in the code, which mostly meets objects made alike: the hint is where the key was the last time
    // and is looked at first. The place then keeps the map's own copy of the key, which needs no comparing.
    public int Find(ref PropertyKey key, ref int hint)
    {
        if ((uint)hint < (uint)_count && ReferenceEquals(_slots[hint].Key.Reference, key.Reference))
            return hint;
        int index = Find(key);
        if (index >= 0)
        {
            hint = index;
            key = _slots[index].Key;
        }
        return index;
    }

    public ref Slot At(int index) => ref _slots[index];

    public int Add(in PropertyKey key, JsValue value, JsObject? getter, JsObject? setter, PropertyFlags flags)
    {
        if (_count == _slots.Length)
            Grow();
        int index = _count++;
        ref Slot slot = ref _slots[index];
        slot.Key = key;
        slot.Value = value;
        slot.Flags = flags;
        if (getter is not null)
            slot.Getter = getter;
        if (setter is not null)
            slot.Setter = setter;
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

    public bool HasEnumerable()
    {
        for (int i = 0; i < _count; i++)
            if (!_slots[i].Removed && (_slots[i].Flags & PropertyFlags.Enumerable) != 0)
                return true;
        return false;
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

    public void Trace(HeapTracer tracer)
    {
        tracer.Add(MapBytes + (long)_slots.Length * (_index is null ? SlotBytes : SlotBytes + IndexBytes));
        for (int i = 0; i < _count; i++)
        {
            ref Slot slot = ref _slots[i];
            // The short keys of a small map are names in the script; other keys are often made by it.
            if (_index is not null || slot.Key.Text?.Length > HeapTracer.SharedStringLength)
                tracer.VisitReference(slot.Key.Reference);
            if (slot.Value.Ref is Accessors accessors)
            {
                tracer.Add(AccessorBytes);
                tracer.Visit(accessors.Getter);
                tracer.Visit(accessors.Setter);
            }
            else
                tracer.Visit(slot.Value);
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
        Heap.Allocate(2L * _slots.Length * (_index is null ? SlotBytes : SlotBytes + IndexBytes));
        Array.Resize(ref _slots, _slots.Length * 2);
    }

    private void Compact()
    {
        if (_index is not null)
        {
            // Building the index again hashes every key. Counted before anything moves: a step may end the task.
            long text = 0;
            for (int i = 0; i < _count; i++)
            {
                if (!_slots[i].Removed && _slots[i].Key.Reference is string name)
                    text += name.Length;
            }
            Heap.Step((int)Math.Min(text >> 8, int.MaxValue));
            Heap.Allocate(2L * (_count - _removed) * IndexBytes);
        }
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
            FillIndex();
    }

    private void BuildIndex()
    {
        Heap.Allocate(2L * _count * IndexBytes);
        FillIndex();
    }

    private void FillIndex()
    {
        _index = new Dictionary<PropertyKey, int>(_count * 2);
        for (int i = 0; i < _count; i++)
        {
            if (!_slots[i].Removed)
                CollectionsMarshal.GetValueRefOrAddDefault(_index, _slots[i].Key, out _) = i;
        }
    }
}
