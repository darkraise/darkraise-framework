namespace Darkraise.Scripting.Runtime;

// Object and its prototype.
internal sealed partial class Realm
{
    // %Object%: called for a class that extends it, it makes an object of that class.
    private NativeFunction? _objectConstructor;

    private void AddObject()
    {
        _objectConstructor = Constructor(
            "Object",
            1,
            ObjectPrototype,
            static (realm, _, arguments) => ObjectFrom(realm, Argument(arguments, 0)),
            static (realm, arguments, newTarget) =>
                ReferenceEquals(newTarget, realm._objectConstructor)
                    ? ObjectFrom(realm, Argument(arguments, 0))
                    : new JsObject(PrototypeFor(newTarget, realm.ObjectPrototype)).AsValue()
        );
        AddObjectPrototype();

        ObjectMethod("assign", 2, Assign);
        ObjectMethod("create", 2, Create);
        ObjectMethod("defineProperties", 2, DefineProperties);
        ObjectMethod("defineProperty", 3, DefineProperty);
        ObjectMethod("entries", 1, static (realm, arguments) => OwnProperties(realm, arguments, IterationKind.Entries));
        ObjectMethod("freeze", 1, static (_, arguments) => Restrict(arguments, freeze: true));
        ObjectMethod("fromEntries", 1, FromEntries);
        ObjectMethod("getOwnPropertyDescriptor", 2, GetOwnPropertyDescriptor);
        ObjectMethod("getOwnPropertyDescriptors", 1, GetOwnPropertyDescriptors);
        ObjectMethod("getOwnPropertyNames", 1, static (realm, arguments) => OwnKeys(realm, arguments, symbols: false));
        ObjectMethod("getOwnPropertySymbols", 1, static (realm, arguments) => OwnKeys(realm, arguments, symbols: true));
        ObjectMethod("getPrototypeOf", 1, static (realm, arguments) => PrototypeOf(realm, Argument(arguments, 0)));
        ObjectMethod("groupBy", 2, GroupBy);
        ObjectMethod(
            "hasOwn",
            2,
            static (realm, arguments) =>
            {
                JsObject obj = Operations.ToObject(realm, Argument(arguments, 0));
                return obj.HasOwnProperty(Operations.ToPropertyKey(realm, Argument(arguments, 1)));
            }
        );
        ObjectMethod("is", 2, static (_, arguments) => Operations.SameValue(Argument(arguments, 0), Argument(arguments, 1)));
        ObjectMethod("isExtensible", 1, static (_, arguments) => Argument(arguments, 0).ObjectOrNull?.IsExtensibleNow() == true);
        ObjectMethod("isFrozen", 1, static (_, arguments) => IsRestricted(arguments, frozen: true));
        ObjectMethod("isSealed", 1, static (_, arguments) => IsRestricted(arguments, frozen: false));
        ObjectMethod("keys", 1, static (realm, arguments) => OwnProperties(realm, arguments, IterationKind.Keys));
        ObjectMethod(
            "preventExtensions",
            1,
            static (_, arguments) =>
            {
                if (Argument(arguments, 0).ObjectOrNull is { } obj && !obj.PreventExtensions())
                    throw JsException.Type("'preventExtensions' on proxy: trap returned falsish");
                return Argument(arguments, 0);
            }
        );
        ObjectMethod("seal", 1, static (_, arguments) => Restrict(arguments, freeze: false));
        ObjectMethod("setPrototypeOf", 2, SetPrototypeOf);
        ObjectMethod("values", 1, static (realm, arguments) => OwnProperties(realm, arguments, IterationKind.Values));
    }

    private delegate JsValue StaticCall(Realm realm, ReadOnlySpan<JsValue> arguments);

    private void ObjectMethod(string name, int length, StaticCall call) =>
        Method(_objectConstructor!, name, length, (realm, _, arguments) => call(realm, arguments));

