namespace Darkraise.Scripting.Runtime;

internal sealed partial class Realm
{
    private void AddProxy()
    {
        var proxy = new NativeFunction(
            this,
            "Proxy",
            2,
            static (_, _, _) => throw JsException.Type("Constructor Proxy requires 'new'"),
            static (realm, arguments, _) => IProxy.Make(realm, Argument(arguments, 0), Argument(arguments, 1)).AsValue()
        );
        GlobalObject.Add("Proxy", proxy.AsValue(), PropertyFlags.Hidden);
        Method(
            proxy,
            "revocable",
            2,
            static (realm, _, arguments) =>
            {
                JsObject made = IProxy.Make(realm, Argument(arguments, 0), Argument(arguments, 1));
                var result = new JsObject(realm.ObjectPrototype);
                result.Add("proxy", made.AsValue());
                result.Add("revoke", new Revoker(realm, made).AsValue());
                return result.AsValue();
            }
        );
    }

    private sealed class Revoker : JsFunction
    {
        private JsObject? _proxy;

        public Revoker(Realm realm, JsObject proxy)
            : base(realm, realm.FunctionPrototype)
        {
            _proxy = proxy;
            AddLengthAndName(0, "");
        }

        public override bool IsConstructor => false;

        public override JsValue Call(JsValue thisValue, ReadOnlySpan<JsValue> arguments)
        {
            (_proxy as IProxy)?.Traps.Revoke();
            _proxy = null;
            return JsValue.Undefined;
        }

        public override JsValue Construct(ReadOnlySpan<JsValue> arguments, JsObject newTarget) =>
            throw JsException.Type("revoke is not a constructor");

        internal override void Trace(HeapTracer tracer)
        {
            base.Trace(tracer);
            tracer.Visit(_proxy);
        }
    }
}
