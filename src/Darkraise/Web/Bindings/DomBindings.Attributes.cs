using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Attributes as nodes (DOM §4.9.1 and §4.9.2): Element.attributes and what gives or takes an Attr.
internal sealed partial class DomBindings
{
    private JsObject _attributePrototype = null!;
    private JsObject _attributeMapPrototype = null!;

    private void AddAttributeNodes()
    {
        JsObject p = _attributePrototype = new JsObject(NodePrototype);
        Interface("Attr", p, (JsObject)NodePrototype.Get("constructor").ObjectOrNull!, null);
        Getter(p, "nodeType", static (_, _, _) => 2);
        foreach (string name in new[] { "name", "nodeName" })
            Getter(p, name, static (_, self, _) => AttributeThis(self).Name);
        Getter(p, "localName", static (_, self, _) => AttributeThis(self).LocalName);
        Getter(p, "prefix", static (_, self, _) => AttributeThis(self).Prefix is { } prefix ? prefix : JsValue.Null);
        Getter(p, "namespaceURI", static (_, self, _) => AttributeThis(self).Namespace is { } space ? space : JsValue.Null);
        Getter(p, "specified", static (_, _, _) => true);
        Getter(p, "ownerElement", static (realm, self, _) => Of(realm).Wrap(AttributeThis(self).Owner));
        Getter(p, "ownerDocument", static (realm, self, _) => Of(realm).Wrap(AttributeThis(self).Document));
        foreach (string name in new[] { "value", "nodeValue", "textContent" })
            Getter(
                p,
                name,
                static (_, self, _) => AttributeThis(self).Value,
                (realm, self, arguments) =>
                {
                    DomAttribute attribute = AttributeThis(self);
                    JsValue value = Argument(arguments, 0);
                    attribute.Value = attribute.Owner is { } owner
                        ? CheckedAttribute(realm, owner, attribute.Name, value, "Attr", name)
                        : Text(realm, value);
                    return JsValue.Undefined;
                }
            );
        foreach (
            string name in new[] { "parentNode", "parentElement", "firstChild", "lastChild", "previousSibling", "nextSibling" }
        )
            Getter(p, name, static (_, self, _) => AttributeThis(self) is null ? JsValue.Undefined : JsValue.Null);
        Method(p, "hasChildNodes", 0, static (_, self, _) => AttributeThis(self) is null);
        AddAttributeMap();

        Getter(ElementPrototype, "attributes", static (_, self, _) => MapOf(ElementWrapper(self)).AsValue());
        Method(
            ElementPrototype,
            "getAttributeNode",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "getAttributeNode", "Element");
                return MapOf(ElementWrapper(self)).Named(Text(realm, arguments[0])) is { } found ? found.AsValue() : JsValue.Null;
            }
        );
        foreach (string name in new[] { "setAttributeNode", "setAttributeNodeNS" })
            Method(
                ElementPrototype,
                name,
                1,
                (realm, self, arguments) => MapOf(ElementWrapper(self)).Put(Given(arguments, name, "Element"), name, "Element")
            );
        Method(
            ElementPrototype,
            "removeAttributeNode",
            1,
            static (realm, self, arguments) =>
            {
                DomAttributeMap map = MapOf(ElementWrapper(self));
                DomAttribute attribute = Given(arguments, "removeAttributeNode", "Element");
                if (!ReferenceEquals(attribute.Owner, map.Element))
                    throw Of(realm)
                        .Error(
                            "NotFoundError",
                            "removeAttributeNode",
                            "Element",
                            "The node provided is owned by another element."
                        );
                return map.Remove(attribute.Name)!.AsValue();
            }
        );
        Method(
            DocumentPrototype,
            "createAttribute",
            1,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                RequireArguments(arguments, 1, "createAttribute", "Document");
                string name = Text(realm, arguments[0]);
                DomBindings dom = Of(realm);
                if (name.Length == 0 || name.AsSpan().ContainsAny(NotInAttributeNames))
                    throw dom.Error(
                        "InvalidCharacterError",
                        "createAttribute",
                        "Document",
                        $"The localName provided ('{Operations.Shortened(name)}') contains an invalid character."
                    );
                return new DomAttribute(dom._attributePrototype, AsciiLower(name), document).AsValue();
            }
        );
    }

    private void AddAttributeMap()
    {
        JsObject p = _attributeMapPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("NamedNodeMap", p, null, null);
        Getter(p, "length", static (_, self, _) => MapThis(self).Element.AttributeCount);
        Method(
            p,
            "item",
            1,
            static (realm, self, arguments) =>
            {
                DomAttributeMap map = MapThis(self);
                RequireArguments(arguments, 1, "item", "NamedNodeMap");
                uint index = (uint)Operations.ToInt32(Operations.ToNumber(realm, arguments[0]));
                return map.At(index) is { } found ? found.AsValue() : JsValue.Null;
            }
        );
        Method(
            p,
            "getNamedItem",
            1,
            static (realm, self, arguments) =>
            {
                DomAttributeMap map = MapThis(self);
                RequireArguments(arguments, 1, "getNamedItem", "NamedNodeMap");
                return map.Named(Text(realm, arguments[0])) is { } found ? found.AsValue() : JsValue.Null;
            }
        );
        Method(
            p,
            "getNamedItemNS",
            2,
            static (realm, self, arguments) =>
            {
                DomAttributeMap map = MapThis(self);
                return AttributeArgument(realm, arguments, "getNamedItemNS") is { } name && map.Named(name) is { } found
                    ? found.AsValue()
                    : JsValue.Null;
            }
        );
        foreach (string name in new[] { "setNamedItem", "setNamedItemNS" })
            Method(
                p,
                name,
                1,
                (_, self, arguments) => MapThis(self).Put(Given(arguments, name, "NamedNodeMap"), name, "NamedNodeMap")
            );
        Method(
            p,
            "removeNamedItem",
            1,
            static (realm, self, arguments) =>
            {
                DomAttributeMap map = MapThis(self);
                RequireArguments(arguments, 1, "removeNamedItem", "NamedNodeMap");
                string name = Text(realm, arguments[0]);
                return map.Remove(name)?.AsValue()
                    ?? throw Of(realm)
                        .Error(
                            "NotFoundError",
                            "removeNamedItem",
                            "NamedNodeMap",
                            $"No item with name '{Operations.Shortened(name)}' was found."
                        );
            }
        );
        p.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
    }

    private static DomAttribute AttributeThis(JsValue self) =>
        self.ObjectOrNull as DomAttribute ?? throw JsException.Type("Illegal invocation");

    private static DomAttributeMap MapThis(JsValue self) =>
        self.ObjectOrNull as DomAttributeMap ?? throw JsException.Type("Illegal invocation");

    private static DomAttribute Given(ReadOnlySpan<JsValue> arguments, string method, string type)
    {
        RequireArguments(arguments, 1, method, type);
        return arguments[0].ObjectOrNull as DomAttribute
            ?? throw JsException.Type($"Failed to execute '{method}' on '{type}': parameter 1 is not of type 'Attr'.");
    }

    internal JsValue AttributeNode(HtmlElement element, HtmlAttribute attribute) =>
        MapOf((DomNode)Wrap(element).AsObject).Node(attribute).AsValue();

    private static DomAttributeMap MapOf(DomNode node) =>
        node.AttributeMap ??= new DomAttributeMap(node.Dom._attributeMapPrototype, node.Dom._attributePrototype, node);
}