    private void AddObjectPrototype()
    {
        Method(
            ObjectPrototype,
            "hasOwnProperty",
            1,
            static (realm, self, arguments) =>
            {
                PropertyKey key = Operations.ToPropertyKey(realm, Argument(arguments, 0));
                return Operations.ToObject(realm, self).HasOwnProperty(key);
            }
        );
        Method(
            ObjectPrototype,
            "isPrototypeOf",
            1,
            static (realm, self, arguments) =>
            {
                if (Argument(arguments, 0).ObjectOrNull is not { } obj)
                    return false;
                JsObject prototype = Operations.ToObject(realm, self);
                int hops = 0;
                for (JsObject? p = obj.PrototypeNow(); p is not null; p = p.Next(ref hops))
                {
                    if (ReferenceEquals(p, prototype))
                        return true;
                }
                return false;
            }
        );
        Method(
            ObjectPrototype,
            "propertyIsEnumerable",
            1,
            static (realm, self, arguments) =>
            {
                PropertyKey key = Operations.ToPropertyKey(realm, Argument(arguments, 0));
                return Operations.ToObject(realm, self).TryGetOwnProperty(key, out PropertyDescriptor own) && own.Enumerable;
            }
        );
        Method(
            ObjectPrototype,
            "toLocaleString",
            0,
            static (realm, self, _) =>
                self.IsNullish
                    ? throw JsException.Type("Object.prototype.toLocaleString called on null or undefined")
                    : Invoke(realm, self, "toString")
        );
        Method(ObjectPrototype, "toString", 0, static (realm, self, _) => ObjectToString(realm, self));
        Method(ObjectPrototype, "valueOf", 0, static (realm, self, _) => Operations.ToObject(realm, self).AsValue());
        Accessor(
            ObjectPrototype,
            "__proto__",
            "__proto__",
            static (realm, self, _) => PrototypeOf(realm, self),
            static (_, self, arguments) =>
            {
                if (self.IsNullish)
                    throw JsException.Type("Object.prototype.__proto__ called on null or undefined");
                JsValue prototype = Argument(arguments, 0);
                if (self.ObjectOrNull is { } obj && (prototype.IsObject || prototype.IsNull))
                    SetPrototype(obj, prototype.ObjectOrNull);
                return JsValue.Undefined;
            }
        );
        Method(
            ObjectPrototype,
            "__defineGetter__",
            2,
            static (realm, self, arguments) => DefineAccessor(realm, self, arguments, true)
        );
        Method(
            ObjectPrototype,
            "__defineSetter__",
            2,
            static (realm, self, arguments) => DefineAccessor(realm, self, arguments, false)
        );
        Method(
            ObjectPrototype,
            "__lookupGetter__",
            1,
            static (realm, self, arguments) => LookupAccessor(realm, self, arguments, true)
        );
        Method(
            ObjectPrototype,
            "__lookupSetter__",
            1,
            static (realm, self, arguments) => LookupAccessor(realm, self, arguments, false)
        );
    }

    private static JsValue DefineAccessor(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments, bool getter)
    {
        JsObject obj = Operations.ToObject(realm, self);
        if (Argument(arguments, 1).ObjectOrNull is not JsFunction accessor)
            throw JsException.Type($"Object.prototype.__define{(getter ? "G" : "S")}etter__: Expecting function");
        const PropertyFlags Flags = PropertyFlags.Enumerable | PropertyFlags.Configurable;
        Define(
            obj,
            Operations.ToPropertyKey(realm, Argument(arguments, 0)),
            getter ? PropertyDescriptor.GetterOnly(accessor, Flags) : PropertyDescriptor.SetterOnly(accessor, Flags)
        );
        return JsValue.Undefined;
    }

    // The getter or setter the name is found with, on the object or its prototypes.
    private static JsValue LookupAccessor(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments, bool getter)
    {
        JsObject? obj = Operations.ToObject(realm, self);
        PropertyKey key = Operations.ToPropertyKey(realm, Argument(arguments, 0));
        int hops = 0;
        for (; obj is not null; obj = obj.Next(ref hops))
        {
            if (obj.TryGetOwnProperty(key, out PropertyDescriptor own))
                return (getter ? own.Getter : own.Setter)?.AsValue() ?? JsValue.Undefined;
        }
        return JsValue.Undefined;
    }

    private static JsValue ObjectFrom(Realm realm, JsValue value) =>
        value.IsNullish ? new JsObject(realm.ObjectPrototype).AsValue() : Operations.ToObject(realm, value).AsValue();

