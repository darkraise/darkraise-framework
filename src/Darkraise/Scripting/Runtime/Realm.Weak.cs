namespace Darkraise.Scripting.Runtime;

// WeakSet, WeakRef and FinalizationRegistry. A script cannot tell when memory is collected here: a WeakRef holds its
// target as any reference does, and a registry never calls back, which the language allows.
internal sealed partial class Realm
{
    private JsObject? _weakSetPrototype;
    private JsObject? _weakRefPrototype;
    private JsObject? _finalizationPrototype;
    private NativeFunction? _weakSetAdd;

    private void AddWeak()
    {
        _weakSetPrototype = new JsObject(ObjectPrototype);
        Constructor(
            "WeakSet",
            0,
            _weakSetPrototype,
            static (_, _, _) => throw JsException.Type("Constructor WeakSet requires 'new'"),
            static (realm, arguments, newTarget) =>
            {
                var created = new JsWeakSet(PrototypeFor(newTarget, realm._weakSetPrototype!));
                realm.FillCollection(created, Argument(arguments, 0), "add", realm._weakSetAdd!, pairs: false);
                return created.AsValue();
            }
        );
        _weakSetAdd = WeakMethod<JsWeakSet>(
            _weakSetPrototype,
            "WeakSet",
            "add",
            1,
            static (realm, set, self, arguments) =>
            {
                set.Add(realm, Argument(arguments, 0));
                return self;
            }
        );
        WeakMethod<JsWeakSet>(
            _weakSetPrototype,
            "WeakSet",
            "delete",
            1,
            static (_, set, _, arguments) => set.Delete(Argument(arguments, 0))
        );
        WeakMethod<JsWeakSet>(
            _weakSetPrototype,
            "WeakSet",
            "has",
            1,
            static (_, set, _, arguments) => set.Has(Argument(arguments, 0))
        );
        _weakSetPrototype.Add(SymbolToStringTag, "WeakSet", PropertyFlags.Configurable);

        _weakRefPrototype = new JsObject(ObjectPrototype);
        Constructor(
            "WeakRef",
            1,
            _weakRefPrototype,
            static (_, _, _) => throw JsException.Type("Constructor WeakRef requires 'new'"),
            static (realm, arguments, newTarget) =>
            {
                JsValue target = Argument(arguments, 0);
                if (!realm.CanBeHeldWeakly(target))
                    throw JsException.Type("WeakRef: invalid target");
                return new JsWeakRef(PrototypeFor(newTarget, realm._weakRefPrototype!), target).AsValue();
            }
        );
        WeakMethod<JsWeakRef>(_weakRefPrototype, "WeakRef", "deref", 0, static (_, reference, _, _) => reference.Target);
        _weakRefPrototype.Add(SymbolToStringTag, "WeakRef", PropertyFlags.Configurable);

        _finalizationPrototype = new JsObject(ObjectPrototype);
        Constructor(
            "FinalizationRegistry",
            1,
            _finalizationPrototype,
            static (_, _, _) => throw JsException.Type("Constructor FinalizationRegistry requires 'new'"),
            static (realm, arguments, newTarget) =>
                Argument(arguments, 0).ObjectOrNull is JsFunction
                    ? new JsFinalizationRegistry(PrototypeFor(newTarget, realm._finalizationPrototype!)).AsValue()
                    : throw JsException.Type("FinalizationRegistry: cleanup must be callable")
        );
        WeakMethod<JsFinalizationRegistry>(
            _finalizationPrototype,
            "FinalizationRegistry",
            "register",
            2,
            static (realm, registry, _, arguments) =>
            {
                JsValue target = Argument(arguments, 0);
                JsValue token = Argument(arguments, 2);
                if (!realm.CanBeHeldWeakly(target))
                    throw JsException.Type("FinalizationRegistry.prototype.register: invalid target");
                if (Operations.SameValue(target, Argument(arguments, 1)))
                    throw JsException.Type("FinalizationRegistry.prototype.register: target and holdings must not be same");
                if (!token.IsUndefined)
                    registry.Tokens.Set(realm, UnregisterToken(realm, token), JsValue.Undefined);
                return JsValue.Undefined;
            }
        );
        WeakMethod<JsFinalizationRegistry>(
            _finalizationPrototype,
            "FinalizationRegistry",
            "unregister",
            1,
            static (realm, registry, _, arguments) => registry.Tokens.Delete(UnregisterToken(realm, Argument(arguments, 0)))
        );
        _finalizationPrototype.Add(SymbolToStringTag, "FinalizationRegistry", PropertyFlags.Configurable);
    }

    // An object, or a symbol that Symbol.for did not make.
    public bool CanBeHeldWeakly(JsValue value) =>
        value.IsObject || (value.Tag == JsTag.Symbol && !IsRegistered((JsSymbol)value.Ref!));

    private static JsValue UnregisterToken(Realm realm, JsValue token) =>
        realm.CanBeHeldWeakly(token)
            ? token
            : throw JsException.Type($"Invalid unregisterToken ('{Operations.Describe(token)}')");

    private delegate JsValue WeakCall<in T>(Realm realm, T target, JsValue self, ReadOnlySpan<JsValue> arguments);

    private NativeFunction WeakMethod<T>(JsObject prototype, string kind, string name, int length, WeakCall<T> call)
        where T : JsObject =>
        Method(
            prototype,
            name,
            length,
            (realm, self, arguments) =>
                self.ObjectOrNull is T target ? call(realm, target, self, arguments) : throw Incompatible(kind, name, self)
        );

    private void TraceWeak(HeapTracer tracer)
    {
        tracer.Visit(_weakSetPrototype);
        tracer.Visit(_weakRefPrototype);
        tracer.Visit(_finalizationPrototype);
        tracer.Visit(_weakSetAdd);
    }
}

/// <summary>A WeakSet: a WeakMap's keys.</summary>
internal sealed class JsWeakSet(JsObject prototype) : JsObject(prototype)
{
    private readonly JsWeakMap _items = new(prototype);

    public bool Has(JsValue item) => _items.Has(item);

    public bool Delete(JsValue item) => _items.Delete(item);

    public void Add(Realm realm, JsValue item)
    {
        if (!realm.CanBeHeldWeakly(item))
            throw JsException.Type("Invalid value used in weak set");
        _items.Set(realm, item, JsValue.Undefined);
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(_items);
    }
}

/// <summary>A WeakRef, which keeps its target.</summary>
internal sealed class JsWeakRef(JsObject prototype, JsValue target) : JsObject(prototype)
{
    public JsValue Target { get; } = target;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Target);
    }
}

/// <summary>A FinalizationRegistry: only the tokens, for what unregister answers.</summary>
internal sealed class JsFinalizationRegistry(JsObject prototype) : JsObject(prototype)
{
    public JsWeakMap Tokens { get; } = new(prototype);

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Tokens);
    }
}
