using System.Diagnostics.CodeAnalysis;
using System.Xml;
using System.Xml.XPath;
using System.Xml.Xsl;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>An XPath expression a script made.</summary>
internal sealed class DomXPath : JsObject
{
    public DomXPath(JsObject prototype, int length, JsObject? resolver)
        : base(prototype)
    {
        Bytes = 2048 + 64L * length;
        Resolver = resolver;
        Heap.Allocate(Bytes);
    }

    // About what the tree of an expression takes, that of an evaluation too.
    public long Bytes { get; }

    public JsObject? Resolver { get; }

    public XPathExpression Expression { get; set; } = null!;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Add(Bytes);
        tracer.Visit(Resolver);
    }
}

/// <summary>What an expression found: a value, or nodes in the document's order.</summary>
internal sealed class DomXPathResult(JsObject prototype, int type, JsValue value, JsValue[] nodes, long changes)
    : JsObject(prototype)
{
    private int _next;

    public int Type => type;

    public JsValue Value => value;

    public DomXPathResult Of(int kind, string what) =>
        type == kind ? this : throw JsException.Type($"The result type is not {what}.");

    public JsValue Single() =>
        type is 8 or 9
            ? nodes.Length > 0
                ? nodes[0]
                : JsValue.Null
            : throw JsException.Type("The result type is not a single node.");

    public JsValue[] Snapshot() => type is 6 or 7 ? nodes : throw JsException.Type("The result type is not a snapshot.");

    public bool IsPast(DomBindings dom) => type is 4 or 5 && dom.Changes != changes;

    public JsValue Next(DomBindings dom)
    {
        if (type is not (4 or 5))
            throw JsException.Type("The result type is not an iterator.");
        if (IsPast(dom))
            throw dom.Error(
                "InvalidStateError",
                "iterateNext",
                "XPathResult",
                "The document has mutated since the result was returned."
            );
        return _next < nodes.Length ? nodes[_next++] : JsValue.Null;
    }

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(value);
        tracer.Add((long)nodes.Length * Heap.ValueBytes);
        foreach (ref readonly JsValue node in nodes.AsSpan())
            tracer.Visit(node);
    }
}

/// <summary>The namespaces a script's resolver gives for the prefixes of an expression.</summary>
internal sealed class XPathNames(Realm realm, JsObject? resolver) : XsltContext(new NameTable())
{
    public override bool Whitespace => true;

    public override string LookupNamespace(string prefix)
    {
        if (prefix.Length == 0)
            return "";
        JsFunction? ask = resolver as JsFunction ?? resolver?.Get("lookupNamespaceURI").ObjectOrNull as JsFunction;
        JsValue answer = ask?.CallHeld(resolver!.AsValue(), [prefix]) ?? JsValue.Null;
        return answer.IsNullish
            ? throw realm.DomException("NamespaceError", $"The prefix '{Operations.Shortened(prefix)}' stands for no namespace.")
            : DomBindings.Text(realm, answer);
    }

    public override int CompareDocument(string baseUri, string nextbaseUri) => 0;

    public override bool PreserveWhitespace(XPathNavigator node) => true;

    public override IXsltContextFunction ResolveFunction(string prefix, string name, XPathResultType[] ArgTypes) =>
        prefix == XPathTexts.Prefix
            ? XPathTexts.Of(name, ArgTypes.Length)
            : throw new XPathException("An expression calls XPath's own functions only.");

    public override IXsltContextVariable ResolveVariable(string prefix, string name) =>
        throw new XPathException("An expression has no variables.");
}

/// <summary>The tree of a document as XPath sees it: elements, their attributes, texts and comments.</summary>
internal sealed class DomNavigator(HtmlNode node) : XPathNavigator
{
    private static readonly NameTable s_names = new();

    private HtmlNode _node = node;
    private int _attribute = -1;

    private HtmlAttribute? Attribute => _attribute >= 0 && _node is HtmlElement element ? element.AttributeAt(_attribute) : null;