    private static JsValue ObjectToString(Realm realm, JsValue self)
    {
        if (self.IsUndefined)
            return "[object Undefined]";
        if (self.IsNull)
            return "[object Null]";
        JsObject obj = Operations.ToObject(realm, self);
        // Of a proxy, IsArray asks its target, and refuses a revoked one.
        string kind = obj.IsProxy && IProxy.IsArray(obj) ? "Array" : obj.Class;
        JsValue tag = obj.Get(realm.SymbolToStringTag, self);
        return Operations.Concat(Operations.Concat("[object ", tag.IsString ? tag : kind), "]");
    }

    private static JsValue Invoke(Realm realm, JsValue target, string method) =>
        Operations.GetValue(realm, target, method).ObjectOrNull is JsFunction function
            ? function.Call(target, [])
            : throw JsException.Type($"{Operations.Describe(target)}.{method} is not a function");

    // The function a built-in was given to call.
    private static JsFunction Callback(ReadOnlySpan<JsValue> arguments, int index = 0)
    {
        JsValue value = Argument(arguments, index);
        return value.ObjectOrNull as JsFunction ?? throw JsException.Type($"{Operations.DescribeTyped(value)} is not a function");
    }

    // Prototypes.

    private static JsValue PrototypeOf(Realm realm, JsValue value) =>
        Operations.ToObject(realm, value).PrototypeNow() is { } prototype ? prototype.AsValue() : JsValue.Null;

    private static JsObject? PrototypeArgument(JsValue value) =>
        value.IsObject || value.IsNull
            ? value.ObjectOrNull
            : throw JsException.Type($"Object prototype may only be an Object or null: {Operations.Describe(value)}");

    private static void SetPrototype(JsObject obj, JsObject? prototype)
    {
        if (obj.SetPrototype(prototype))
            return;
        throw JsException.Type(
            obj.IsProxy ? "'setPrototypeOf' on proxy: trap returned falsish for property 'undefined'"
            : obj.HasFixedPrototype ? "Immutable prototype object 'Object.prototype' cannot have their prototype set"
            : obj.Extensible ? "Cyclic __proto__ value"
            : $"{Operations.Describe(obj.AsValue())} is not extensible"
        );
    }

    private static JsValue SetPrototypeOf(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        JsValue target = Argument(arguments, 0);
        if (target.IsNullish)
            throw JsException.Type("Object.setPrototypeOf called on null or undefined");
        JsObject? prototype = PrototypeArgument(Argument(arguments, 1));
        if (target.ObjectOrNull is { } obj)
            SetPrototype(obj, prototype);
        return target;
    }

    private static JsValue Create(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        var obj = new JsObject(PrototypeArgument(Argument(arguments, 0)));
        if (!Argument(arguments, 1).IsUndefined)
            DefineAll(realm, obj, arguments[1]);
        return obj.AsValue();
    }

    // Integrity levels.

    private static JsValue Restrict(ReadOnlySpan<JsValue> arguments, bool freeze)
    {
        JsValue value = Argument(arguments, 0);
        value.ObjectOrNull?.Restrict(freeze);
        return value;
    }

    private static JsValue IsRestricted(ReadOnlySpan<JsValue> arguments, bool frozen) =>
        Argument(arguments, 0).ObjectOrNull?.IsRestricted(frozen) != false;

    // Property definitions.

    private static void Define(JsObject obj, in PropertyKey key, in PropertyDescriptor descriptor)
    {
        if (obj.DefineOwnProperty(key, descriptor))
            return;
        string name = Operations.KeyText(key);
        throw JsException.Type(
            obj.IsProxy ? $"'defineProperty' on proxy: trap returned falsish for property '{name}'"
            : obj.HasOwnProperty(key) ? $"Cannot redefine property: {name}"
            : $"Cannot define property {name}, object is not extensible"
        );
    }

    private static JsValue DefineProperty(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        if (Argument(arguments, 0).ObjectOrNull is not { } obj)
            throw JsException.Type("Object.defineProperty called on non-object");
        PropertyKey key = Operations.ToPropertyKey(realm, Argument(arguments, 1));
        Define(obj, key, DescriptorFrom(Argument(arguments, 2)));
        return obj.AsValue();
    }

