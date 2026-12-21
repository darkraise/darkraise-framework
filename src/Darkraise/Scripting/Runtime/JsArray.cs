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

    public bool IsDense => _dense is not null;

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

    // Fast paths for the interpreter: a present dense element.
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
        if (_dense is null)
            return false;
        if (index < (uint)_count && !_dense[index].IsEmpty)
        {
            _dense[index] = value;
            return true;
        }
        return false;
    }

    // Adds an element, or a hole for an Empty value, to an array no script has seen.
    public void Append(JsValue value)
    {
        EnsureCapacity(_count + 1);
        _dense![_count++] = value;
        _length++;
    }

    public void Push(JsValue value)
    {
        if (_dense is not null && _count == _length && Extensible && _lengthWritable)
        {
            Append(value);
            return;
        }
        DefineOwnProperty(new PropertyKey(NumberFormatter.ToString(_length)), PropertyDescriptor.Data(value));
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (!key.IsSymbol)
        {
            if (_dense is not null && key.TryGetIndex(out uint index))
            {
                if (index < (uint)_count && !_dense[index].IsEmpty)
                {
                    descriptor = PropertyDescriptor.Data(_dense[index]);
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
                if (index < (uint)_count)
                {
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
        if ((descriptor.Fields & DescriptorFields.Value) != 0)
        {
            double number = descriptor.Value.Tag == JsTag.Number ? descriptor.Value.Number : double.NaN;
            if (number != Math.Floor(number) || number is < 0 or > uint.MaxValue)
                throw JsException.Range("Invalid array length");
            uint length = (uint)number;
            if (length != _length)
            {
                if (!_lengthWritable)
                    return false;
                Truncate(length);
            }
        }
        if ((descriptor.Fields & DescriptorFields.Writable) != 0)
        {
            if (descriptor.Writable && !_lengthWritable)
                return false;
            _lengthWritable = descriptor.Writable;
        }
        return true;
    }

    private void Truncate(uint length)
    {
        if (_dense is not null)
        {
            if (length < (uint)_count)
            {
                Array.Clear(_dense, (int)length, _count - (int)length);
                _count = (int)length;
            }
        }
        else if (length < _length)
        {
            var keys = new List<PropertyKey>();
            base.CollectOwnKeys(keys);
            foreach (PropertyKey key in keys)
            {
                if (key.TryGetIndex(out uint index) && index >= length)
                    base.Delete(key);
            }
        }
        _length = length;
    }

    private void MakeSparse()
    {
        JsValue[] dense = _dense!;
        Heap.Step(_count);
        _dense = null;
        for (int i = 0; i < _count; i++)
        {
            if (!dense[i].IsEmpty)
                Add(NumberFormatter.ToString((uint)i), dense[i]);
        }
        _count = 0;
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