/// <summary>An attribute as a node. It reads the element it is on, and keeps the last value once it is on none.</summary>
internal sealed class DomAttribute(JsObject prototype, string name, HtmlDocument document) : JsObject(prototype)
{
    private string _value = "";

    public string Name => name;

    public HtmlDocument Document => document;

    public HtmlElement? Owner { get; private set; }

    // As the parser writes it, an attribute of a namespace is one of its prefix.
    public string? Prefix =>
        name.IndexOf(':') is > 0 and var colon && name[..colon] is "xlink" or "xml" or "xmlns" ? name[..name.IndexOf(':')] : null;

    public string LocalName => Prefix is { } prefix ? name[(prefix.Length + 1)..] : name;

    public string? Namespace =>
        Prefix switch
        {
            "xlink" => DomBindings.XlinkNamespace,
            "xml" => "http://www.w3.org/XML/1998/namespace",
            "xmlns" => "http://www.w3.org/2000/xmlns/",
            _ => name == "xmlns" ? "http://www.w3.org/2000/xmlns/" : null,
        };

    public string Value
    {
        get => Owner?.GetAttributeValue(name) is { } now ? _value = now : _value;
        set
        {
            Heap.Allocate(Heap.StringBytes(value.Length));
            _value = value;
            if (Owner is { } owner)
                DomBindings.SetAttribute(owner, name, value);
        }
    }

    public void PutOn(HtmlElement element) => Owner = element;