    private static JsValue DefineProperties(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        if (Argument(arguments, 0).ObjectOrNull is not { } obj)
            throw JsException.Type("Object.defineProperties called on non-object");
        DefineAll(realm, obj, Argument(arguments, 1));
        return obj.AsValue();
    }

    // Reads every descriptor before it defines the first property.
    private static void DefineAll(Realm realm, JsObject obj, JsValue properties)
    {
        JsObject source = Operations.ToObject(realm, properties);
        var descriptors = new List<(PropertyKey Key, PropertyDescriptor Descriptor)>();
        foreach (PropertyKey key in EnumerableKeys(source, symbols: true))
        {
            Heap.Allocate(4 * Heap.ValueBytes);
            descriptors.Add((key, DescriptorFrom(source.Get(key))));
        }
        foreach ((PropertyKey key, PropertyDescriptor descriptor) in descriptors)
            Define(obj, key, descriptor);
    }

    // ToPropertyDescriptor.
    internal static PropertyDescriptor DescriptorFrom(JsValue value)
    {
        if (value.ObjectOrNull is not { } source)
            throw JsException.Type($"Property description must be an object: {Operations.Describe(value)}");
        var descriptor = new PropertyDescriptor();
        ReadAttribute(source, "enumerable", DescriptorFields.Enumerable, PropertyFlags.Enumerable, ref descriptor);
        ReadAttribute(source, "configurable", DescriptorFields.Configurable, PropertyFlags.Configurable, ref descriptor);
        if (TryRead(source, "value", out JsValue own))
        {
            descriptor.Value = own;
            descriptor.Fields |= DescriptorFields.Value;
        }
        ReadAttribute(source, "writable", DescriptorFields.Writable, PropertyFlags.Writable, ref descriptor);
        if (TryRead(source, "get", out JsValue getter))
        {
            descriptor.Getter = AccessorFrom(getter, "Getter");
            descriptor.Fields |= DescriptorFields.Get;
        }
        if (TryRead(source, "set", out JsValue setter))
        {
            descriptor.Setter = AccessorFrom(setter, "Setter");
            descriptor.Fields |= DescriptorFields.Set;
        }
        if ((descriptor.Fields & (DescriptorFields.Get | DescriptorFields.Set)) == 0)
            return descriptor;
        if ((descriptor.Fields & (DescriptorFields.Value | DescriptorFields.Writable)) != 0)
        {
            throw JsException.Type(
                "Invalid property descriptor. Cannot both specify accessors and a value or writable attribute"
            );
        }
        descriptor.Flags |= PropertyFlags.Accessor;
        return descriptor;
    }

    private static bool TryRead(JsObject source, string name, out JsValue value)
    {
        bool found = source.HasProperty(name);
        value = found ? source.Get(name) : default;
        return found;
    }

    private static void ReadAttribute(
        JsObject source,
        string name,
        DescriptorFields field,
        PropertyFlags flag,
        ref PropertyDescriptor descriptor
    )
    {
        if (!TryRead(source, name, out JsValue value))
            return;
        descriptor.Fields |= field;
        if (Operations.ToBoolean(value))
            descriptor.Flags |= flag;
    }

    private static JsFunction? AccessorFrom(JsValue value, string kind) =>
        value.IsUndefined ? null
        : value.ObjectOrNull is JsFunction function ? function
        : throw JsException.Type($"{kind} must be a function: {Operations.Describe(value)}");

    private static JsValue GetOwnPropertyDescriptor(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        JsObject obj = Operations.ToObject(realm, Argument(arguments, 0));
        PropertyKey key = Operations.ToPropertyKey(realm, Argument(arguments, 1));
        return obj.TryGetOwnProperty(key, out PropertyDescriptor own) ? DescriptorObject(realm, own) : JsValue.Undefined;
    }

