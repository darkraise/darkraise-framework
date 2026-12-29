using System.Runtime.CompilerServices;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// An array: elements in a dense list with holes, or, once an index lands far past the end or an element gets
/// attributes or accessors, in the ordinary property map (sparse). <c>length</c> is always one past the last index.
/// A dense array holds at most <see cref="MaxElements"/>; growing past them is a <c>RangeError</c>.
/// </summary>
internal sealed class JsArray : JsObject
{
    public const int MaxElements = 1 << 24;

    // An index this far past the dense end turns the array sparse.
    private const int DenseGap = 1024;

    private JsValue[]? _dense;
    private int _count;
    private uint _length;
    private bool _lengthWritable = true;

    // The attributes of every dense element: sealing or freezing an array takes some away and keeps it dense.
    private PropertyFlags _elementFlags = PropertyFlags.Default;

    public JsArray(JsObject prototype, int capacity = 0)
        : base(prototype)
    {
        Heap.Allocate((long)capacity * Heap.ValueBytes);
        _dense = capacity == 0 ? [] : new JsValue[capacity];
    }

    public JsArray(JsObject prototype, JsValue[] elements)
        : base(prototype)
    {
        Heap.Allocate((long)elements.Length * Heap.ValueBytes);
        _dense = elements;
        _count = elements.Length;
        _length = (uint)elements.Length;
    }

    public override string Class => "Array";

    public uint Length => _length;

    // How many elements the dense list has, holes included; none once the array is sparse.
    public int DenseCount => _count;

    public override bool MayHaveIndices => _dense is null || _count > 0 || base.MayHaveIndices;

    // Whether elements can be appended, removed and moved in the dense list itself: nothing else would see each step.
    private bool IsPlain =>
        _dense is not null
        && _count == _length
        && _elementFlags == PropertyFlags.Default
        && _lengthWritable
        && Extensible
        && !InheritsIndices;

