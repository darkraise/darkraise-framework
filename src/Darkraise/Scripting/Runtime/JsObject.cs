using System.Runtime.CompilerServices;
using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime;

/// <summary>
/// An ordinary object: a prototype, an extensible flag and own properties in insertion order. Exotic objects (arrays,
/// string wrappers) override the own-property operations; <see cref="Get(in PropertyKey, JsValue)"/>,
/// <see cref="Set"/> and <see cref="HasProperty"/> walk the prototype chain through them.
/// </summary>
internal class JsObject : HeapItem
{
    // An index in a list, then its key: a string of up to ten digits.
    private const int IndexKeyBytes = 2 * sizeof(uint) + Heap.HeaderBytes + 20;

    // Raised when an object that others inherit from changes in anything but its values: what a place in the code found on
    // a prototype, or found none to have, holds until then. Shared by all engines, whose changes only make each other
    // look again.
    private static long s_inheritance;

    // With a layout the values of its keys, else the property map, if any.
    private ObjectLayout? _layout;
    private object? _store;
    private Extras? _extras;

    private sealed class Extras
    {
        // Private fields, methods and accessors, which no operation on properties sees.
        public PropertyMap? Privates;

        // Of the objects that have this one as their prototype.
        public ObjectLayout? Empty;
    }

    public JsObject(JsObject? prototype)
        : base(Heap.ObjectBytes)
    {
        Prototype = prototype;
        if (prototype is { IsPrototype: false })
            prototype.IsPrototype = true;
    }

    // An object with the values of a layout under that prototype.
    public JsObject(JsObject prototype, ObjectLayout layout, JsValue[] values)
        : this(prototype)
    {
        _layout = layout;
        _store = values;
    }

    // An object without properties, ready for those the code that makes it gives it.
    public static JsObject Create(JsObject prototype) => new(prototype, prototype.EmptyLayout, []);

    // The same with room for as many.
    public static JsObject Create(JsObject prototype, int count)
    {
        if (count == 0)
            return Create(prototype);
        Heap.Allocate(Heap.HeaderBytes + (long)count * Heap.ValueBytes);
        return new JsObject(prototype, prototype.EmptyLayout, new JsValue[count]);
    }

    public JsObject? Prototype { get; private set; }

    private bool IsPrototype { get; set; }

    // An object that takes no more properties has a map.
    public bool Extensible
    {
        get;
        set
        {
            if (!value)
                LeaveLayout();
            field = value;
        }
    } = true;

    // Answers by traps: whoever reads a property of its own or walks the prototype chain has to ask it.
    protected internal bool IsProxy { get; protected init; }

    // Object.prototype's prototype cannot be set.
    public bool HasFixedPrototype { get; init; }

    private JsValue[] Values => Unsafe.As<JsValue[]>(_store!);

    // Null while the object has a layout or no property.
    private PropertyMap? Map => _layout is null ? Unsafe.As<PropertyMap?>(_store) ?? Made() : null;

    // The map a key can be in.
    private PropertyMap? MapWith(in PropertyKey key) => _store is null && MakesOwn && !IsMadeLate(key) ? null : Map;

    // Most functions are called and never asked for the properties that all functions have: such an object gets its map
    // when somebody asks for one of them, for all of its properties or for a change.
    protected bool MakesOwn { private get; set; }

    protected virtual PropertyMap MakeOwn() => throw new InvalidOperationException();

    private bool IsMadeLate(in PropertyKey key) => this is JsArguments || key.Reference is "length" or "name" or "prototype";

    private PropertyMap? Made()
    {
        if (!MakesOwn)
            return null;
        PropertyMap map = MakeOwn();
        MakesOwn = false;
        _store = map;
        return map;
    }

    // The map to add to or change.
    private PropertyMap Properties
    {
        get
        {
            LeaveLayout();
            _store ??= Made() ?? new PropertyMap();
            return Unsafe.As<PropertyMap>(_store);
        }
    }

