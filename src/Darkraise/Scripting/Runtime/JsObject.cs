using System.Runtime.CompilerServices;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// An ordinary object: a prototype, an extensible flag and own properties in insertion order. Exotic objects (arrays,
/// string wrappers) override the own-property operations; <see cref="Get(in PropertyKey, JsValue)"/>,
/// <see cref="Set"/> and <see cref="HasProperty"/> walk the prototype chain through them.
/// </summary>
internal class JsObject(JsObject? prototype) : HeapItem(Heap.ObjectBytes)
{
    // An index in a list, then its key: a string of up to ten digits.
    private const int IndexKeyBytes = 2 * sizeof(uint) + Heap.HeaderBytes + 20;

    private PropertyMap? _properties;

    // Private fields, methods and accessors, which no operation on properties sees.
    private PropertyMap? _privates;

    public JsObject? Prototype { get; private set; } = prototype;

    public bool Extensible { get; set; } = true;

    // Object.prototype's prototype cannot be set.
    public bool HasFixedPrototype { get; init; }

    public PropertyMap Properties => _properties ??= new PropertyMap();

    // The tag Object.prototype.toString shows when the object has no Symbol.toStringTag.
    public virtual string Class => "Object";

    public virtual bool IsCallable => false;

    public JsValue AsValue() => JsValue.From(this);

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Heap.ObjectBytes);
        tracer.Visit(Prototype);
        _properties?.Trace(tracer);
        _privates?.Trace(tracer);
    }

    // Private elements.

    public bool HasPrivate(PrivateName name) => _privates?.Find(name) >= 0;

    // The element's slot; a null reference when the object has none of that name.
    public ref PropertyMap.Slot FindPrivate(PrivateName name)
    {
        int index = _privates?.Find(name) ?? -1;
        return ref index < 0 ? ref Unsafe.NullRef<PropertyMap.Slot>() : ref _privates!.At(index);
    }

    public void AddPrivate(PrivateName name, JsValue value, JsObject? getter, JsObject? setter, PropertyFlags flags) =>
        (_privates ??= new PropertyMap()).Add(name, value, getter, setter, flags);

    // Own properties.

    public virtual bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        int index = _properties?.Find(key) ?? -1;
        if (index < 0)
        {
            descriptor = default;
            return false;
        }
        ref PropertyMap.Slot slot = ref _properties!.At(index);
        descriptor = new PropertyDescriptor { Flags = slot.Flags };
        if (descriptor.IsAccessor)
            (descriptor.Getter, descriptor.Setter) = (slot.Getter, slot.Setter);
        else
            descriptor.Value = slot.Value;
        return true;
    }

    // ValidateAndApplyPropertyDescriptor over the ordinary own properties.
    public virtual bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        int index = _properties?.Find(key) ?? -1;
        if (index < 0)
        {
            if (!Extensible)
                return false;
            bool accessor = (descriptor.Fields & (DescriptorFields.Get | DescriptorFields.Set)) != 0;
            PropertyFlags flags = descriptor.Flags & ~PropertyFlags.Accessor;
            if (accessor)
                flags = (flags & ~PropertyFlags.Writable) | PropertyFlags.Accessor;
            Properties.Add(
                key,
                accessor ? default : descriptor.Value,
                descriptor.Getter,
                descriptor.Setter,
                Masked(descriptor, flags)
            );
            return true;
        }
        ref PropertyMap.Slot slot = ref _properties!.At(index);
        return Apply(ref slot, descriptor);
    }

    public virtual bool Delete(in PropertyKey key)
    {
        int index = _properties?.Find(key) ?? -1;
        if (index < 0)
            return true;
        if ((_properties!.At(index).Flags & PropertyFlags.Configurable) == 0)
            return false;
        _properties.Remove(key);
        return true;
    }

    // Own keys in the order of OrdinaryOwnPropertyKeys: array indices ascending, then strings, then symbols, each in
    // creation order.
    public virtual void CollectOwnKeys(List<PropertyKey> keys) => OrderKeys(keys, [], null);

    public bool SetPrototype(JsObject? prototype)
    {
        if (ReferenceEquals(prototype, Prototype))
            return true;
        if (!Extensible || HasFixedPrototype)
            return false;
        int hops = 0;
        for (JsObject? p = prototype; p is not null; p = p.Next(ref hops))
        {
            if (ReferenceEquals(p, this))
                return false;
        }
        Prototype = prototype;
        return true;
    }

    // SetIntegrityLevel: no new properties, none configurable and, frozen, no data property writable.
    public virtual void Restrict(bool freeze)
    {
        Extensible = false;
        if (_properties is null)
            return;
        Heap.Step(_properties.SlotCount);
        for (int i = 0; i < _properties.SlotCount; i++)
        {
            ref PropertyMap.Slot slot = ref _properties.At(i);
            slot.Flags &=
                freeze && (slot.Flags & PropertyFlags.Accessor) == 0 ? PropertyFlags.Enumerable : ~PropertyFlags.Configurable;
        }
    }

    // TestIntegrityLevel: whether the object is sealed, or frozen.
    public virtual bool IsRestricted(bool frozen)
    {
        if (Extensible)
            return false;
        if (_properties is null)
            return true;
        Heap.Step(_properties.SlotCount);
        for (int i = 0; i < _properties.SlotCount; i++)
        {
            ref PropertyMap.Slot slot = ref _properties.At(i);
            if (!slot.Removed && (slot.Flags & (frozen ? PropertyFlags.Hidden : PropertyFlags.Configurable)) != 0)
                return false;
        }
        return true;
    }

    // Whether the object may have properties an array index names, for an array whose prototypes include it.
    public virtual bool MayHaveIndices => _properties?.HasIndexKeys == true;

    protected bool InheritsIndices
    {
        get
        {
            int hops = 0;
            for (JsObject? p = Next(ref hops); p is not null; p = p.Next(ref hops))
            {
                if (p.MayHaveIndices)
                    return true;
            }
            return false;
        }
    }

    // Adds a property known to be absent, as built-ins and literals do.
    public void Add(in PropertyKey key, JsValue value, PropertyFlags flags = PropertyFlags.Default) =>
        Properties.Add(key, value, null, null, flags);

    public void AddAccessor(in PropertyKey key, JsObject? getter, JsObject? setter, PropertyFlags flags) =>
        Properties.Add(key, default, getter, setter, (flags & ~PropertyFlags.Writable) | PropertyFlags.Accessor);

    // Inherited operations.

    // The prototype, for a walk up the chain. A script can make a chain of any length, so past the few levels of an
    // ordinary one each level counts as a step.
    public JsObject? Next(ref int hops)
    {
        if (++hops > 32)
            Heap.Step();
        return Prototype;
    }

    // Whether the property map alone says what own properties the object has. Any class not named here has the last word on
    // its own; an array has it for its length and its indices only.
    private bool IsOrdinary =>
        GetType() == typeof(JsObject) || GetType() == typeof(ScriptFunction) || GetType() == typeof(NativeFunction);

    // Get for one place in the code (PropertyMap.Find with a hint): the slot of a data property, or a null reference when
    // only Get can tell.
    public ref PropertyMap.Slot FindData(ref PropertyKey key, ref int hint)
    {
        JsObject? o = this;
        for (int hops = 0; o is not null && hops < 16; hops++, o = o.Prototype)
        {
            if (!o.IsOrdinary && !(o is JsArray && JsArray.IsOrdinaryKey(key)))
                break;
            if (o._properties is not { } map)
                continue;
            int index = map.Find(ref key, ref hint);
            if (index < 0)
                continue;
            ref PropertyMap.Slot slot = ref map.At(index);
            if ((slot.Flags & PropertyFlags.Accessor) != 0)
                break;
            return ref slot;
        }
        return ref Unsafe.NullRef<PropertyMap.Slot>();
    }

    // Creates a property as a literal's or a class's code does, when nothing but the property map is concerned; false
    // leaves it to CreateDataProperty.
    public bool TryCreate(in PropertyKey key, in JsValue value)
    {
        if (!IsOrdinary || !Extensible || _properties?.Find(key) >= 0)
            return false;
        Properties.Add(key, value, null, null, PropertyFlags.Default);
        return true;
    }

    // Assigns to an own property that takes any value, or creates it when no object on the prototype chain has a say in
    // it; false leaves it to Set.
    public bool TrySetOwn(ref PropertyKey key, ref int hint, in JsValue value)
    {
        if (!IsOrdinary)
            return false;
        int index = _properties?.Find(ref key, ref hint) ?? -1;
        if (index < 0)
        {
            if (!Extensible)
                return false;
            JsObject? o = Prototype;
            for (int hops = 0; o is not null; hops++, o = o.Prototype)
            {
                if (hops == 16 || !o.IsOrdinary || o._properties?.Find(key) >= 0)
                    return false;
            }
            // Where the next object made here will have it.
            hint = Properties.Add(key, value, null, null, PropertyFlags.Default);
            return true;
        }
        ref PropertyMap.Slot slot = ref _properties!.At(index);
        if ((slot.Flags & (PropertyFlags.Accessor | PropertyFlags.Writable)) != PropertyFlags.Writable)
            return false;
        JsValue.Copy(value, out slot.Value);
        return true;
    }

    public JsValue Get(in PropertyKey key) => Get(key, AsValue());

    public JsValue Get(in PropertyKey key, JsValue receiver)
    {
        int hops = 0;
        for (JsObject? o = this; o is not null; o = o.Next(ref hops))
        {
            if (!o.TryGetOwnProperty(key, out PropertyDescriptor descriptor))
                continue;
            if (!descriptor.IsAccessor)
                return descriptor.Value;
            return descriptor.Getter is JsFunction getter ? getter.Call(receiver, []) : JsValue.Undefined;
        }
        return JsValue.Undefined;
    }

    // OrdinarySet: false when the assignment is refused (a read-only property, no setter, not extensible).
    public bool Set(in PropertyKey key, JsValue value, JsValue receiver)
    {
        JsObject? owner = null;
        int hops = 0;
        for (JsObject? o = this; o is not null; o = o.Next(ref hops))
        {
            if (!o.TryGetOwnProperty(key, out PropertyDescriptor descriptor))
                continue;
            if (descriptor.IsAccessor)
            {
                if (descriptor.Setter is not JsFunction setter)
                    return false;
                setter.Call(receiver, [value]);
                return true;
            }
            if (!descriptor.Writable)
                return false;
            owner = o;
            break;
        }
        if (receiver.ObjectOrNull is not { } target)
            return false;
        if (ReferenceEquals(owner, target))
            return target.DefineOwnProperty(key, PropertyDescriptor.ValueOnly(value));
        if (!ReferenceEquals(target, this) && target.TryGetOwnProperty(key, out PropertyDescriptor existing))
        {
            if (existing.IsAccessor || !existing.Writable)
                return false;
            return target.DefineOwnProperty(key, PropertyDescriptor.ValueOnly(value));
        }
        return target.DefineOwnProperty(key, PropertyDescriptor.Data(value));
    }

    public bool HasProperty(in PropertyKey key)
    {
        int hops = 0;
        for (JsObject? o = this; o is not null; o = o.Next(ref hops))
        {
            if (o.TryGetOwnProperty(key, out _))
                return true;
        }
        return false;
    }

    public bool HasOwnProperty(in PropertyKey key) => TryGetOwnProperty(key, out _);

    public bool CreateDataProperty(in PropertyKey key, JsValue value) => DefineOwnProperty(key, PropertyDescriptor.Data(value));

    // Helpers for exotic objects.

    // Orders the ordinary keys with an exotic object's own index keys (ascending) and leading strings first.
    protected void OrderKeys(List<PropertyKey> keys, IEnumerable<uint> exoticIndices, string[]? leadingStrings)
    {
        int count = _properties?.Count ?? 0;
        Heap.Step(_properties?.SlotCount ?? 0);
        Heap.Allocate(2L * count * IntPtr.Size);
        var all = new List<PropertyKey>(count);
        _properties?.CollectKeys(all);
        List<uint>? indices = null;
        foreach (uint index in exoticIndices)
        {
            Heap.Step();
            Heap.Allocate(IndexKeyBytes);
            (indices ??= []).Add(index);
        }
        if (_properties?.HasIndexKeys == true)
        {
            foreach (PropertyKey key in all)
            {
                if (!key.TryGetIndex(out uint index))
                    continue;
                Heap.Allocate(IndexKeyBytes);
                (indices ??= []).Add(index);
            }
        }
        if (indices is not null)
        {
            indices.Sort();
            foreach (uint index in indices)
                keys.Add(new PropertyKey(NumberFormatter.ToString(index)));
        }
        if (leadingStrings is not null)
        {
            foreach (string name in leadingStrings)
                keys.Add(name);
        }
        bool symbols = false;
        foreach (PropertyKey key in all)
        {
            if (key.IsSymbol)
                symbols = true;
            else if (!key.TryGetIndex(out _))
                keys.Add(key);
        }
        if (!symbols)
            return;
        foreach (PropertyKey key in all)
        {
            if (key.IsSymbol)
                keys.Add(key);
        }
    }

    private static PropertyFlags Masked(in PropertyDescriptor descriptor, PropertyFlags flags)
    {
        // Absent attributes default to false for a new property.
        if ((descriptor.Fields & DescriptorFields.Writable) == 0)
            flags &= ~PropertyFlags.Writable;
        if ((descriptor.Fields & DescriptorFields.Enumerable) == 0)
            flags &= ~PropertyFlags.Enumerable;
        if ((descriptor.Fields & DescriptorFields.Configurable) == 0)
            flags &= ~PropertyFlags.Configurable;
        return flags;
    }

    // The existing-property half of ValidateAndApplyPropertyDescriptor.
    protected static bool Apply(ref PropertyMap.Slot slot, in PropertyDescriptor descriptor)
    {
        DescriptorFields fields = descriptor.Fields;
        bool configurable = (slot.Flags & PropertyFlags.Configurable) != 0;
        bool isAccessor = (slot.Flags & PropertyFlags.Accessor) != 0;
        bool toAccessor = (fields & (DescriptorFields.Get | DescriptorFields.Set)) != 0;
        bool toData = (fields & (DescriptorFields.Value | DescriptorFields.Writable)) != 0;
        if (!configurable)
        {
            if ((fields & DescriptorFields.Configurable) != 0 && descriptor.Configurable)
                return false;
            if (
                (fields & DescriptorFields.Enumerable) != 0
                && descriptor.Enumerable != ((slot.Flags & PropertyFlags.Enumerable) != 0)
            )
                return false;
            if ((toAccessor && !isAccessor) || (toData && isAccessor))
                return false;
            if (isAccessor)
            {
                if ((fields & DescriptorFields.Get) != 0 && !ReferenceEquals(descriptor.Getter, slot.Getter))
                    return false;
                if ((fields & DescriptorFields.Set) != 0 && !ReferenceEquals(descriptor.Setter, slot.Setter))
                    return false;
            }
            else if ((slot.Flags & PropertyFlags.Writable) == 0)
            {
                if ((fields & DescriptorFields.Writable) != 0 && descriptor.Writable)
                    return false;
                if ((fields & DescriptorFields.Value) != 0 && !Operations.SameValue(descriptor.Value, slot.Value))
                    return false;
            }
        }
        if (toAccessor && !isAccessor)
        {
            slot.Value = default;
            slot.Flags = (slot.Flags & ~PropertyFlags.Writable) | PropertyFlags.Accessor;
        }
        else if (toData && isAccessor)
        {
            slot.Getter = null;
            slot.Setter = null;
            slot.Flags &= ~(PropertyFlags.Accessor | PropertyFlags.Writable);
        }
        if ((fields & DescriptorFields.Value) != 0)
            slot.Value = descriptor.Value;
        if ((fields & DescriptorFields.Get) != 0)
            slot.Getter = descriptor.Getter;
        if ((fields & DescriptorFields.Set) != 0)
            slot.Setter = descriptor.Setter;
        if ((fields & DescriptorFields.Writable) != 0 && (slot.Flags & PropertyFlags.Accessor) == 0)
            slot.Flags = descriptor.Writable ? slot.Flags | PropertyFlags.Writable : slot.Flags & ~PropertyFlags.Writable;
        if ((fields & DescriptorFields.Enumerable) != 0)
            slot.Flags = descriptor.Enumerable ? slot.Flags | PropertyFlags.Enumerable : slot.Flags & ~PropertyFlags.Enumerable;
        if ((fields & DescriptorFields.Configurable) != 0)
            slot.Flags = descriptor.Configurable
                ? slot.Flags | PropertyFlags.Configurable
                : slot.Flags & ~PropertyFlags.Configurable;
        return true;
    }
}

