using System.Globalization;
using System.Text;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web.Bindings;

// URL and URLSearchParams (the URL standard's API) over WebAddress.
internal sealed partial class DomBindings
{
    private JsObject _urlPrototype = null!;
    private JsObject _paramsPrototype = null!;
    private JsObject _paramsIteratorPrototype = null!;

    private void AddUrl()
    {
        JsObject p = _urlPrototype = new JsObject(Realm.ObjectPrototype);
        NativeFunction url = Interface(
            "URL",
            p,
            null,
            static (realm, arguments, newTarget) =>
            {
                if (arguments.Length == 0)
                    throw JsException.Type("Failed to construct 'URL': 1 argument required, but only 0 present.");
                DomBindings dom = Of(realm);
                (WebAddress? address, bool isBase) = dom.ReadUrl(arguments);
                return address is null
                    ? throw JsException.Type($"Failed to construct 'URL': Invalid {(isBase ? "base " : "")}URL")
                    : new DomUrl(Realm.PrototypeFor(newTarget, dom._urlPrototype), address).AsValue();
            }
        );
        Method(
            url,
            "canParse",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "canParse", "URL");
                return Of(realm).ReadUrl(arguments).Address is not null;
            }
        );
        Method(
            url,
            "parse",
            1,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 1, "parse", "URL");
                DomBindings dom = Of(realm);
                return dom.ReadUrl(arguments).Address is { } address
                    ? new DomUrl(dom._urlPrototype, address).AsValue()
                    : JsValue.Null;
            }
        );
        Getter(
            p,
            "href",
            Href,
            static (realm, self, arguments) =>
            {
                DomUrl url = UrlThis(self);
                string text = WellFormed(realm, Argument(arguments, 0));
                url.SetAddress(
                    ReadUrl(text, null) ?? throw JsException.Type("Failed to set the 'href' property on 'URL': Invalid URL")
                );
                return JsValue.Undefined;
            }
        );
        Method(p, "toString", 0, Href);
        Method(p, "toJSON", 0, Href);
        Getter(p, "origin", static (_, self, _) => UrlThis(self).Address.Origin);
        AddAddressParts(
            p,
            static (_, self) => UrlThis(self).Address,
            static (_, self, part, value) =>
            {
                DomUrl url = UrlThis(self);
                if (url.Address.With(part, value) is not { } changed)
                    return;
                if (part == "search")
                    url.SetAddress(changed);
                else
                    url.Address = changed;
            }
        );
        Getter(
            p,
            "searchParams",
            static (realm, self, _) =>
            {
                DomUrl url = UrlThis(self);
                return (url.Params ??= new DomSearchParams(Of(realm)._paramsPrototype, url)).AsValue();
            }
        );
        AddSearchParams();

        static JsValue Href(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
        {
            string href = UrlThis(self).Address.ToString();
            Heap.Allocate(Heap.StringBytes(href.Length));
            return href;
        }
    }

    // The address its arguments give, and otherwise whether the base is what is wrong.
    private (WebAddress? Address, bool IsBase) ReadUrl(ReadOnlySpan<JsValue> arguments)
    {
        string text = WellFormed(Realm, arguments[0]);
        if (Argument(arguments, 1) is { IsUndefined: false } given)
        {
            WebAddress? basis = ReadUrl(WellFormed(Realm, given), null);
            return basis is null ? (null, true) : (ReadUrl(text, basis), false);
        }
        return (ReadUrl(text, null), false);
    }

    private static WebAddress? ReadUrl(string text, WebAddress? basis)
    {
        Heap.StepText(text.Length);
        // Its parts, each character perhaps escaped.
        Heap.Allocate(Heap.ObjectBytes + Heap.StringBytes(3L * text.Length));
        return WebAddress.Parse(text, basis);
    }

    private static DomUrl UrlThis(JsValue self) => self.ObjectOrNull as DomUrl ?? throw JsException.Type("Illegal invocation");

    // A text whose lone surrogates are replaced (Web IDL's USVString).
    private static string WellFormed(Realm realm, JsValue value)
    {
        string text = Text(realm, value);
        Heap.StepText(text.Length);
        foreach (char c in text)
            if (char.IsSurrogate(c))
            {
                Heap.Allocate(Heap.StringBytes(text.Length));
                return Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));
            }
        return text;
    }

    private void AddSearchParams()
    {
        JsObject p = _paramsPrototype = new JsObject(Realm.ObjectPrototype);
        _paramsIteratorPrototype = new JsObject(Realm.IteratorPrototype);
        Realm.AddIteratorPrototype(_paramsIteratorPrototype, "URLSearchParams Iterator");
        Interface(
            "URLSearchParams",
            p,
            null,
            static (realm, arguments, newTarget) =>
            {
                var made = new DomSearchParams(Realm.PrototypeFor(newTarget, Of(realm)._paramsPrototype), null);
                FillParams(realm, made, Argument(arguments, 0));
                return made.AsValue();
            }
        );
        Getter(p, "size", static (_, self, _) => ParamsThis(self).Pairs.Count);
        ParamsMethod(p, "append", 2, static (@params, names) => @params.Add(names[0]!, names[1]!));
        ParamsMethod(p, "set", 2, static (@params, names) => @params.Set(names[0]!, names[1]!));
        ParamsMethod(p, "delete", 1, static (@params, names) => @params.Delete(names[0]!, names[1]));
        Method(
            p,
            "sort",
            0,
            static (_, self, _) =>
            {
                ParamsThis(self).Sort();
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "get",
            1,
            static (realm, self, arguments) =>
            {
                DomSearchParams @params = ParamsThis(self);
                RequireArguments(arguments, 1, "get", "URLSearchParams");
                int at = @params.Find(WellFormed(realm, arguments[0]), null, 0);
                return at < 0 ? JsValue.Null : @params.Pairs[at].Value;
            }
        );
        Method(
            p,
            "getAll",
            1,
            static (realm, self, arguments) =>
            {
                DomSearchParams @params = ParamsThis(self);
                RequireArguments(arguments, 1, "getAll", "URLSearchParams");
                string name = WellFormed(realm, arguments[0]);
                var all = new JsArray(realm.ArrayPrototype);
                for (int at = 0; (at = @params.Find(name, null, at)) >= 0; at++)
                    all.Append(@params.Pairs[at].Value);
                return all.AsValue();
            }
        );
        Method(
            p,
            "has",
            1,
            static (realm, self, arguments) =>
            {
                DomSearchParams @params = ParamsThis(self);
                RequireArguments(arguments, 1, "has", "URLSearchParams");
                string name = WellFormed(realm, arguments[0]);
                string? value = Argument(arguments, 1) is { IsUndefined: false } given ? WellFormed(realm, given) : null;
                return @params.Find(name, value, 0) >= 0;
            }
        );
        Method(
            p,
            "forEach",
            1,
            static (realm, self, arguments) =>
            {
                DomSearchParams @params = ParamsThis(self);
                RequireArguments(arguments, 1, "forEach", "URLSearchParams");
                if (arguments[0].ObjectOrNull is not JsFunction callback)
                    throw JsException.Type(
                        "Failed to execute 'forEach' on 'URLSearchParams': parameter 1 is not of type 'Function'."
                    );
                JsValue receiver = Argument(arguments, 1);
                for (int i = 0; i < @params.Pairs.Count; i++)
                {
                    Heap.Step();
                    (string name, string value) = @params.Pairs[i];
                    callback.Call(receiver, [value, name, self]);
                }
                return JsValue.Undefined;
            }
        );
        Method(p, "toString", 0, static (_, self, _) => ParamsThis(self).Serialize());
        ParamsIteration(p, "keys", IterationKind.Keys);
        ParamsIteration(p, "values", IterationKind.Values);
        ParamsIteration(p, "entries", IterationKind.Entries);
        p.Add(Realm.SymbolIterator, p.Get("entries"), PropertyFlags.Hidden);
    }

    private static DomSearchParams ParamsThis(JsValue self) =>
        self.ObjectOrNull as DomSearchParams ?? throw JsException.Type("Illegal invocation");

    // A member that takes a name and a value, of which `required` are asked for, and changes the list.
    private void ParamsMethod(JsObject p, string name, int required, Action<DomSearchParams, string?[]> change) =>
        Method(
            p,
            name,
            required,
            (realm, self, arguments) =>
            {
                DomSearchParams @params = ParamsThis(self);
                RequireArguments(arguments, required, name, "URLSearchParams");
                string first = WellFormed(realm, arguments[0]);
                JsValue second = Argument(arguments, 1);
                change(@params, [first, required < 2 && second.IsUndefined ? null : WellFormed(realm, second)]);
                return JsValue.Undefined;
            }
        );

    private void ParamsIteration(JsObject p, string name, IterationKind kind) =>
        Method(p, name, 0, (realm, self, _) => new ParamsIterator(_paramsIteratorPrototype, ParamsThis(self), kind).AsValue());

    // The constructor's argument: a sequence of pairs, an object's members, or a query as text.
    private static void FillParams(Realm realm, DomSearchParams made, JsValue init)
    {
        if (init.IsUndefined)
            return;
        if (init.ObjectOrNull is not { } source)
        {
            string text = init.IsNull ? "null" : WellFormed(realm, init);
            made.Parse(text.StartsWith('?') ? text[1..] : text);
            return;
        }
        if (source.Get(realm.SymbolIterator) is { IsNullish: false } method)
        {
            if (method.ObjectOrNull is not JsFunction iterate)
                throw JsException.Type(
                    "Failed to construct 'URLSearchParams': The object must have a callable @@iterator property."
                );
            IteratorRecord
                .From(realm, init, iterate)
                .ForEach(pair =>
                {
                    if (
                        pair.ObjectOrNull is not { } entry
                        || entry.Get(realm.SymbolIterator).ObjectOrNull is not JsFunction inner
                    )
                        throw JsException.Type(
                            pair.ObjectOrNull is null
                                ? "Failed to construct 'URLSearchParams': The provided value cannot be converted to a sequence."
                                : "Failed to construct 'URLSearchParams': The object must have a callable @@iterator property."
                        );
                    var parts = new List<string>(2);
                    IteratorRecord
                        .From(realm, pair, inner)
                        .ForEach(part =>
                        {
                            Heap.Allocate(IntPtr.Size);
                            parts.Add(WellFormed(realm, part));
                        });
                    if (parts.Count != 2)
                        throw JsException.Type(
                            "Failed to construct 'URLSearchParams': Failed to construct 'URLSearchParams': Sequence initializer must only contain pair elements"
                        );
                    made.Add(parts[0], parts[1]);
                });
            return;
        }
        var keys = new List<PropertyKey>();
        source.CollectOwnKeys(keys);
        foreach (PropertyKey key in keys)
        {
            Heap.Step();
            if (!source.TryGetOwnProperty(key, out PropertyDescriptor own) || !own.Enumerable)
                continue;
            if (key.IsSymbol)
                throw JsException.Type("Failed to construct 'URLSearchParams': Cannot convert a Symbol value to a string");
            string name = WellFormed(realm, key.Name);
            made.Set(name, WellFormed(realm, source.Get(key)));
        }
    }
}