    // The elements of an array the interpreter made and no script has seen: a literal's or a call's arguments.
    public ReadOnlySpan<JsValue> DenseElements => _dense.AsSpan(0, _count);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        if (_dense is null)
            return;
        tracer.Add(Heap.HeaderBytes + (long)_dense.Length * Heap.ValueBytes);
        for (int i = 0; i < _count; i++)
            tracer.Visit(_dense[i]);
    }

    // Whether an array keeps a key in its property map as any object does.
    public static bool IsOrdinaryKey(in PropertyKey key) =>
        key.Reference is not string name || (name.Length > 0 && name[0] is not (>= '0' and <= '9') && name != "length");

    // Fast paths for the interpreter: a present dense element.
    public ref JsValue FindDense(double number)
    {
        int index = (int)number;
        if (index == number && _dense is { } dense && (uint)index < (uint)_count && !dense[index].IsEmpty)
            return ref dense[index];
        return ref Unsafe.NullRef<JsValue>();
    }

    // A present dense element that may be assigned.
    public ref JsValue FindWritable(double number)
    {
        if ((_elementFlags & PropertyFlags.Writable) == 0)
            return ref Unsafe.NullRef<JsValue>();
        return ref FindDense(number);
    }

    public bool TryGetDense(uint index, out JsValue value)
    {
        if (_dense is not null && index < (uint)_count)
        {
            value = _dense[index];
            return !value.IsEmpty;
        }
        value = default;
        return false;
    }

    // Writes a dense element when the array stays dense and the write needs no prototype walk: the index is present,
    // or it appends to an extensible array with a writable length.
    public bool TrySetDense(uint index, JsValue value)
    {
        if (_dense is null || (_elementFlags & PropertyFlags.Writable) == 0)
            return false;
        if (index < (uint)_count && !_dense[index].IsEmpty)
        {
            _dense[index] = value;
            return true;
        }
        return false;
    }

    // Defines an element with the default attributes when it lands in the dense list or right behind it; false leaves
    // the definition to DefineOwnProperty.
    public bool TryDefineDense(uint index, JsValue value)
    {
        if (_dense is null || index > (uint)_count || !Extensible || (index >= _length && !_lengthWritable))
            return false;
        if (index == (uint)_count)
        {
            EnsureCapacity(_count + 1);
            _count++;
            _length = Math.Max(_length, (uint)_count);
        }
        _dense[index] = value;
        return true;
    }

    // Assigns an element as Set does, when no prototype can have a say in it; false leaves it to Set.
    public bool TrySetElement(uint index, JsValue value) =>
        TrySetDense(index, value) || (index <= (uint)_count && !InheritsIndices && TryDefineDense(index, value));

    // Removes and inserts elements, moving those behind them; false for an array that needs each step done apart.
    public bool TrySplice(uint start, uint deleteCount, ReadOnlySpan<JsValue> items)
    {
        if (!IsPlain)
            return false;
        int from = (int)(start + deleteCount);
        int moved = _count - from;
        int count = (int)start + items.Length + moved;
        // Moving sixteen elements takes about as long as an instruction.
        Heap.Step(1 + (moved >> 4));
        EnsureCapacity(count);
        if (moved > 0 && deleteCount != items.Length)
            Array.Copy(_dense!, from, _dense!, count - moved, moved);
        items.CopyTo(_dense.AsSpan((int)start));
        if (count < _count)
            Array.Clear(_dense!, count, _count - count);
        _count = count;
        _length = (uint)count;
        return true;
    }

    // Adds an element, or a hole for an Empty value, to an array no script has seen.
    public void Append(JsValue value)
    {
        EnsureCapacity(_count + 1);
        _dense![_count++] = value;
        _length++;
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (!key.IsSymbol)
        {
            if (_dense is not null && key.TryGetIndex(out uint index))
            {
                if (index < (uint)_count && !_dense[index].IsEmpty)
                {
                    descriptor = PropertyDescriptor.Data(_dense[index], _elementFlags);
                    return true;
                }
                descriptor = default;
                return false;
            }
            if (key.Name == "length")
            {
                descriptor = PropertyDescriptor.Data(_length, _lengthWritable ? PropertyFlags.Writable : PropertyFlags.None);
                return true;
            }
        }
        return base.TryGetOwnProperty(key, out descriptor);
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (key.IsSymbol)
            return base.DefineOwnProperty(key, descriptor);
        if (key.Name == "length")
            return DefineLength(descriptor);
        if (!key.TryGetIndex(out uint index))
            return base.DefineOwnProperty(key, descriptor);
        if (index >= _length && !_lengthWritable)
            return false;
        if (_dense is not null)
        {
            bool present = index < (uint)_count && !_dense[index].IsEmpty;
            if (present && _elementFlags != PropertyFlags.Default)
            {
                var element = new PropertyMap.Slot { Value = _dense[index], Flags = _elementFlags };
                if (!Apply(ref element, descriptor))
                    return false;
                if (element.Flags == _elementFlags)
                {
                    _dense[index] = element.Value;
                    return true;
                }
            }
            bool plain = IsPlainData(descriptor, present);
            if (plain && (present || (Extensible && index < (ulong)_count + DenseGap)))
            {
                if (!present)
                {
                    EnsureCapacity((int)index + 1);
                    if (index >= (uint)_count)
                    {
                        Array.Fill(_dense, JsValue.Empty, _count, (int)index - _count);
                        _count = (int)index + 1;
                    }
                }
                if ((descriptor.Fields & DescriptorFields.Value) != 0)
                    _dense[index] = descriptor.Value;
                else if (!present)
                    _dense[index] = JsValue.Undefined;
                if (index >= _length)
                    _length = index + 1;
                return true;
            }
            if (!present && !Extensible)
                return false;
            MakeSparse();
        }
        if (!base.DefineOwnProperty(key, descriptor))
            return false;
        if (index >= _length)
            _length = index + 1;
        return true;
    }

    public override bool Delete(in PropertyKey key)
    {
        if (!key.IsSymbol)
        {
            if (key.Name == "length")
                return false;
            if (_dense is not null && key.TryGetIndex(out uint index))
            {
                if (index < (uint)_count && !_dense[index].IsEmpty)
                {
                    if ((_elementFlags & PropertyFlags.Configurable) == 0)
                        return false;
                    _dense[index] = JsValue.Empty;
                    if (index == (uint)_count - 1)
                    {
                        while (_count > 0 && _dense[_count - 1].IsEmpty)
                            _count--;
                    }
                }
                return true;
            }
        }
        return base.Delete(key);
    }

    public override void CollectOwnKeys(List<PropertyKey> keys) => OrderKeys(keys, DenseIndices(), ["length"]);

    private IEnumerable<uint> DenseIndices()
    {
        if (_dense is null)
            yield break;
        for (int i = 0; i < _count; i++)
        {
            if (!_dense[i].IsEmpty)
                yield return (uint)i;
        }
    }

    // A data definition that leaves a dense element writable, enumerable and configurable.
    private static bool IsPlainData(in PropertyDescriptor descriptor, bool present)
    {
        DescriptorFields fields = descriptor.Fields;
        if ((fields & (DescriptorFields.Get | DescriptorFields.Set)) != 0)
            return false;
        if ((fields & DescriptorFields.Writable) != 0 && !descriptor.Writable)
            return false;
        if ((fields & DescriptorFields.Enumerable) != 0 && !descriptor.Enumerable)
            return false;
        if ((fields & DescriptorFields.Configurable) != 0 && !descriptor.Configurable)
            return false;
        // A new element with an attribute left out would default it to false.
        return present || (fields & DescriptorFields.Attributes) == DescriptorFields.Attributes;
    }

    private bool DefineLength(in PropertyDescriptor descriptor)
    {
        if ((descriptor.Fields & (DescriptorFields.Get | DescriptorFields.Set)) != 0)
            return false;
        if ((descriptor.Fields & DescriptorFields.Configurable) != 0 && descriptor.Configurable)
            return false;
        if ((descriptor.Fields & DescriptorFields.Enumerable) != 0 && descriptor.Enumerable)
            return false;
        bool done = true;
        if ((descriptor.Fields & DescriptorFields.Value) != 0)
        {
            double number = descriptor.Value.IsObject ? double.NaN : Operations.PrimitiveToNumber(descriptor.Value);
            if (number != Math.Floor(number) || number is < 0 or > uint.MaxValue)
                throw JsException.Range("Invalid array length");
            uint length = (uint)number;
            if (length != _length)
            {
                if (!_lengthWritable)
                    return false;
                done = Truncate(length);
            }
        }
        if ((descriptor.Fields & DescriptorFields.Writable) != 0)
        {
            if (descriptor.Writable && !_lengthWritable)
                return false;
            _lengthWritable = descriptor.Writable;
        }
        return done;
    }

    // Sets the length and deletes the elements past it, the last first; false when one cannot be deleted, which then
    // stays the last.
    private bool Truncate(uint length)
    {
        uint kept = length;
        if (_dense is not null)
        {
            if (length < (uint)_count)
            {
                if ((_elementFlags & PropertyFlags.Configurable) == 0)
                {
                    int last = _count;
                    while (last > length && _dense[last - 1].IsEmpty)
                        last--;
                    kept = (uint)last;
                }
                Array.Clear(_dense, (int)kept, _count - (int)kept);
                _count = (int)kept;
            }
        }
        else if (length < _length)
        {
            var keys = new List<PropertyKey>();
            base.CollectOwnKeys(keys);
            for (int i = keys.Count - 1; i >= 0; i--)
            {
                if (!keys[i].TryGetIndex(out uint index))
                    continue;
                if (index < length)
                    break;
                if (!base.Delete(keys[i]))
                {
                    kept = index + 1;
                    break;
                }
            }
        }
        _length = kept;
        return kept == length;
    }

    public override void Restrict(bool freeze)
    {
        base.Restrict(freeze);
        if (_dense is not null)
            _elementFlags &= freeze ? PropertyFlags.Enumerable : ~PropertyFlags.Configurable;
        if (freeze)
            _lengthWritable = false;
    }

    public override bool IsRestricted(bool frozen)
    {
        if (!base.IsRestricted(frozen) || (frozen && _lengthWritable))
            return false;
        PropertyFlags lacking = frozen ? PropertyFlags.Configurable | PropertyFlags.Writable : PropertyFlags.Configurable;
        if (_dense is null || (_elementFlags & lacking) == 0)
            return true;
        Heap.Step(_count);
        for (int i = 0; i < _count; i++)
        {
            if (!_dense[i].IsEmpty)
                return false;
        }
        return true;
    }

    private void MakeSparse()
    {
        JsValue[] dense = _dense!;
        Heap.Step(_count);
        _dense = null;
        for (int i = 0; i < _count; i++)
        {
            if (!dense[i].IsEmpty)
                Add(NumberFormatter.ToString((uint)i), dense[i], _elementFlags);
        }
        _count = 0;
        _elementFlags = PropertyFlags.Default;
    }

    private void EnsureCapacity(int capacity)
    {
        if (capacity <= _dense!.Length)
            return;
        if (capacity > MaxElements)
            throw JsException.Range("Invalid array length");
        int size = Math.Min(Math.Max(capacity, Math.Max(8, _dense.Length * 2)), MaxElements);
        Heap.Allocate((long)size * Heap.ValueBytes);
        Array.Resize(ref _dense, size);
    }
}