/// <summary>An <c>arguments</c> object: ordinary, with its own tag. It is unmapped: assigning to it changes no parameter.</summary>
internal sealed class JsArguments(JsObject prototype) : JsObject(prototype)
{
    public override string Class => "Arguments";
}

/// <summary>An error object, with the place in the source where it was made, for the report of an uncaught error.</summary>
internal sealed class JsError(JsObject prototype) : JsObject(prototype)
{
    public override string Class => "Error";

    public SourcePosition Position { get; set; }
}

/// <summary>A Boolean, Number, String or Symbol wrapper object.</summary>
internal sealed class JsPrimitiveObject(JsObject prototype, JsValue primitive) : JsObject(prototype)
{
    public JsValue Primitive { get; } = primitive;

    public override string Class =>
        Primitive.Tag switch
        {
            JsTag.String => "String",
            JsTag.Number => "Number",
            JsTag.Boolean => "Boolean",
            _ => "Object",
        };

    private string? Text => Primitive.Tag == JsTag.String ? Primitive.AsStringUnchecked : null;

    public override bool MayHaveIndices => Primitive.Tag == JsTag.String && Primitive.StringLength > 0 || base.MayHaveIndices;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Primitive);
    }

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (Text is { } text)
        {
            if (key.TryGetIndex(out uint index) && index < text.Length)
            {
                descriptor = PropertyDescriptor.Data(text[(int)index].ToString(), PropertyFlags.Enumerable);
                return true;
            }
            if (!key.IsSymbol && key.Name == "length")
            {
                descriptor = PropertyDescriptor.Data(text.Length, PropertyFlags.None);
                return true;
            }
        }
        return base.TryGetOwnProperty(key, out descriptor);
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (!IsTextProperty(key))
            return base.DefineOwnProperty(key, descriptor);
        // Nothing of the text can change: only a definition that says what is so already is accepted.
        TryGetOwnProperty(key, out PropertyDescriptor own);
        var slot = new PropertyMap.Slot { Value = own.Value, Flags = own.Flags };
        return Apply(ref slot, descriptor);
    }

    public override bool Delete(in PropertyKey key) => !IsTextProperty(key) && base.Delete(key);

    private bool IsTextProperty(in PropertyKey key) =>
        Primitive.Tag == JsTag.String
        && (key.TryGetIndex(out uint index) ? index < Primitive.StringLength : !key.IsSymbol && key.Name == "length");

    public override void CollectOwnKeys(List<PropertyKey> keys)
    {
        if (Text is { } text)
            OrderKeys(keys, Enumerable.Range(0, text.Length).Select(i => (uint)i), ["length"]);
        else
            base.CollectOwnKeys(keys);
    }
}