/// <summary>An address as a script holds it, with the list of its query's names once a script asked for it.</summary>
internal sealed class DomUrl(JsObject prototype, WebAddress address) : JsObject(prototype)
{
    public WebAddress Address { get; set; } = address;

    public DomSearchParams? Params { get; set; }

    // Another address, or another query.
    public void SetAddress(WebAddress address)
    {
        Address = address;
        Params?.Reset(address.Query ?? "");
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Heap.ObjectBytes);
        foreach (
            string? part in new[]
            {
                Address.Username,
                Address.Password,
                Address.Hostname,
                Address.Path,
                Address.Query,
                Address.Fragment,
            }
        )
            tracer.VisitReference(part);
        tracer.Visit(Params);
    }
}

/// <summary>The names and values of a query, in order; a change is written to the address they are of, if any.</summary>
internal sealed class DomSearchParams : JsObject
{
    private readonly DomUrl? _url;

    public DomSearchParams(JsObject prototype, DomUrl? url)
        : base(prototype)
    {
        _url = url;
        if (url?.Address.Query is { } query)
            Parse(query);
    }

    public List<(string Name, string Value)> Pairs { get; } = [];

    // The place of the next pair of a name, and of a value unless null; -1 for none.
    public int Find(string name, string? value, int from)
    {
        for (int i = from; i < Pairs.Count; i++)
        {
            Heap.Step();
            if (Pairs[i].Name == name && (value is null || Pairs[i].Value == value))
                return i;
        }
        return -1;
    }

