namespace Darkraise.Scripting.Runtime;

/// <summary>
/// An <c>arguments</c> object. In sloppy code an element and the parameter of its place are one variable (ECMA-262 §10.4.4), until
/// the element is deleted, made read-only or given a getter; the compiler maps those a script could tell from copies.
/// </summary>
internal sealed class JsArguments(JsObject prototype) : JsObject(prototype)
{
    // By index; an entry without an environment is not mapped.
    private (Environment? Around, int Slot)[]? _parameters;

    public override string Class => "Arguments";

    public void Map(int index, Environment around, int slot)
    {
        if (!base.TryGetOwnProperty(NumberFormatter.ToString(index), out _))
            return;
        if (_parameters is null)
        {
            Heap.Allocate((index + 1L) * Heap.ValueBytes);
            _parameters = new (Environment?, int)[index + 1];
        }
        _parameters[index] = (around, slot);
    }

    private ref JsValue Parameter(uint index) => ref _parameters![index].Around!.Slots[_parameters[index].Slot];

    private bool IsMapped(in PropertyKey key, out uint index)
    {
        index = 0;
        return _parameters is { } parameters
            && key.TryGetIndex(out index)
            && index < parameters.Length
            && parameters[index].Around is not null;
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (!base.TryGetOwnProperty(key, out descriptor))
            return false;
        if (IsMapped(key, out uint index))
            descriptor.Value = Parameter(index);
        return true;
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (!IsMapped(key, out uint index))
            return base.DefineOwnProperty(key, descriptor);
        bool isAccessor = (descriptor.Fields & (DescriptorFields.Get | DescriptorFields.Set)) != 0;
        bool hasValue = (descriptor.Fields & DescriptorFields.Value) != 0;
        bool ends = isAccessor || (descriptor.Fields & DescriptorFields.Writable) != 0 && !descriptor.Writable;
        if (ends && !isAccessor && !hasValue)
            base.DefineOwnProperty(key, PropertyDescriptor.ValueOnly(Parameter(index)));
        if (!base.DefineOwnProperty(key, descriptor))
            return false;
        if (hasValue)
            Parameter(index) = descriptor.Value;
        if (ends)
            _parameters![index] = default;
        return true;
    }

    public override bool Delete(in PropertyKey key)
    {
        if (!base.Delete(key))
            return false;
        if (IsMapped(key, out uint index))
            _parameters![index] = default;
        return true;
    }

    public override void Restrict(bool freeze)
    {
        for (uint i = 0; freeze && i < (_parameters?.Length ?? 0); i++)
            if (_parameters![i].Around is not null)
                base.DefineOwnProperty(NumberFormatter.ToString(i), PropertyDescriptor.ValueOnly(Parameter(i)));
        if (freeze)
            _parameters = null;
        base.Restrict(freeze);
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add((_parameters?.Length ?? 0) * (long)Heap.ValueBytes);
        foreach ((Environment? around, _) in _parameters ?? [])
            tracer.Visit(around);
    }
}
