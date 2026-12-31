namespace Darkraise.Scripting.Runtime;

/// <summary>
/// What a proxy does with each object operation: it calls the handler's trap, whose answer may not contradict what the target
/// can never change (ECMA-262 §10.5.1 to §10.5.13), or, without one, asks the target.
/// </summary>
internal sealed class ProxyTraps(Realm realm, JsObject target, JsObject handler)
{
    private JsObject? _target = target;
    private JsObject? _handler = handler;

    public void Revoke() => _target = _handler = null;

    public JsObject Target(string operation) => _target ?? throw Revoked(operation);

    public void Trace(HeapTracer tracer)
    {
        tracer.Visit(_target);
        tracer.Visit(_handler);
    }

    private static JsException Revoked(string operation) =>
        JsException.Type($"Cannot perform '{operation}' on a proxy that has been revoked");

    private static JsException Broken(string trap, string message) => JsException.Type($"'{trap}' on proxy: {message}");

    // The target and the trap for an operation. A proxy may stand for another or be on its own target's prototype chain, so each
    // step takes native stack.
    private JsFunction? Find(string name, out JsObject target)
    {
        target = Target(name);
        JsObject by = _handler!;
        Heap.Step();
        Interpreter.EnsureStack();
        JsValue trap = by.Get(name);
        if (trap.IsNullish)
            return null;
        return trap.ObjectOrNull as JsFunction
            ?? throw JsException.Type(
                $"{Operations.Describe(trap)} returned for property '{name}' of object '{Operations.Describe(by.AsValue())}' is not a function"
            );
    }

    private JsValue Ask(JsFunction trap, params ReadOnlySpan<JsValue> arguments) =>
        trap.CallHeld(_handler?.AsValue() ?? JsValue.Null, arguments);

    private bool Allows(JsFunction trap, params ReadOnlySpan<JsValue> arguments) => Operations.ToBoolean(Ask(trap, arguments));

    public JsObject? PrototypeOf()
    {
        if (Find("getPrototypeOf", out JsObject target) is not { } trap)
            return target.PrototypeNow();
        JsValue answer = Ask(trap, target.AsValue());
        if (!answer.IsObject && !answer.IsNull)
            throw Broken("getPrototypeOf", "trap returned neither object nor null");
        if (!target.IsExtensibleNow() && !ReferenceEquals(answer.ObjectOrNull, target.PrototypeNow()))
            throw Broken("getPrototypeOf", "proxy target is non-extensible but the trap did not return its actual prototype");
        return answer.ObjectOrNull;
    }

    public bool SetPrototype(JsObject? prototype)
    {
        if (Find("setPrototypeOf", out JsObject target) is not { } trap)
            return target.SetPrototype(prototype);
        if (!Allows(trap, target.AsValue(), prototype?.AsValue() ?? JsValue.Null))
            return false;
        if (!target.IsExtensibleNow() && !ReferenceEquals(prototype, target.PrototypeNow()))
            throw Broken("setPrototypeOf", "trap returned truish for setting a new prototype on the non-extensible proxy target");
        return true;
    }

    public bool IsExtensible()
    {
        if (Find("isExtensible", out JsObject target) is not { } trap)
            return target.IsExtensibleNow();
        bool answer = Allows(trap, target.AsValue());
        if (answer != target.IsExtensibleNow())
            throw Broken(
                "isExtensible",
                $"trap result does not reflect extensibility of proxy target (which is '{(answer ? "false" : "true")}')"
            );
        return answer;
    }

    public bool PreventExtensions()
    {
        if (Find("preventExtensions", out JsObject target) is not { } trap)
            return target.PreventExtensions();
        if (!Allows(trap, target.AsValue()))
            return false;
        if (target.IsExtensibleNow())
            throw Broken("preventExtensions", "trap returned truish but the proxy target is extensible");
        return true;
    }