    public void Add(string name, string value)
    {
        Append(name, value);
        Changed();
    }

    // The first of the name takes the value, and the others go.
    public void Set(string name, string value)
    {
        int first = Find(name, null, 0);
        if (first < 0)
            Append(name, value);
        else
        {
            Pairs[first] = (name, value);
            Heap.Step(Pairs.Count);
            int at = 0;
            Pairs.RemoveAll(pair => at++ > first && pair.Name == name);
        }
        Changed();
    }

    public void Delete(string name, string? value)
    {
        Heap.Step(Pairs.Count);
        Pairs.RemoveAll(pair => pair.Name == name && (value is null || pair.Value == value));
        Changed();
    }

    // By the names' UTF-16 code units; pairs of one name keep their order.
    public void Sort()
    {
        Heap.Allocate(2L * Pairs.Count * IntPtr.Size);
        Heap.Step(Pairs.Count * 8);
        (string, string)[] sorted = [.. Pairs.OrderBy(pair => pair.Name, StringComparer.Ordinal)];
        Pairs.Clear();
        Pairs.AddRange(sorted);
        Changed();
    }

    // The address has another query.
    public void Reset(string query)
    {
        Pairs.Clear();
        Parse(query);
    }

    // application/x-www-form-urlencoded.
    public void Parse(string query)
    {
        Heap.Step(1 + query.Length / 16);
        foreach (Range range in query.AsSpan().Split('&'))
        {
            ReadOnlySpan<char> pair = query.AsSpan()[range];
            if (pair.IsEmpty)
                continue;
            int equals = pair.IndexOf('=');
            Append(Decoded(equals < 0 ? pair : pair[..equals]), equals < 0 ? "" : Decoded(pair[(equals + 1)..]));
        }
    }

