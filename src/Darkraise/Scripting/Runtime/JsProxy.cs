namespace Darkraise.Scripting.Runtime;

/// <summary>
/// A Proxy object (ECMA-262 §10.5): one for a target that is called, one for any other, so that whoever asks for a function is
/// told the truth. Each object operation goes to a trap of the handler, or to the target.
/// </summary>
internal interface IProxy
{
    ProxyTraps Traps { get; }

    static JsObject Make(Realm realm, JsValue target, JsValue handler)
    {
        if (target.ObjectOrNull is not { } of || handler.ObjectOrNull is not { } by)
            throw JsException.Type("Cannot create proxy with a non-object as target or handler");
        var traps = new ProxyTraps(realm, of, by);
        return of is JsFunction function ? new JsFunctionProxy(function, traps) : new JsProxy(traps);
    }

    /// <summary>IsArray (§7.2.2), which looks through proxies.</summary>
    static bool IsArray(JsObject? value)
    {
        while (value is IProxy proxy)
        {
            Heap.Step();
            value = proxy.Traps.Target("IsArray");
        }
        return value is JsArray;
    }
}

internal sealed class JsProxy : JsObject, IProxy
{
    public JsProxy(ProxyTraps traps)
        : base(null)
    {
        Traps = traps;
        IsProxy = true;
    }

    public ProxyTraps Traps { get; }

    public override string Class => IProxy.IsArray(this) ? "Array" : "Object";

    public override bool MayHaveIndices => true;

    public override JsObject? PrototypeNow() => Traps.PrototypeOf();

    public override bool SetPrototype(JsObject? prototype) => Traps.SetPrototype(prototype);

    public override bool IsExtensibleNow() => Traps.IsExtensible();

    public override bool PreventExtensions() => Traps.PreventExtensions();

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor) =>
        Traps.TryGetOwnProperty(key, out descriptor);

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor) =>
        Traps.DefineOwnProperty(key, descriptor);

    public override bool Delete(in PropertyKey key) => Traps.Delete(key);

    public override void CollectOwnKeys(List<PropertyKey> keys) => Traps.CollectOwnKeys(keys);

    public override void Restrict(bool freeze) => ProxyTraps.Restrict(this, freeze);

    public override bool IsRestricted(bool frozen) => ProxyTraps.IsRestricted(this, frozen);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        Traps.Trace(tracer);
    }
}

internal sealed class JsFunctionProxy : JsFunction, IProxy
{
    public JsFunctionProxy(JsFunction target, ProxyTraps traps)
        : base(target.Realm, null)
    {
        Traps = traps;
        IsProxy = true;
        IsConstructor = target.IsConstructor;
    }

    public ProxyTraps Traps { get; }

    public override bool IsConstructor { get; }

    public override bool MayHaveIndices => true;

    public override JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments) => Traps.Call(thisValue, arguments);

    public override JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget) =>
        Traps.Construct(arguments, newTarget);

    public override JsObject? PrototypeNow() => Traps.PrototypeOf();

    public override bool SetPrototype(JsObject? prototype) => Traps.SetPrototype(prototype);

    public override bool IsExtensibleNow() => Traps.IsExtensible();

    public override bool PreventExtensions() => Traps.PreventExtensions();

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor) =>
        Traps.TryGetOwnProperty(key, out descriptor);

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor) =>
        Traps.DefineOwnProperty(key, descriptor);

    public override bool Delete(in PropertyKey key) => Traps.Delete(key);

    public override void CollectOwnKeys(List<PropertyKey> keys) => Traps.CollectOwnKeys(keys);

    public override void Restrict(bool freeze) => ProxyTraps.Restrict(this, freeze);

    public override bool IsRestricted(bool frozen) => ProxyTraps.IsRestricted(this, frozen);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        Traps.Trace(tracer);
    }
}