    public bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        const string Trap = "getOwnPropertyDescriptor";
        if (Find(Trap, out JsObject target) is not { } trap)
            return target.TryGetOwnProperty(key, out descriptor);
        JsValue answer = Ask(trap, target.AsValue(), key.ToValue());
        bool exists = target.TryGetOwnProperty(key, out PropertyDescriptor own);
        string name = Operations.KeyText(key);
        descriptor = default;
        if (answer.IsUndefined)
        {
            if (exists && !own.Configurable)
                throw Broken(
                    Trap,
                    $"trap returned undefined for property '{name}' which is non-configurable in the proxy target"
                );
            if (exists && !target.IsExtensibleNow())
                throw Broken(
                    Trap,
                    $"trap returned undefined for property '{name}' which exists in the non-extensible proxy target"
                );
            return false;
        }
        if (!answer.IsObject)
            throw Broken(Trap, $"trap returned neither object nor undefined for property '{name}'");
        bool isExtensible = target.IsExtensibleNow();
        descriptor = Realm.DescriptorFrom(answer);
        if ((descriptor.Fields & (DescriptorFields.Get | DescriptorFields.Set)) == 0)
            descriptor.Fields |= DescriptorFields.Value | DescriptorFields.Writable;
        else
            descriptor.Fields |= DescriptorFields.Get | DescriptorFields.Set;
        descriptor.Fields |= DescriptorFields.Enumerable | DescriptorFields.Configurable;
        if (exists ? !JsObject.IsCompatible(own, descriptor) : !isExtensible)
            throw Broken(
                Trap,
                $"trap returned descriptor for property '{name}' that is incompatible with the existing property in the proxy target"
            );
        bool isFixed = exists && !own.Configurable;
        if (!descriptor.Configurable && (!isFixed || !descriptor.IsAccessor && !descriptor.Writable && own.Writable))
            throw Broken(
                Trap,
                $"trap reported non-configurability for property '{name}' which is either non-existent or configurable in the proxy target"
            );
        return true;
    }

    public bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor)
    {
        const string Trap = "defineProperty";
        if (Find(Trap, out JsObject target) is not { } trap)
            return target.DefineOwnProperty(key, descriptor);
        if (!Allows(trap, target.AsValue(), key.ToValue(), PartialDescriptor(descriptor)))
            return false;
        bool exists = target.TryGetOwnProperty(key, out PropertyDescriptor own);
        bool fixes = (descriptor.Fields & DescriptorFields.Configurable) != 0 && !descriptor.Configurable;
        string name = Operations.KeyText(key);
        if (!exists)
        {
            if (!target.IsExtensibleNow())
                throw Broken(Trap, $"trap returned truish for adding property '{name}'  to the non-extensible proxy target");
            if (fixes)
                throw Broken(
                    Trap,
                    $"trap returned truish for defining non-configurable property '{name}' which is either non-existent or configurable in the proxy target"
                );
            return true;
        }
        if (!JsObject.IsCompatible(own, descriptor))
            throw Broken(
                Trap,
                $"trap returned truish for adding property '{name}'  that is incompatible with the existing property in the proxy target"
            );
        if (fixes && own.Configurable)
            throw Broken(
                Trap,
                $"trap returned truish for defining non-configurable property '{name}' which is either non-existent or configurable in the proxy target"
            );
        if (
            !own.IsAccessor
            && !own.Configurable
            && own.Writable
            && (descriptor.Fields & DescriptorFields.Writable) != 0
            && !descriptor.Writable
        )
            throw Broken(
                Trap,
                $"trap returned truish for defining non-configurable property '{name}' which cannot be non-writable, unless there exists a corresponding non-configurable, non-writable own property of the target object."
            );
        return true;
    }

    public bool Has(in PropertyKey key)
    {
        if (Find("has", out JsObject target) is not { } trap)
            return target.HasProperty(key);
        if (Allows(trap, target.AsValue(), key.ToValue()))
            return true;
        if (target.TryGetOwnProperty(key, out PropertyDescriptor own))
        {
            if (!own.Configurable)
                throw Broken(
                    "has",
                    $"trap returned falsish for property '{Operations.KeyText(key)}' which exists in the proxy target as non-configurable"
                );
            if (!target.IsExtensibleNow())
                throw Broken(
                    "has",
                    $"trap returned falsish for property '{Operations.KeyText(key)}' but the proxy target is not extensible"
                );
        }
        return false;
    }

    public JsValue Get(in PropertyKey key, JsValue receiver)
    {
        if (Find("get", out JsObject target) is not { } trap)
            return target.Get(key, receiver);
        JsValue answer = Ask(trap, target.AsValue(), key.ToValue(), receiver);
        if (!target.TryGetOwnProperty(key, out PropertyDescriptor own) || own.Configurable)
            return answer;
        if (!own.IsAccessor && !own.Writable && !Operations.SameValue(answer, own.Value))
            throw Broken(
                "get",
                $"property '{Operations.KeyText(key)}' is a read-only and non-configurable data property on the proxy target but the proxy did not return its actual value (expected '{Operations.Describe(own.Value)}' but got '{Operations.Describe(answer)}')"
            );
        if (own.IsAccessor && own.Getter is null && !answer.IsUndefined)
            throw Broken(
                "get",
                $"property '{Operations.KeyText(key)}' is a non-configurable accessor property on the proxy target and does not have a getter function, but the trap did not return 'undefined' (got '{Operations.Describe(answer)}')"
            );
        return answer;
    }

    public bool Set(in PropertyKey key, JsValue value, JsValue receiver)
    {
        if (Find("set", out JsObject target) is not { } trap)
            return target.Set(key, value, receiver);
        if (!Allows(trap, target.AsValue(), key.ToValue(), value, receiver))
            return false;
        if (!target.TryGetOwnProperty(key, out PropertyDescriptor own) || own.Configurable)
            return true;
        if (!own.IsAccessor && !own.Writable && !Operations.SameValue(value, own.Value))
            throw Broken(
                "set",
                $"trap returned truish for property '{Operations.KeyText(key)}' which exists in the proxy target as a non-configurable and non-writable data property with a different value"
            );
        if (own.IsAccessor && own.Setter is null)
            throw Broken(
                "set",
                $"trap returned truish for property '{Operations.KeyText(key)}' which exists in the proxy target as a non-configurable and non-writable accessor property without a setter"
            );
        return true;
    }

    public bool Delete(in PropertyKey key)
    {
        if (Find("deleteProperty", out JsObject target) is not { } trap)
            return target.Delete(key);
        if (!Allows(trap, target.AsValue(), key.ToValue()))
            return false;
        if (target.TryGetOwnProperty(key, out PropertyDescriptor own))
        {
            if (!own.Configurable)
                throw Broken(
                    "deleteProperty",
                    $"trap returned truish for property '{Operations.KeyText(key)}' which is non-configurable in the proxy target"
                );
            if (!target.IsExtensibleNow())
                throw Broken(
                    "deleteProperty",
                    $"trap returned truish for property '{Operations.KeyText(key)}' but the proxy target is non-extensible"
                );
        }
        return true;
    }

    public void CollectOwnKeys(List<PropertyKey> keys)
    {
        const string Trap = "ownKeys";
        if (Find(Trap, out JsObject target) is not { } trap)
        {
            target.CollectOwnKeys(keys);
            return;
        }
        JsValue answer = Ask(trap, target.AsValue());
        if (answer.ObjectOrNull is not { } list)
            throw JsException.Type("CreateListFromArrayLike called on non-object");
        long length = Operations.LengthOf(realm, list);
        var seen = new HashSet<PropertyKey>();
        for (long i = 0; i < length; i++)
        {
            Heap.Step();
            Heap.Allocate(4 * Heap.ValueBytes);
            JsValue item = list.Get(NumberFormatter.ToString((double)i));
            if (!item.IsString && item.Tag != JsTag.Symbol)
                throw JsException.Type($"{Operations.Describe(item)} is not a valid property name");
            PropertyKey key = Operations.ToPropertyKey(realm, item);
            if (!seen.Add(key))
                throw Broken(Trap, "trap returned duplicate entries");
            keys.Add(key);
        }
        CheckKeys(target, seen);
    }

    // What is not configurable must be named, and all there is and nothing else when the target takes no more properties.
    private static void CheckKeys(JsObject target, HashSet<PropertyKey> named)
    {
        bool isExtensible = target.IsExtensibleNow();
        var own = new List<PropertyKey>();
        target.CollectOwnKeys(own);
        int found = 0;
        foreach (PropertyKey key in own)
        {
            Heap.Step();
            bool isNamed = named.Contains(key);
            found += isNamed ? 1 : 0;
            bool mustBeNamed =
                !isExtensible || target.TryGetOwnProperty(key, out PropertyDescriptor property) && !property.Configurable;
            if (mustBeNamed && !isNamed)
                throw Broken("ownKeys", $"trap result did not include '{Operations.KeyText(key)}'");
        }
        if (!isExtensible && found != named.Count)
            throw Broken("ownKeys", "trap returned extra keys but proxy target is non-extensible");
    }

    public JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments)
    {
        JsFunction? trap = Find("apply", out JsObject target);
        return trap is null
            ? ((JsFunction)target).Call(thisValue, arguments)
            : Ask(trap, target.AsValue(), thisValue, ListOf(arguments));
    }

    public JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget)
    {
        if (Find("construct", out JsObject target) is not { } trap)
            return ((JsFunction)target).Construct(arguments, newTarget);
        JsValue made = Ask(trap, target.AsValue(), ListOf(arguments), newTarget.AsValue());
        return made.IsObject ? made : throw JsException.Type("proxy [[Construct]] must return an object");
    }

    private JsValue ListOf(ReadOnlySpan<JsValue> values)
    {
        Heap.Allocate((long)values.Length * Heap.ValueBytes);
        return new JsArray(realm.ArrayPrototype, values.ToArray()).AsValue();
    }

    // FromPropertyDescriptor of one that may lack fields.
    private JsValue PartialDescriptor(in PropertyDescriptor from)
    {
        var result = new JsObject(realm.ObjectPrototype);
        if ((from.Fields & DescriptorFields.Value) != 0)
            result.Add("value", from.Value);
        if ((from.Fields & DescriptorFields.Writable) != 0)
            result.Add("writable", from.Writable);
        if ((from.Fields & DescriptorFields.Get) != 0)
            result.Add("get", from.Getter?.AsValue() ?? JsValue.Undefined);
        if ((from.Fields & DescriptorFields.Set) != 0)
            result.Add("set", from.Setter?.AsValue() ?? JsValue.Undefined);
        if ((from.Fields & DescriptorFields.Enumerable) != 0)
            result.Add("enumerable", from.Enumerable);
        if ((from.Fields & DescriptorFields.Configurable) != 0)
            result.Add("configurable", from.Configurable);
        return result.AsValue();
    }

    // SetIntegrityLevel (§7.3.14) by the object's operations.
    public static void Restrict(JsObject proxy, bool freeze)
    {
        if (!proxy.PreventExtensions())
            throw Broken("preventExtensions", "trap returned falsish");
        var keys = new List<PropertyKey>();
        proxy.CollectOwnKeys(keys);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            var descriptor = new PropertyDescriptor { Fields = DescriptorFields.Configurable };
            if (freeze)
            {
                if (!proxy.TryGetOwnProperty(key, out PropertyDescriptor own))
                    continue;
                if (!own.IsAccessor)
                    descriptor.Fields |= DescriptorFields.Writable;
            }
            if (!proxy.DefineOwnProperty(key, descriptor))
                throw Broken("defineProperty", $"trap returned falsish for property '{Operations.KeyText(key)}'");
        }
    }

    public static bool IsRestricted(JsObject proxy, bool frozen)
    {
        if (proxy.IsExtensibleNow())
            return false;
        var keys = new List<PropertyKey>();
        proxy.CollectOwnKeys(keys);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            if (
                proxy.TryGetOwnProperty(key, out PropertyDescriptor own)
                && (own.Configurable || frozen && !own.IsAccessor && own.Writable)
            )
                return false;
        }
        return true;
    }
}
