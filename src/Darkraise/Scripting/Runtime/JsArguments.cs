namespace Darkraise.Scripting.Runtime;

/// <summary>
/// An <c>arguments</c> object. In sloppy code an element and the parameter of its place are one variable (ECMA-262 §10.4.4), until
/// the element is deleted, made read-only or given a getter; the compiler maps those a script could tell from copies.
/// </summary>
internal sealed class JsArguments : JsObject
{
    private readonly Realm _realm;
    private readonly ScriptFunction? _callee;

    // By index; an entry without an environment is not mapped.
    private (Environment? Around, int Slot)[]? _parameters;

    // The callee is null where asking for it is an error.
    public JsArguments(Realm realm, JsValue[] values, ScriptFunction? callee)
        : base(realm.ObjectPrototype)
    {
        (_realm, _callee, Whole) = (realm, callee, values);
        MakesOwn = true;
    }

    // What the function was called with, for as long as no script changed a property or asked for more than an element and the
    // length: most never do, and the object needs no map.
    public JsValue[]? Whole { get; private set; }

    public override string Class => "Arguments";

    public bool TryGetWhole(uint index, out JsValue value)
    {
        if (Whole is not { } whole || index >= (uint)whole.Length)
        {
            value = default;
            return false;
        }
        value =
            _parameters is { } parameters && index < parameters.Length && parameters[index].Around is not null
                ? Parameter(index)
                : whole[index];
        return true;
    }

    protected override PropertyMap MakeOwn()
    {
        JsValue[] values = Whole!;
        var map = new PropertyMap();
        for (int i = 0; i < values.Length; i++)
            map.Add(NumberFormatter.ToString((uint)i), values[i], null, null, PropertyFlags.Default);
        map.Add("length", values.Length, null, null, PropertyFlags.Hidden);
        map.Add(_realm.SymbolIterator, _realm.ArrayValues, null, null, PropertyFlags.Hidden);
        if (_callee is not null)
            map.Add("callee", _callee.AsValue(), null, null, PropertyFlags.Hidden);
        else
            map.Add("callee", default, _realm.RefusedAccess, _realm.RefusedAccess, PropertyFlags.Accessor);
        Whole = null;
        return map;
    }

    public void Map(int index, Environment around, int slot)
    {
        if (index >= Whole!.Length)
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
        if (Whole is { } whole)
        {
            if (key.Reference is "length")
            {
                descriptor = PropertyDescriptor.Data(whole.Length, PropertyFlags.Hidden);
                return true;
            }
            if (key.TryGetIndex(out uint place))
            {
                bool isElement = TryGetWhole(place, out JsValue value);
                descriptor = isElement ? PropertyDescriptor.Data(value) : default;
                return isElement;
            }
        }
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
        tracer.Add(((_parameters?.Length ?? 0) + (Whole?.Length ?? 0)) * (long)Heap.ValueBytes);
        foreach (JsValue value in Whole ?? [])
            tracer.Visit(value);
        tracer.Visit(_callee);
        foreach ((Environment? around, _) in _parameters ?? [])
            tracer.Visit(around);
    }
}
