namespace Darkraise.Scripting.Runtime;

// The rest of Symbol: the registry and the prototype. The constructor and the well-known symbols come with iteration.
internal sealed partial class Realm
{
    // Symbol.for's registry.
    private readonly Dictionary<string, JsSymbol> _registry = new(StringComparer.Ordinal);

    public bool IsRegistered(JsSymbol symbol) =>
        symbol.Description is { } key
        && _registry.TryGetValue(key, out JsSymbol? registered)
        && ReferenceEquals(registered, symbol);

    private void AddSymbolRegistry(JsObject constructor)
    {
        Method(
            constructor,
            "for",
            1,
            static (realm, _, arguments) =>
            {
                string key = Operations.ToString(realm, Argument(arguments, 0));
                if (!realm._registry.TryGetValue(key, out JsSymbol? symbol))
                {
                    Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(key.Length));
                    symbol = new JsSymbol(key);
                    realm._registry.Add(key, symbol);
                }
                return JsValue.From(symbol);
            }
        );
        Method(
            constructor,
            "keyFor",
            1,
            static (realm, _, arguments) =>
            {
                JsValue value = Argument(arguments, 0);
                if (value.Tag != JsTag.Symbol)
                    throw JsException.Type($"{Operations.Describe(value)} is not a symbol");
                var symbol = (JsSymbol)value.Ref!;
                return realm.IsRegistered(symbol) ? symbol.Description! : JsValue.Undefined;
            }
        );

        Accessor(
            SymbolPrototype,
            "description",
            "description",
            static (_, self, _) =>
                ThisSymbol(self, "description").Description is { } description ? description : JsValue.Undefined
        );
        Method(SymbolPrototype, "toString", 0, static (_, self, _) => ThisSymbol(self, "toString").ToString());
        Method(SymbolPrototype, "valueOf", 0, static (_, self, _) => JsValue.From(ThisSymbol(self, "valueOf")));
        var toPrimitive = new NativeFunction(
            this,
            "[Symbol.toPrimitive]",
            1,
            static (_, self, _) => JsValue.From(ThisSymbol(self, "[Symbol.toPrimitive]"))
        );
        SymbolPrototype.Add(SymbolToPrimitive, toPrimitive.AsValue(), PropertyFlags.Configurable);
        SymbolPrototype.Add(SymbolToStringTag, "Symbol", PropertyFlags.Configurable);
    }

    private static JsSymbol ThisSymbol(JsValue self, string method) =>
        self.Tag == JsTag.Symbol ? (JsSymbol)self.Ref!
        : self.ObjectOrNull is JsPrimitiveObject { Primitive.Tag: JsTag.Symbol } wrapper ? (JsSymbol)wrapper.Primitive.Ref!
        : throw JsException.Type($"Symbol.prototype.{method} requires that 'this' be a Symbol");

    private void TraceRegistry(HeapTracer tracer)
    {
        foreach (JsSymbol symbol in _registry.Values)
            tracer.VisitReference(symbol);
    }

    // error.stack, as V8 has it: an own accessor of every error, its first line the error's toString and the second
    // where it was made.

    private NativeFunction? _stackGetter;
    private NativeFunction? _stackSetter;

    private void AddStack(NativeFunction error)
    {
        _stackGetter = new NativeFunction(
            this,
            "",
            0,
            static (realm, self, _) =>
            {
                if (self.ObjectOrNull is not { } obj)
                    return JsValue.Undefined;
                JsValue header = ErrorToString(realm, self);
                if (obj is not JsError { Position: { Source: { } source } position })
                    return header;
                (int line, int column) = source.Locate(position.Offset);
                if (source.Made is not { At: { Source: { } maker } at })
                    return Operations.Concat(header, $"\n    at <anonymous>:{line}:{column}");
                (int makerLine, int makerColumn) = maker.Locate(at.Offset);
                return Operations.Concat(
                    header,
                    $"\n    at eval (eval at <anonymous> (<anonymous>:{makerLine}:{makerColumn}), <anonymous>:{line}:{column})"
                );
            }
        );
        _stackSetter = new NativeFunction(
            this,
            "",
            1,
            static (_, self, arguments) =>
            {
                self.ObjectOrNull?.DefineOwnProperty(
                    "stack",
                    PropertyDescriptor.Data(Argument(arguments, 0), PropertyFlags.Writable | PropertyFlags.Configurable)
                );
                return JsValue.Undefined;
            }
        );
        Method(
            error,
            "captureStackTrace",
            2,
            static (realm, _, arguments) =>
            {
                if (Argument(arguments, 0).ObjectOrNull is not { } target)
                    throw JsException.Type("Invalid argument");
                target.DefineOwnProperty(
                    "stack",
                    PropertyDescriptor.Accessor(realm._stackGetter, realm._stackSetter, PropertyFlags.Configurable)
                );
                return JsValue.Undefined;
            }
        );
        error.Add("stackTraceLimit", 10);
    }

    private void AddStackTo(JsObject error) => error.AddAccessor("stack", _stackGetter, _stackSetter, PropertyFlags.Configurable);
}
