namespace Darkraise.Scripting.Runtime;

// Function and its prototype.
internal sealed partial class Realm
{
    // Function.prototype[Symbol.hasInstance], which `instanceof` need not call.
    public JsObject? FunctionHasInstance { get; private set; }

    // What reads and writes the `caller` and `arguments` of functions, and the `callee` of strict functions' arguments.
    // V8 gives null for a sloppy function's own.
    public NativeFunction RefusedAccess { get; private set; } = null!;

    private void AddFunction()
    {
        RefusedAccess = new NativeFunction(
            this,
            "",
            0,
            static (_, self, _) =>
                self.ObjectOrNull is ScriptFunction { Template: { Strict: false, IsConstructor: true } }
                    ? JsValue.Null
                    : throw JsException.Type(
                        "'caller', 'callee', and 'arguments' properties may not be accessed on strict mode functions or the arguments objects for calls to them"
                    )
        );
        RefusedAccess.Restrict(freeze: true);
        FunctionPrototype.AddAccessor("arguments", RefusedAccess, RefusedAccess, PropertyFlags.Configurable);
        FunctionPrototype.AddAccessor("caller", RefusedAccess, RefusedAccess, PropertyFlags.Configurable);
        NativeFunction function = FunctionConstructor("Function", isAsync: false, isGenerator: false);
        function.Add("prototype", FunctionPrototype.AsValue(), PropertyFlags.None);
        FunctionPrototype.Add("constructor", function.AsValue(), PropertyFlags.Hidden);
        GlobalObject.Add("Function", function.AsValue(), PropertyFlags.Hidden);
        FunctionPrototype.Add("length", 0, PropertyFlags.Configurable);
        FunctionPrototype.Add("name", "", PropertyFlags.Configurable);
        AddForwarder("apply", 2, Forwarding.Apply);
        Method(FunctionPrototype, "bind", 1, static (realm, self, arguments) => Bind(realm, self, arguments));
        AddForwarder("call", 1, Forwarding.Call);
        Method(FunctionPrototype, "toString", 0, static (_, self, _) => FunctionText(self));
        FunctionHasInstance = new NativeFunction(
            this,
            "[Symbol.hasInstance]",
            1,
            static (realm, self, arguments) =>
                self.ObjectOrNull is { } function && Operations.OrdinaryHasInstance(realm, function, Argument(arguments, 0))
        );
        FunctionPrototype.Add(SymbolHasInstance, FunctionHasInstance.AsValue(), PropertyFlags.None);

        // Reached only from an async function, as in browsers: the global object has no AsyncFunction.
        NativeFunction asyncFunction = FunctionConstructor("AsyncFunction", isAsync: true, isGenerator: false);
        asyncFunction.SetPrototype(function);
        asyncFunction.Add("prototype", AsyncFunctionPrototype.AsValue(), PropertyFlags.None);
        AsyncFunctionPrototype.Add("constructor", asyncFunction.AsValue(), PropertyFlags.Configurable);
        AsyncFunctionPrototype.Add(SymbolToStringTag, "AsyncFunction", PropertyFlags.Configurable);
    }

    private void AddForwarder(string name, int length, Forwarding forwarding)
    {
        NativeFunction? function = null;
        function = new NativeFunction(
            this,
            name,
            length,
            (realm, self, arguments) => realm.Interpreter.CallForwarded(function!, self, arguments)
        )
        {
            Forwarding = forwarding,
        };
        FunctionPrototype.Add(name, function.AsValue(), PropertyFlags.Hidden);
    }

    private static JsValue Bind(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        if (self.ObjectOrNull is not JsFunction target)
            throw JsException.Type("Bind must be called on a function");
        ReadOnlySpan<JsValue> bound = arguments.Length > 1 ? arguments[1..] : [];
        double length = 0;
        if (target.HasOwnProperty("length") && target.Get("length") is { IsNumber: true } own)
            length = Math.Max(Operations.ToIntegerOrInfinity(own.Number) - bound.Length, 0);
        JsValue name = target.Get("name");
        name = name.IsString ? Operations.Concat("bound ", name) : "bound ";
        return new BoundFunction(target, Argument(arguments, 0), bound, length, name).AsValue();
    }

    // The source text of a script's function, as V8 gives it.
    private static JsValue FunctionText(JsValue self)
    {
        switch (self.ObjectOrNull)
        {
            case ScriptFunction { Template: var template }:
                Heap.Allocate(Heap.StringBytes(template.SourceEnd - template.SourceStart));
                return template.Source.Text[template.SourceStart..template.SourceEnd];
            case NativeFunction native:
                return $"function {native.Name}() {{ [native code] }}";
            case JsFunction:
                return "function () { [native code] }";
            default:
                throw JsException.Type("Function.prototype.toString requires that 'this' be a Function");
        }
    }

    // CreateListFromArrayLike, for apply.
    public static JsValue[] ArgumentList(Realm realm, JsValue value)
    {
        if (value.IsNullish)
            return [];
        if (value.ObjectOrNull is not { } list)
            throw JsException.Type("CreateListFromArrayLike called on non-object");
        long length = Operations.LengthOf(realm, list);
        if (length > JsArray.MaxElements)
            throw JsException.Range("Invalid array length");
        Heap.Allocate(length * Heap.ValueBytes);
        var arguments = new JsValue[length];
        for (int i = 0; i < arguments.Length; i++)
            arguments[i] = ElementAt(list, i);
        return arguments;
    }
}