    private static JsValue GetOwnPropertyDescriptors(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        JsObject obj = Operations.ToObject(realm, Argument(arguments, 0));
        var result = new JsObject(realm.ObjectPrototype);
        var keys = new List<PropertyKey>();
        obj.CollectOwnKeys(keys);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            if (obj.TryGetOwnProperty(key, out PropertyDescriptor own))
                result.CreateDataProperty(key, DescriptorObject(realm, own));
        }
        return result.AsValue();
    }

    // FromPropertyDescriptor.
    private static JsValue DescriptorObject(Realm realm, in PropertyDescriptor own)
    {
        var result = new JsObject(realm.ObjectPrototype);
        if (own.IsAccessor)
        {
            result.Add("get", own.Getter?.AsValue() ?? JsValue.Undefined);
            result.Add("set", own.Setter?.AsValue() ?? JsValue.Undefined);
        }
        else
        {
            result.Add("value", own.Value);
            result.Add("writable", own.Writable);
        }
        result.Add("enumerable", own.Enumerable);
        result.Add("configurable", own.Configurable);
        return result.AsValue();
    }

    // Own keys, values and entries.

    // The own keys that are still there and enumerable when the caller gets to them.
    private static IEnumerable<PropertyKey> EnumerableKeys(JsObject obj, bool symbols)
    {
        var keys = new List<PropertyKey>();
        obj.CollectOwnKeys(keys);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            if ((symbols || !key.IsSymbol) && obj.TryGetOwnProperty(key, out PropertyDescriptor own) && own.Enumerable)
                yield return key;
        }
    }

    private static JsValue OwnProperties(Realm realm, ReadOnlySpan<JsValue> arguments, IterationKind kind)
    {
        JsObject obj = Operations.ToObject(realm, Argument(arguments, 0));
        var result = new JsArray(realm.ArrayPrototype);
        foreach (PropertyKey key in EnumerableKeys(obj, symbols: false))
        {
            JsValue value = kind == IterationKind.Keys ? key.Name : obj.Get(key);
            if (kind == IterationKind.Entries)
                value = new JsArray(realm.ArrayPrototype, [key.Name, value]).AsValue();
            result.Append(value);
        }
        return result.AsValue();
    }

    private static JsValue OwnKeys(Realm realm, ReadOnlySpan<JsValue> arguments, bool symbols)
    {
        var keys = new List<PropertyKey>();
        Operations.ToObject(realm, Argument(arguments, 0)).CollectOwnKeys(keys);
        var result = new JsArray(realm.ArrayPrototype);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            if (key.IsSymbol == symbols)
                result.Append(key.ToValue());
        }
        return result.AsValue();
    }

    private static JsValue Assign(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        JsValue target = Operations.ToObject(realm, Argument(arguments, 0)).AsValue();
        for (int i = 1; i < arguments.Length; i++)
        {
            if (arguments[i].IsNullish)
                continue;
            JsObject source = Operations.ToObject(realm, arguments[i]);
            if (target.AsObject.TryAssignFrom(source))
                continue;
            foreach (PropertyKey key in EnumerableKeys(source, symbols: true))
                Operations.SetValue(realm, target, key, source.Get(key), strict: true);
        }
        return target;
    }

    private static JsValue FromEntries(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        var result = new JsObject(realm.ObjectPrototype);
        IteratorRecord
            .From(realm, Argument(arguments, 0), default, IterableUse.Argument)
            .ForEach(entry =>
            {
                if (entry.ObjectOrNull is not { } pair)
                    throw JsException.Type($"Iterator value {Operations.Describe(entry)} is not an entry object");
                JsValue key = pair.Get("0");
                JsValue value = pair.Get("1");
                result.CreateDataProperty(Operations.ToPropertyKey(realm, key), value);
            });
        return result.AsValue();
    }

    private static JsValue GroupBy(Realm realm, ReadOnlySpan<JsValue> arguments)
    {
        JsValue items = Argument(arguments, 0);
        if (items.IsNullish)
            throw JsException.Type($"{items} is not iterable");
        JsFunction callback = Callback(arguments, 1);
        var groups = new JsObject(null);
        long index = 0;
        IteratorRecord
            .From(realm, items, default, IterableUse.Argument)
            .ForEach(item =>
            {
                PropertyKey key = Operations.ToPropertyKey(realm, callback.Call(JsValue.Undefined, [item, index++]));
                if (groups.TryGetOwnProperty(key, out PropertyDescriptor group))
                    ((JsArray)group.Value.AsObject).Append(item);
                else
                    groups.Add(key, new JsArray(realm.ArrayPrototype, [item]).AsValue());
            });
        return groups.AsValue();
    }
}