    public string Serialize()
    {
        var text = new StringBuilder();
        foreach ((string name, string value) in Pairs)
        {
            Heap.Step(1 + (name.Length + value.Length) / 16);
            // Counted as it grows: three characters for each of up to three bytes.
            Heap.Allocate(18L * (name.Length + value.Length));
            if (text.Length > 0)
                text.Append('&');
            Encode(text, name);
            text.Append('=');
            Encode(text, value);
        }
        return text.ToString();
    }

    private void Append(string name, string value)
    {
        Heap.Allocate(2 * IntPtr.Size);
        Pairs.Add((name, value));
    }

    private void Changed()
    {
        if (_url is not null)
            _url.Address = _url.Address.WithQuery(Pairs.Count == 0 ? null : Serialize());
    }

    private static string Decoded(ReadOnlySpan<char> text)
    {
        Heap.Allocate(Heap.StringBytes(text.Length));
        if (!text.ContainsAny('%', '+'))
            return text.ToString();
        byte[] bytes = Encoding.UTF8.GetBytes(text.ToString());
        int length = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            byte b = bytes[i];
            if (b == '+')
                b = (byte)' ';
            else if (
                b == '%'
                && i + 2 < bytes.Length
                && char.IsAsciiHexDigit((char)bytes[i + 1])
                && char.IsAsciiHexDigit((char)bytes[i + 2])
            )
            {
                b = (byte)((Convert.FromHexString([(char)bytes[i + 1], (char)bytes[i + 2]]))[0]);
                i += 2;
            }
            bytes[length++] = b;
        }
        return Encoding.UTF8.GetString(bytes, 0, length);
    }

    private static void Encode(StringBuilder text, string part)
    {
        foreach (byte b in Encoding.UTF8.GetBytes(part))
        {
            var c = (char)b;
            if (char.IsAsciiLetterOrDigit(c) || c is '*' or '-' or '.' or '_')
                text.Append(c);
            else if (c == ' ')
                text.Append('+');
            else
                text.Append(CultureInfo.InvariantCulture, $"%{b:X2}");
        }
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(_url);
        tracer.Add(2L * Pairs.Count * IntPtr.Size);
        foreach ((string name, string value) in Pairs)
        {
            tracer.VisitReference(name);
            tracer.VisitReference(value);
        }
    }
}

/// <summary>An iterator over a query's names and values as they are when it comes to them.</summary>
internal sealed class ParamsIterator(JsObject prototype, DomSearchParams @params, IterationKind kind) : JsIterator(prototype)
{
    private int _next;

    public override bool MoveNext(Realm realm, out JsValue value)
    {
        value = default;
        if (_next >= @params.Pairs.Count)
            return false;
        (string name, string text) = @params.Pairs[_next++];
        value =
            kind == IterationKind.Keys ? name
            : kind == IterationKind.Values ? text
            : new JsArray(realm.ArrayPrototype, [name, text]).AsValue();
        return true;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(@params);
    }
}