    /// <summary>The node it is at, as scripts have it.</summary>
    public JsValue NodeOf(DomBindings dom) =>
        Attribute is { } attribute ? dom.AttributeNode((HtmlElement)_node, attribute) : dom.Wrap(_node);

    // XPath compares names by their text here, and the table is shared by every page, so nothing is put in it.
    public override XmlNameTable NameTable => s_names;

    public override XPathNodeType NodeType =>
        _attribute >= 0
            ? XPathNodeType.Attribute
            : _node switch
            {
                HtmlElement => XPathNodeType.Element,
                HtmlTextNode => XPathNodeType.Text,
                HtmlComment => XPathNodeType.Comment,
                _ => XPathNodeType.Root,
            };

    public override string LocalName =>
        Attribute is { } attribute ? attribute.Name[(attribute.Name.IndexOf(':') + 1)..]
        : _node is HtmlElement element ? DomBindings.LocalNameOf(element)
        : "";

    // An attribute of HTML has a colon in its name and no prefix, which its whole name still shows.
    public override string Name =>
        Attribute is { } attribute ? attribute.Name
        : _node is HtmlElement element ? DomMarkup.NameOf(element)
        : "";

    public override string Prefix => "";

    // An expression names HTML's elements without a prefix.
    public override string NamespaceURI =>
        _attribute < 0
        && _node is HtmlElement element
        && DomBindings.NamespaceOf(element) is { } space
        && space != DomBindings.HtmlNamespace
            ? space
            : "";

    public override string BaseURI => "";

    public override bool IsEmptyElement => _attribute < 0 && _node.FirstChild is null;

    public override string Value
    {
        get
        {
            // Two sets of nodes are compared value by value.
            Heap.Step();
            string text = Attribute is { } attribute ? attribute.Value : DomBindings.ContentText(_node);
            Heap.StepText(text.Length);
            return text;
        }
    }

    public override XPathNavigator Clone()
    {
        Heap.Step();
        // An evaluation keeps lists of them.
        Heap.Allocate(56);
        return new DomNavigator(_node) { _attribute = _attribute };
    }

    public override bool IsSamePosition(XPathNavigator other)
    {
        Heap.Step();
        return other is DomNavigator at && ReferenceEquals(at._node, _node) && at._attribute == _attribute;
    }

    public override bool MoveTo(XPathNavigator other)
    {
        Heap.Step();
        if (other is not DomNavigator at)
            return false;
        (_node, _attribute) = (at._node, at._attribute);
        return true;
    }

    private bool Go([NotNullWhen(true)] HtmlNode? node, bool isForward = true)
    {
        Heap.Step();
        // XPath has no document types.
        while (node is HtmlDocumentType)
            node = isForward ? node.NextSibling : node.PreviousSibling;
        if (node is null || _attribute >= 0)
            return false;
        _node = node;
        return true;
    }

    public override bool MoveToFirstChild() => Go(_node.FirstChild);

    public override bool MoveToNext() => Go(_node.NextSibling);

    public override bool MoveToPrevious() => Go(_node.PreviousSibling, isForward: false);

    public override bool MoveToParent()
    {
        if (_attribute < 0)
            return Go(_node.ParentNode);
        Heap.Step();
        _attribute = -1;
        return true;
    }

    public override void MoveToRoot()
    {
        _attribute = -1;
        _node = DomBindings.RootOf(_node);
    }

    public override bool MoveToFirstAttribute() => MoveToAttribute(0, isInside: _attribute < 0);

    public override bool MoveToNextAttribute() => MoveToAttribute(_attribute + 1, isInside: _attribute >= 0);

    private bool MoveToAttribute(int index, bool isInside)
    {
        Heap.Step();
        if (!isInside || _node is not HtmlElement element || index >= element.AttributeCount)
            return false;
        _attribute = index;
        return true;
    }

    public override bool MoveToFirstNamespace(XPathNamespaceScope namespaceScope) => false;

    public override bool MoveToNextNamespace(XPathNamespaceScope namespaceScope) => false;

    public override bool MoveToId(string id) => false;
}