    private void LeaveLayout()
    {
        if (_layout is not { } layout)
            return;
        var map = new PropertyMap();
        for (int i = 0; i < layout.Count; i++)
            map.Add(layout.Keys[i], Values[i], null, null, PropertyFlags.Default);
        _layout = null;
        _store = map;
    }

    // The empty layout of the objects that inherit from this one.
    public ObjectLayout EmptyLayout => (_extras ??= new Extras()).Empty ??= new ObjectLayout();

    // Adds a plain property the object does not have to its layout; false leaves it to the map.
    private bool TryAddShared(in PropertyKey key, in JsValue value)
    {
        if (_layout is null && (_store is not null || GetType() != typeof(JsObject) || Prototype is null || !Extensible))
            return false;
        if ((_layout ?? Prototype!.EmptyLayout).With(key) is not { } next)
            return false;
        Append(next, value);
        return true;
    }

    private void Append(ObjectLayout next, in JsValue value)
    {
        int index = next.Count - 1;
        JsValue[] values = Unsafe.As<JsValue[]?>(_store) ?? [];
        if (values.Length == 0)
        {
            // What an object made without room for any has is an empty array shared by all.
            int capacity = next.Capacity;
            Heap.Allocate(Heap.HeaderBytes + (long)capacity * Heap.ValueBytes);
            _store = values = new JsValue[capacity];
        }
        else if (index == values.Length)
        {
            Heap.Allocate(Heap.HeaderBytes + 2L * index * Heap.ValueBytes);
            Array.Resize(ref values, 2 * index);
            _store = values;
        }
        JsValue.Copy(value, out values[index]);
        _layout = next;
        NoteChange();
    }

    private void NoteChange()
    {
        if (IsPrototype)
            Interlocked.Increment(ref s_inheritance);
    }

    // The tag Object.prototype.toString shows when the object has no Symbol.toStringTag.
    public virtual string Class => "Object";

    public virtual bool IsCallable => false;

    public JsValue AsValue() => JsValue.From(this);

    internal override void Trace(HeapTracer tracer)
    {
        tracer.Add(Heap.ObjectBytes);
        tracer.Visit(Prototype);
        if (_layout is { } layout)
        {
            JsValue[] values = Values;
            tracer.Add(Heap.HeaderBytes + (long)values.Length * Heap.ValueBytes);
            for (int i = 0; i < layout.Count; i++)
                tracer.Visit(values[i]);
        }
        else
            Unsafe.As<PropertyMap?>(_store)?.Trace(tracer);
        if (_extras is null)
            return;
        _extras.Privates?.Trace(tracer);
        tracer.Add(_extras.Empty?.Bytes ?? 0);
    }

    // Private elements.

    public bool HasPrivate(PrivateName name) => _extras?.Privates?.Find(name) >= 0;

    // The element's slot; a null reference when the object has none of that name.
    public ref PropertyMap.Slot FindPrivate(PrivateName name)
    {
        PropertyMap? privates = _extras?.Privates;
        int index = privates?.Find(name) ?? -1;
        return ref index < 0 ? ref Unsafe.NullRef<PropertyMap.Slot>() : ref privates!.At(index);
    }

    public void AddPrivate(PrivateName name, JsValue value, JsObject? getter, JsObject? setter, PropertyFlags flags) =>
        ((_extras ??= new Extras()).Privates ??= new PropertyMap()).Add(name, value, getter, setter, flags);

    // Own properties.

