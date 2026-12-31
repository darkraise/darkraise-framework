using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// Headers (Fetch §5.1).
internal sealed partial class DomBindings
{
    private JsObject _headersPrototype = null!;

    internal DomHeaders NewHeaders(HeadersGuard guard) => new(_headersPrototype, guard);

    private void AddHeaders()
    {
        JsObject p = _headersPrototype = new JsObject(Realm.ObjectPrototype);
        var iterators = new JsObject(Realm.IteratorPrototype);
        Realm.AddIteratorPrototype(iterators, "Headers Iterator");
        Interface(
            "Headers",
            p,
            null,
            (realm, arguments, newTarget) =>
            {
                var made = new DomHeaders(Realm.PrototypeFor(newTarget, p), HeadersGuard.None);
                if (Argument(arguments, 0) is { IsUndefined: false } given)
                    FillHeaders(made, given, "Failed to construct 'Headers': ");
                return made.AsValue();
            }
        );
        Named("append", 2, static (headers, name, value, doing) => headers.Append(name, value, doing));
        Named("set", 2, static (headers, name, value, doing) => headers.Set(name, value, doing));
        Named("delete", 1, static (headers, name, _, doing) => headers.Remove(name, doing));
        Asked("get", static (_, headers, name) => headers.Get(name) is { } value ? value : JsValue.Null);
        Asked("has", static (_, headers, name) => headers.Get(name) is not null);
        Method(
            p,
            "getSetCookie",
            0,
            static (realm, self, _) =>
            {
                var all = new JsArray(realm.ArrayPrototype);
                IReadOnlyList<Networking.NetworkHeader> list = Receiver<DomHeaders>(self).List;
                Heap.Step(1 + list.Count);
                foreach ((string name, string value) in list)
                    if (name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                        all.Append(value);
                return all.AsValue();
            }
        );
        Method(
            p,
            "forEach",
            1,
            static (_, self, arguments) =>
            {
                DomHeaders headers = Receiver<DomHeaders>(self);
                RequireArguments(arguments, 1, "forEach", "Headers");
                if (arguments[0].ObjectOrNull is not JsFunction callback)
                    throw JsException.Type("Failed to execute 'forEach' on 'Headers': parameter 1 is not of type 'Function'.");
                JsValue receiver = Argument(arguments, 1);
                IReadOnlyList<(string Name, string Value)> sorted = headers.Sorted();
                for (int i = 0; i < sorted.Count; i++, sorted = headers.Sorted())
                    callback.Call(receiver, [sorted[i].Value, sorted[i].Name, self]);
                return JsValue.Undefined;
            }
        );
        Iteration("keys", IterationKind.Keys);
        Iteration("values", IterationKind.Values);
        Iteration("entries", IterationKind.Entries);
        p.Add(Realm.SymbolIterator, p.Get("entries"), PropertyFlags.Hidden);

        void Iteration(string name, IterationKind kind) =>
            Method(p, name, 0, (_, self, _) => new HeadersIterator(iterators, Receiver<DomHeaders>(self), kind).AsValue());

        void Named(string method, int count, Action<DomHeaders, string, string, string> run) =>
            Method(
                p,
                method,
                count,
                (realm, self, arguments) =>
                {
                    DomHeaders headers = Receiver<DomHeaders>(self);
                    RequireArguments(arguments, count, method, "Headers");
                    string doing = $"Failed to execute '{method}' on 'Headers': ";
                    string name = ByteText(realm, arguments[0], doing);
                    run(headers, name, count > 1 ? ByteText(realm, arguments[1], doing) : "", doing);
                    return JsValue.Undefined;
                }
            );

        void Asked(string method, Func<Realm, DomHeaders, string, JsValue> run) =>
            Method(
                p,
                method,
                1,
                (realm, self, arguments) =>
                {
                    DomHeaders headers = Receiver<DomHeaders>(self);
                    RequireArguments(arguments, 1, method, "Headers");
                    string doing = $"Failed to execute '{method}' on 'Headers': ";
                    string name = ByteText(realm, arguments[0], doing);
                    return Networking.PageRequestHeaders.IsToken(name)
                        ? run(realm, headers, name)
                        : throw JsException.Type($"{doing}Invalid name");
                }
            );
    }

    // Web IDL's ByteString.
    private static string ByteText(Realm realm, JsValue value, string doing)
    {
        string text = Text(realm, value);
        Heap.StepText(text.Length);
        return text.AsSpan().ContainsAnyExceptInRange('\0', '\u00FF')
            ? throw JsException.Type($"{doing}String contains non ISO-8859-1 code point.")
            : text;
    }

    // Fetch's fill: other headers, a list of pairs or an object's own members.
    private void FillHeaders(DomHeaders headers, JsValue given, string doing)
    {
        if (given.ObjectOrNull is not { } source)
            throw JsException.Type(
                $"{doing}The provided value is not of type '(record<ByteString, ByteString> or sequence<sequence<ByteString>>)'."
            );
        JsValue iterate = source.Get(Realm.SymbolIterator);
        if (iterate.IsNullish)
        {
            var keys = new List<PropertyKey>();
            source.CollectOwnKeys(keys);
            foreach (PropertyKey key in keys)
            {
                Heap.Step();
                if (!source.TryGetOwnProperty(key, out PropertyDescriptor property) || !property.Enumerable)
                    continue;
                if (key.IsSymbol)
                    throw JsException.Type("Cannot convert a Symbol value to a string");
                string name = ByteText(Realm, key.Name, doing);
                headers.Append(name, ByteText(Realm, source.Get(key), doing), doing);
            }
            return;
        }
        if (iterate.ObjectOrNull is not JsFunction function)
            throw JsException.Type($"{doing}The object must have a callable @@iterator property.");
        IteratorRecord
            .From(Realm, given, function)
            .ForEach(pair =>
            {
                List<JsValue> parts = [];
                if (pair.ObjectOrNull?.Get(Realm.SymbolIterator).ObjectOrNull is not JsFunction own)
                    throw JsException.Type($"{doing}The provided value cannot be converted to a sequence.");
                IteratorRecord
                    .From(Realm, pair, own)
                    .ForEach(part =>
                    {
                        Heap.Allocate(Heap.ValueBytes);
                        parts.Add(part);
                    });
                if (parts.Count != 2)
                    throw JsException.Type($"{doing}Invalid value");
                headers.Append(ByteText(Realm, parts[0], doing), ByteText(Realm, parts[1], doing), doing);
            });
    }
}