    public void Leave(string? last = null)
    {
        _value = last ?? Value;
        Owner = null;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.VisitReference(name);
        tracer.VisitReference(_value);
        DomBindings.TraceTree(tracer, Owner ?? (HtmlNode)document);
    }
}

/// <summary>An element's attributes by number and by name (NamedNodeMap), each the same object as long as it is there.</summary>
internal sealed class DomAttributeMap(JsObject prototype, JsObject attributePrototype, DomNode node) : JsObject(prototype)
{
    private readonly Dictionary<string, DomAttribute> _known = new(StringComparer.OrdinalIgnoreCase);

    public HtmlElement Element => (HtmlElement)node.Node;

    public override bool MayHaveIndices => true;

    public DomAttribute? At(uint index)
    {
        if (index >= Element.AttributeCount)
            return null;
        return Node(Element.AttributeAt((int)index));
    }

    public DomAttribute? Named(string name) => Element.GetAttributeNode(name) is { } attribute ? Node(attribute) : null;

    public DomAttribute Node(HtmlAttribute attribute)
    {
        if (_known.TryGetValue(attribute.Name, out DomAttribute? known) && ReferenceEquals(known.Owner, Element))
            return known;
        Heap.Allocate(4 * Heap.ValueBytes);
        known = new DomAttribute(attributePrototype, DomMarkup.NameOf(Element, attribute), node.Dom.Document);
        known.PutOn(Element);
        return _known[attribute.Name] = known;
    }

    // The attribute that was there under the name, or null.
    public JsValue Put(DomAttribute given, string method, string type)
    {
        if (ReferenceEquals(given.Owner, Element))
            return given.AsValue();
        if (given.Owner is not null)
            throw node.Dom.Error(
                "InUseAttributeError",
                method,
                type,
                "The node provided is an attribute node that is already an attribute of another Element; attribute nodes must be explicitly cloned."
            );
        string value = DomBindings.CheckedAttribute(
            node.Dom.Realm,
            Element,
            given.Name,
            given.Value,
            type,
            method,
            isMethod: true
        );
        // The page's default policy is a script, which can put the attribute anywhere.
        if (given.Owner is not null)
            return Put(given, method, type);
        given.Value = value;
        DomAttribute? before = Named(given.Name);
        before?.Leave();
        DomBindings.SetAttribute(Element, given.Name, value);
        given.PutOn(Element);
        _known[given.Name] = given;
        return before?.AsValue() ?? JsValue.Null;
    }

    public DomAttribute? Remove(string name)
    {
        if (Named(name) is not { } found)
            return null;
        found.Leave();
        _known.Remove(name);
        DomBindings.RemoveAttribute(Element, name);
        return found;
    }

    // Called when the attribute goes in any other way.
    public void Gone(string name, string? last)
    {
        if (_known.Remove(name, out DomAttribute? known) && ReferenceEquals(known.Owner, Element))
            known.Leave(last);
    }

    private DomAttribute? Found(in PropertyKey key) =>
        key.TryGetIndex(out uint index) ? At(index)
        : key.IsSymbol || Prototype?.HasProperty(key) == true ? null
        : Named(key.Name);

    public override bool TryGetOwnProperty(in PropertyKey key, out PropertyDescriptor descriptor)
    {
        if (base.TryGetOwnProperty(key, out descriptor))
            return true;
        if (Found(key) is not { } attribute)
            return false;
        descriptor = PropertyDescriptor.Data(
            attribute.AsValue(),
            key.TryGetIndex(out _) ? PropertyFlags.Enumerable | PropertyFlags.Configurable : PropertyFlags.Configurable
        );
        return true;
    }

    public override bool DefineOwnProperty(in PropertyKey key, in PropertyDescriptor descriptor) =>
        !key.TryGetIndex(out _) && base.DefineOwnProperty(key, descriptor);

    public override bool Delete(in PropertyKey key) =>
        key.TryGetIndex(out uint index) ? index >= Element.AttributeCount : base.Delete(key);

    public override void CollectOwnKeys(List<PropertyKey> keys)
    {
        Heap.Step(Element.AttributeCount);
        OrderKeys(
            keys,
            Enumerable.Range(0, Element.AttributeCount).Select(static i => (uint)i),
            [
                .. Element
                    .Attributes.Select(attribute => DomMarkup.NameOf(Element, attribute))
                    .Where(name => !base.TryGetOwnProperty(name, out _) && Prototype?.HasProperty(name) != true),
            ]
        );
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(node);
        foreach ((_, DomAttribute known) in _known)
        {
            tracer.Add(4 * Heap.ValueBytes);
            tracer.Visit(known);
        }
    }
}