    public virtual bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor) =>
        TryGetStored(key, out descriptor);

    // An own property as the object's map has it, whatever its class says of it: this runs no script and throws nothing.
    public bool TryGetStored(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (_layout is { } layout)
        {
            int place = layout.Find(key);
            descriptor = place < 0 ? default : new PropertyDescriptor { Flags = PropertyFlags.Default, Value = Values[place] };
            return place >= 0;
        }
        PropertyMap? map = MapWith(key);
        int index = map?.Find(key) ?? -1;
        if (index < 0)
        {
            descriptor = default;
            return false;
        }
        ref PropertyMap.Slot slot = ref map!.At(index);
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
        if (_layout is { } layout && layout.Find(key) is >= 0 and var place && descriptor.IsPlainData(isPresent: true))
        {
            if ((descriptor.Fields & DescriptorFields.Value) != 0)
                Values[place] = descriptor.Value;
            return true;
        }
        if (
            _layout is null == _store is null
            && _layout?.Find(key) is null or < 0
            && descriptor.IsPlainData(isPresent: false)
            && TryAddShared(key, descriptor.Value)
        )
            return true;
        NoteChange();
        PropertyMap map = Properties;
        int index = map.Find(key);
        if (index < 0)
        {
            if (!Extensible)
                return false;
            bool accessor = (descriptor.Fields & (DescriptorFields.Get | DescriptorFields.Set)) != 0;
            PropertyFlags flags = descriptor.Flags & ~PropertyFlags.Accessor;
            if (accessor)
                flags = (flags & ~PropertyFlags.Writable) | PropertyFlags.Accessor;
            map.Add(key, accessor ? default : descriptor.Value, descriptor.Getter, descriptor.Setter, Masked(descriptor, flags));
            return true;
        }
        ref PropertyMap.Slot slot = ref map.At(index);
        return Apply(ref slot, descriptor);
    }

    public virtual bool Delete(in PropertyKey key)
    {
        if (_layout?.Find(key) < 0 || _layout is null && MapWith(key) is null)
            return true;
        PropertyMap map = Properties;
        int index = map.Find(key);
        if (index < 0)
            return true;
        if ((map.At(index).Flags & PropertyFlags.Configurable) == 0)
            return false;
        map.Remove(key);
        NoteChange();
        return true;
    }

    // Own keys in the order of OrdinaryOwnPropertyKeys: array indices ascending, then strings, then symbols, each in
    // creation order.
    public virtual void CollectOwnKeys(List<PropertyKey> keys) => OrderKeys(keys, NoIndices, null);

    private static readonly uint[] NoIndices = [];

    // Whether a for-in loop may have to ask for names that only this object has.
    public bool MayEnumerate()
    {
        if (!IsOrdinary)
            return true;
        if (_layout is not null)
            return _layout.Count > 0;
        if (Map is not { } map)
            return false;
        Heap.Step(map.SlotCount);
        return map.HasEnumerable();
    }

    public virtual JsObject? PrototypeNow() => Prototype;

    public virtual bool IsExtensibleNow() => Extensible;

    public virtual bool PreventExtensions()
    {
        Extensible = false;
        return true;
    }

    public virtual bool SetPrototype(JsObject? prototype)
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
            if (p.IsProxy)
                break;
        }
        // Its layout is one of the old prototype's objects.
        LeaveLayout();
        Prototype = prototype;
        if (prototype is not null)
            prototype.IsPrototype = true;
        NoteChange();
        return true;
    }

    // SetIntegrityLevel: no new properties, none configurable and, frozen, no data property writable.
    public virtual void Restrict(bool freeze)
    {
        Extensible = false;
        if (Map is not { } map)
            return;
        NoteChange();
        Heap.Step(map.SlotCount);
        for (int i = 0; i < map.SlotCount; i++)
        {
            ref PropertyMap.Slot slot = ref map.At(i);
            slot.Flags &=
                freeze && (slot.Flags & PropertyFlags.Accessor) == 0 ? PropertyFlags.Enumerable : ~PropertyFlags.Configurable;
        }
    }

    // TestIntegrityLevel: whether the object is sealed, or frozen.
    public virtual bool IsRestricted(bool frozen)
    {
        if (Extensible)
            return false;
        if (Map is not { } map)
            return true;
        Heap.Step(map.SlotCount);
        for (int i = 0; i < map.SlotCount; i++)
        {
            ref PropertyMap.Slot slot = ref map.At(i);
            if (!slot.Removed && (slot.Flags & (frozen ? PropertyFlags.Hidden : PropertyFlags.Configurable)) != 0)
                return false;
        }
        return true;
    }

    // Whether the object may have properties an array index names, for an array whose prototypes include it.
    public virtual bool MayHaveIndices => Map?.HasIndexKeys == true;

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
    public void Add(in PropertyKey key, JsValue value, PropertyFlags flags = PropertyFlags.Default)
    {
        if (flags == PropertyFlags.Default && TryAddShared(key, value))
            return;
        Properties.Add(key, value, null, null, flags);
        NoteChange();
    }

    public void AddAccessor(in PropertyKey key, JsObject? getter, JsObject? setter, PropertyFlags flags)
    {
        Properties.Add(key, default, getter, setter, (flags & ~PropertyFlags.Writable) | PropertyFlags.Accessor);
        NoteChange();
    }

    // Inherited operations.

    // The prototype, for a walk up the chain. A script can make a chain of any length, so past the few levels of an
    // ordinary one each level counts as a step.
    public JsObject? Next(ref int hops)
    {
        if (++hops > 32)
            Heap.Step();
        return IsProxy ? PrototypeNow() : Prototype;
    }

    // Whether the property map alone says what own properties the object has. Any class not named here has the last word on
    // its own; an array has it for its length and its indices only.
    private bool IsOrdinary =>
        GetType() == typeof(JsObject) || GetType() == typeof(ScriptFunction) || GetType() == typeof(NativeFunction);

    // Get for one place in the code, which mostly meets objects made alike: where a data property's value is, or a null
    // reference when only Get can tell.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref JsValue FindData(ref PropertyKey key, ref KeySite site)
    {
        if (_layout is { } layout && layout.Id == site.Layout && site.Hops == 0)
            return ref Values[site.Index];
        return ref FindDataFrom(ref key, ref site);
    }

    private ref JsValue FindDataFrom(ref PropertyKey key, ref KeySite site)
    {
        JsObject? o = this;
        if (_layout is { } layout)
        {
            if (layout.Id == site.Layout && site.Inheritance == s_inheritance)
            {
                for (int i = site.Hops; i > 0; i--)
                    o = o!.Prototype;
                return ref o!._layout is null ? ref o.Map!.At(site.Index).Value : ref o.Values[site.Index];
            }
        }
        for (int hops = 0; o is not null && hops < 16; hops++, o = o.Prototype)
        {
            if (!o.IsOrdinary && !(o is JsArray && JsArray.IsOrdinaryKey(key)))
                break;
            int index;
            if (o._layout is { } own)
            {
                index = own.Find(key);
                if (index < 0)
                    continue;
                key = own.Keys[index];
                site.Remember(_layout, index, hops, s_inheritance);
                return ref o.Values[index];
            }
            if (o.MapWith(key) is not { } map)
                continue;
            index = map.Find(ref key, ref site.Slot);
            if (index < 0)
                continue;
            ref PropertyMap.Slot slot = ref map.At(index);
            if ((slot.Flags & PropertyFlags.Accessor) != 0)
                break;
            site.Remember(_layout, index, hops, s_inheritance);
            return ref slot.Value;
        }
        return ref Unsafe.NullRef<JsValue>();
    }

    // Creates a property as a literal's or a class's code does, when nothing but its own properties is concerned; false
    // leaves it to CreateDataProperty.
    public bool TryCreate(in PropertyKey key, in JsValue value)
    {
        if (!IsOrdinary || !Extensible || (_layout is { } layout ? layout.Find(key) : Map?.Find(key)) >= 0)
            return false;
        Add(key, value);
        return true;
    }

    // Assigns to an own property that takes any value, or creates it when no object on the prototype chain has a say in
    // it; false leaves it to Set.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TrySetOwn(ref PropertyKey key, ref KeySite site, in JsValue value)
    {
        if (_layout is { } layout)
        {
            if (layout.Id == site.Layout && site.Hops == 0)
            {
                JsValue.Copy(value, out Values[site.Index]);
                return true;
            }
            if (layout.Id == site.Before && site.AddedAt == s_inheritance && layout.With(key) is { } next)
            {
                Append(next, value);
                return true;
            }
        }
        return TrySetOwnSlow(ref key, ref site, value);
    }

    private bool TrySetOwnSlow(ref PropertyKey key, ref KeySite site, in JsValue value)
    {
        if (!IsOrdinary)
            return false;
        if (_layout is { } layout && layout.Find(key) is >= 0 and var place)
        {
            key = layout.Keys[place];
            site.Remember(layout, place, 0, s_inheritance);
            JsValue.Copy(value, out Values[place]);
            return true;
        }
        PropertyMap? map = Map;
        int index = map?.Find(ref key, ref site.Slot) ?? -1;
        if (index < 0)
            return TryAddOwn(ref key, ref site, value);
        ref PropertyMap.Slot slot = ref map!.At(index);
        if ((slot.Flags & (PropertyFlags.Accessor | PropertyFlags.Writable)) != PropertyFlags.Writable)
            return false;
        JsValue.Copy(value, out slot.Value);
        return true;
    }

    private bool TryAddOwn(ref PropertyKey key, ref KeySite site, in JsValue value)
    {
        if (!Extensible)
            return false;
        JsObject? o = Prototype;
        for (int hops = 0; o is not null; hops++, o = o.Prototype)
        {
            if (
                hops == 16
                || !o.IsOrdinary
                || (o._layout is { } inherited ? inherited.Find(key) : o.MapWith(key)?.Find(key)) >= 0
            )
                return false;
        }
        ObjectLayout? before = _layout;
        if (TryAddShared(key, value))
        {
            if (before is not null)
                site.RememberAdded(before, s_inheritance);
            return true;
        }
        // Where the next object made here will have it.
        site.Slot = Properties.Add(key, value, null, null, PropertyFlags.Default);
        NoteChange();
        return true;
    }

    public JsValue Get(in PropertyKey key) => Get(key, AsValue());

    // Get of a property mostly found at a known place of the map.
    public JsValue GetAt(int index, in PropertyKey key)
    {
        ref JsValue value = ref FindAt(index, key);
        return Unsafe.IsNullRef(ref value) ? Get(key) : value;
    }

    // The value of a data property if it is at that place of the map, else a null reference.
    public ref JsValue FindAt(int index, in PropertyKey key)
    {
        if (IsOrdinary && Map is { } map && (uint)index < (uint)map.SlotCount)
        {
            ref PropertyMap.Slot slot = ref map.At(index);
            if (ReferenceEquals(slot.Key.Reference, key.Reference) && (slot.Flags & PropertyFlags.Accessor) == 0)
                return ref slot.Value;
        }
        return ref Unsafe.NullRef<JsValue>();
    }

    public JsValue Get(in PropertyKey key, JsValue receiver)
    {
        int hops = 0;
        for (JsObject? o = this; o is not null; o = o.Next(ref hops))
        {
            if (o.IsProxy)
                return ((IProxy)o).Traps.Get(key, receiver);
            if (!o.TryGetOwnProperty(key, out PropertyDescriptor descriptor))
                continue;
            if (!descriptor.IsAccessor)
                return descriptor.Value;
            return descriptor.Getter is JsFunction getter ? getter.CallHeld(receiver, []) : JsValue.Undefined;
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
            // It refuses every assignment, whatever its binding holds.
            if (o is ModuleNamespace)
                return false;
            if (o.IsProxy)
                return ((IProxy)o).Traps.Set(key, value, receiver);
            if (!o.TryGetOwnProperty(key, out PropertyDescriptor descriptor))
                continue;
            if (descriptor.IsAccessor)
            {
                if (descriptor.Setter is not JsFunction setter)
                    return false;
                setter.CallHeld(receiver, [value]);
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
            if (o.IsProxy)
                return ((IProxy)o).Traps.Has(key);
            // An export has a name before it has a value.
            if (o is ModuleNamespace module ? module.Has(key) : o.TryGetOwnProperty(key, out _))
                return true;
        }
        return false;
    }

    public bool HasOwnProperty(in PropertyKey key) => TryGetOwnProperty(key, out _);

    public bool CreateDataProperty(in PropertyKey key, JsValue value) => DefineOwnProperty(key, PropertyDescriptor.Data(value));

    // Copies the properties of an object that has plain ones alone, as a spread does; false leaves it to the caller. No code
    // of the script runs meanwhile.
    public bool TryCopyFrom(JsObject source, HashSet<PropertyKey>? excluded)
    {
        if (source._layout is not { } layout || GetType() != typeof(JsObject) || !Extensible)
            return false;
        Heap.Step(layout.Count);
        JsValue[] values = source.Values;
        if (excluded is null && layout.Count > 0 && _layout is null or { Count: 0 } && _store is null or JsValue[])
        {
            if (Prototype is not null && ReferenceEquals(layout.Empty, Prototype.EmptyLayout))
            {
                Heap.Allocate(Heap.HeaderBytes + (long)values.Length * Heap.ValueBytes);
                _store = values.AsSpan().ToArray();
                _layout = layout;
                NoteChange();
                return true;
            }
        }
        for (int i = 0; i < layout.Count; i++)
        {
            PropertyKey key = layout.Keys[i];
            if (excluded?.Contains(key) != true)
                DefineOwnProperty(key, PropertyDescriptor.Data(values[i]));
        }
        return true;
    }

    // The same as assignments do it, for as long as no setter and no read-only property has a say; those set before that can
    // be set again.
    public bool TryAssignFrom(JsObject source)
    {
        // Symbols come after all strings, whichever was there first.
        if (source._layout is not { HasSymbols: false } layout || GetType() != typeof(JsObject))
            return false;
        Heap.Step(layout.Count);
        for (int i = 0; i < layout.Count; i++)
        {
            PropertyKey key = layout.Keys[i];
            KeySite site = default;
            if (!TrySetOwn(ref key, ref site, source.Values[i]))
                return false;
        }
        return true;
    }

    // Helpers for exotic objects.

    // Orders the ordinary keys with an exotic object's own index keys (ascending) and leading strings first.
    protected void OrderKeys(List<PropertyKey> keys, IEnumerable<uint> exoticIndices, string[]? leadingStrings)
    {
        if (_layout is { HasSymbols: false } plain && leadingStrings is null && ReferenceEquals(exoticIndices, NoIndices))
        {
            Heap.Step(plain.Count);
            Heap.Allocate(2L * plain.Count * IntPtr.Size);
            keys.AddRange(plain.Keys);
            return;
        }
        PropertyMap? map = Map;
        int count = _layout?.Count ?? map?.Count ?? 0;
        Heap.Step(_layout?.Count ?? map?.SlotCount ?? 0);
        Heap.Allocate(2L * count * IntPtr.Size);
        var all = new List<PropertyKey>(count);
        if (_layout is not null)
            all.AddRange(_layout.Keys);
        map?.CollectKeys(all);
        List<uint>? indices = null;
        foreach (uint index in exoticIndices)
        {
            Heap.Step();
            Heap.Allocate(IndexKeyBytes);
            (indices ??= []).Add(index);
        }
        if (map?.HasIndexKeys == true)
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

    // Whether a property could be defined so where one like that is (IsCompatiblePropertyDescriptor).
    public static bool IsCompatible(in PropertyDescriptor own, in PropertyDescriptor descriptor)
    {
        var slot = new PropertyMap.Slot { Flags = own.Flags, Value = own.Value };
        if (own.IsAccessor)
            (slot.Getter, slot.Setter) = (own.Getter, own.Setter);
        return Apply(ref slot, descriptor);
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

/// <summary>An error object, with the place in the source where it was made, for the report of an uncaught error.</summary>
internal sealed class JsError(JsObject prototype) : JsObject(prototype)
{
    public override string Class => "Error";

    public SourcePosition Position { get; set; }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Position.Source?.Kept);
    }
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
