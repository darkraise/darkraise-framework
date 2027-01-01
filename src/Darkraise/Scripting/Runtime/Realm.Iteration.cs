namespace Darkraise.Scripting.Runtime;

// The iteration protocol's intrinsics: Symbol with the well-known symbols, the iterator prototypes, and the iterators
// of arrays, `arguments` and strings.
internal sealed partial class Realm
{
    public JsObject IteratorPrototype { get; }

    public JsObject ArrayIteratorPrototype { get; }

    public JsObject StringIteratorPrototype { get; }

    // Array.prototype.values, which an arguments object shares.
    public JsValue ArrayValues { get; private set; }

    private void AddIteration()
    {
        AddSymbol();
        Method(IteratorPrototype, SymbolIterator, "[Symbol.iterator]", 0, static (_, self, _) => self);
        AddIteratorPrototype(ArrayIteratorPrototype, "Array Iterator");
        AddIteratorPrototype(StringIteratorPrototype, "String Iterator");
        ArrayValues = ArrayIteration("values", IterationKind.Values).AsValue();
        ArrayPrototype.Add(SymbolIterator, ArrayValues, PropertyFlags.Hidden);
        ArrayIteration("keys", IterationKind.Keys);
        ArrayIteration("entries", IterationKind.Entries);
        Method(
            StringPrototype,
            SymbolIterator,
            "[Symbol.iterator]",
            0,
            static (realm, self, _) =>
                self.IsNullish
                    ? throw JsException.Type("String.prototype[Symbol.iterator] called on null or undefined")
                    : new StringIterator(realm.StringIteratorPrototype, Operations.ToString(realm, self)).AsValue()
        );
    }

    private NativeFunction ArrayIteration(string name, IterationKind kind) =>
        ArrayMethod(name, 0, (realm, array, _) => new ArrayIterator(realm, array, kind).AsValue());

    private void AddSymbol()
    {
        NativeFunction symbol = Constructor(
            "Symbol",
            0,
            SymbolPrototype,
            static (realm, _, arguments) =>
            {
                JsValue description = Argument(arguments, 0);
                return JsValue.From(new JsSymbol(description.IsUndefined ? null : Operations.ToString(realm, description)));
            },
            // A constructor all the same, so that a class may extend it.
            static (_, _, _) => throw JsException.Type("Symbol is not a constructor")
        );
        symbol.Add("iterator", JsValue.From(SymbolIterator), PropertyFlags.None);
        symbol.Add("asyncIterator", JsValue.From(SymbolAsyncIterator), PropertyFlags.None);
        symbol.Add("toPrimitive", JsValue.From(SymbolToPrimitive), PropertyFlags.None);
        symbol.Add("hasInstance", JsValue.From(SymbolHasInstance), PropertyFlags.None);
        symbol.Add("species", JsValue.From(SymbolSpecies), PropertyFlags.None);
        symbol.Add("toStringTag", JsValue.From(SymbolToStringTag), PropertyFlags.None);
        symbol.Add("match", JsValue.From(SymbolMatch), PropertyFlags.None);
        symbol.Add("matchAll", JsValue.From(SymbolMatchAll), PropertyFlags.None);
        symbol.Add("replace", JsValue.From(SymbolReplace), PropertyFlags.None);
        symbol.Add("search", JsValue.From(SymbolSearch), PropertyFlags.None);
        symbol.Add("split", JsValue.From(SymbolSplit), PropertyFlags.None);
        symbol.Add("unscopables", JsValue.From(SymbolUnscopables), PropertyFlags.None);
        AddSymbolRegistry(symbol);
    }

    internal void AddIteratorPrototype(JsObject prototype, string tag)
    {
        var next = new NativeFunction(
            this,
            "next",
            0,
            static (realm, self, _) =>
            {
                if (self.ObjectOrNull is not JsIterator iterator)
                    throw JsException.Type($"next method called on incompatible receiver {Operations.Describe(self)}");
                bool found = iterator.MoveNext(realm, out JsValue value);
                return realm.IteratorResult(value, done: !found);
            }
        )
        {
            IsIteratorNext = true,
        };
        prototype.Add("next", next.AsValue(), PropertyFlags.Hidden);
        prototype.Add(SymbolToStringTag, tag, PropertyFlags.Configurable);
    }

    public JsValue IteratorResult(JsValue value, bool done)
    {
        JsObject result = JsObject.Create(ObjectPrototype, 2);
        result.Add("value", value);
        result.Add("done", done);
        return result.AsValue();
    }
}
