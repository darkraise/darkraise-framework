using Darkraise.Imaging.Svg;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Web.Bindings;

// The documents scripts make: DOMParser, document.implementation and the document of an XMLHttpRequest, and XMLSerializer
// (HTML §8.5, DOM §4.5.1). Nothing in such a document is loaded, runs or is shown until it is put into the page.
internal sealed partial class DomBindings
{
    private JsObject _xmlDocumentPrototype = null!;
    private JsObject _implementationPrototype = null!;

    private static bool IsXml(HtmlNode node) => (node as HtmlDocument ?? node.OwnerDocument)?.Inert is { IsHtml: false };

    private void AddInertDocuments()
    {
        JsObject parser = new(Realm.ObjectPrototype);
        Interface("DOMParser", parser, null, (_, _, newTarget) => new JsObject(Realm.PrototypeFor(newTarget, parser)).AsValue());
        Method(
            parser,
            "parseFromString",
            2,
            static (realm, _, arguments) =>
            {
                RequireArguments(arguments, 2, "parseFromString", "DOMParser");
                DomBindings dom = Of(realm);
                string markup = Checked(realm, arguments[0], TrustedKind.Html, "DOMParser", "parseFromString", isMethod: true);
                string type = Text(realm, arguments[1]);
                if (!IsDocumentType(type))
                    throw JsException.Type(
                        $"Failed to execute 'parseFromString' on 'DOMParser': The provided value '{RuntimeIssues.Cut(type)}' is not a valid enum value of type SupportedType."
                    );
                return dom.Wrap(dom.ParseDocument(markup, new InertDocument(type, dom.Href())));
            }
        );

        JsObject serializer = new(Realm.ObjectPrototype);
        Interface(
            "XMLSerializer",
            serializer,
            null,
            (_, _, newTarget) => new JsObject(Realm.PrototypeFor(newTarget, serializer)).AsValue()
        );
        Method(
            serializer,
            "serializeToString",
            1,
            static (_, _, arguments) => XmlMarkup.Outer(NodeArgument(arguments, 0, "serializeToString", "XMLSerializer"))
        );
        AddImplementation();
    }

    private void AddImplementation()
    {
        _xmlDocumentPrototype = new JsObject(DocumentPrototype);
        Interface("XMLDocument", _xmlDocumentPrototype, DocumentPrototype.Get("constructor").AsObject, null);
        JsObject p = _implementationPrototype = new JsObject(Realm.ObjectPrototype);
        Interface("DOMImplementation", p, null, null);
        Getter(
            DocumentPrototype,
            "implementation",
            static (realm, self, _) =>
            {
                DocumentThis(self);
                DomNode document = This(self);
                return (
                    document.Implementation ??= new DomImplementation(Of(realm)._implementationPrototype, document)
                ).AsValue();
            }
        );
        Method(p, "hasFeature", 0, static (_, _, _) => true);
        Method(
            p,
            "createHTMLDocument",
            0,
            static (realm, self, arguments) =>
            {
                Receiver<DomImplementation>(self);
                JsValue title = Argument(arguments, 0);
                return Of(realm).NewHtmlDocument(title.IsUndefined ? null : Text(realm, title));
            }
        );
        Method(
            p,
            "createDocumentType",
            3,
            static (realm, self, arguments) =>
            {
                HtmlDocument owner = (HtmlDocument)Receiver<DomImplementation>(self).Document.Node;
                RequireArguments(arguments, 3, "createDocumentType", "DOMImplementation");
                HtmlDocumentType type = owner.CreateDocumentType(
                    Text(realm, arguments[0]),
                    Text(realm, arguments[1]),
                    Text(realm, arguments[2])
                );
                Heap.Allocate(SizeOf(type));
                return Of(realm).Wrap(type);
            }
        );
        Method(
            p,
            "createDocument",
            2,
            static (realm, self, arguments) =>
            {
                Receiver<DomImplementation>(self);
                RequireArguments(arguments, 2, "createDocument", "DOMImplementation");
                DomBindings dom = Of(realm);
                string? space = NamespaceArgument(realm, arguments[0]);
                string name = arguments[1].IsNull ? "" : Text(realm, arguments[1]);
                HtmlNode? type =
                    arguments.Length > 2 ? NullableNodeArgument(arguments, 2, "createDocument", "DOMImplementation") : null;
                if (type is not (null or HtmlDocumentType))
                    throw JsException.Type(
                        "Failed to execute 'createDocument' on 'DOMImplementation': parameter 3 is not of type 'DocumentType'."
                    );
                string media = space switch
                {
                    HtmlNamespace => "application/xhtml+xml",
                    SvgDocument.Namespace => "image/svg+xml",
                    _ => "application/xml",
                };
                var document = new HtmlDocument { Inert = new InertDocument(media, "about:blank") };
                if (type is not null)
                {
                    type.ParentNode?.RemoveChild(type);
                    document.AppendChild(type);
                }
                if (name.Length > 0)
                {
                    dom.QualifiedName(space, name, "createDocument", "Document");
                    document.AppendChild(ElementIn(document, space, name));
                }
                return dom.Wrap(dom.Inert(document));
            }
        );
    }

    private static bool IsDocumentType(string type) =>
        type is "text/html" or "text/xml" or "application/xml" or "application/xhtml+xml" or "image/svg+xml";

    /// <summary>A media type without its parameters, in lower case.</summary>
    internal static string EssenceOf(string type)
    {
        int end = type.IndexOf(';');
        return (end < 0 ? type : type[..end]).Trim().ToLowerInvariant();
    }

    /// <summary>Makes the document of markup a script holds or was sent.</summary>
    internal HtmlDocument ParseDocument(string markup, InertDocument kind) => ParseDocument(markup, kind, out _);

    /// <summary>The same, which tells whether the markup was that of one whole document.</summary>
    internal HtmlDocument ParseDocument(string markup, InertDocument kind, out bool isWhole)
    {
        isWhole = true;
        HtmlDocument document = kind.IsHtml
            ? Parsed(
                markup,
                runsScripts: false,
                (options, token) => HtmlParser.Parse(markup, options, token),
                static made => made.LimitsHit
            )
            : XmlDocumentReader.Read(markup, kind, out isWhole);
        document.Inert = kind;
        return Inert(document, isCounted: !kind.IsHtml);
    }

    private JsValue NewHtmlDocument(string? title)
    {
        var document = new HtmlDocument { Inert = new InertDocument("text/html", "about:blank") };
        document.AppendChild(document.CreateDocumentType());
        HtmlElement html = document.CreateElement("html");
        HtmlElement head = document.CreateElement("head");
        if (title is not null)
        {
            HtmlElement named = document.CreateElement("title");
            named.AppendChild(document.CreateTextNode(title));
            head.AppendChild(named);
        }
        html.AppendChild(head);
        html.AppendChild(document.CreateElement("body"));
        document.AppendChild(html);
        return Wrap(Inert(document));
    }

    // What the page's templates hold belongs to a document of its own (HTML §4.12.3): the changes in it are the page's, yet
    // nothing there is loaded or runs until it is put into the page.
    private void TakeTemplates(HtmlDocument document)
    {
        var contents = new HtmlDocument
        {
            Inert = new InertDocument("text/html", "about:blank"),
            MutationObserver = new Mutations(this, null),
        };
        Heap.Allocate(SizeOf(contents));
        document.ContentsDocument = contents;
        foreach (HtmlElement element in FlatTree.ComposedDescendants(document).OfType<HtmlElement>())
        {
            element.CreatedTemplateContent?.SetOwnerDocument(contents);
            if (element.MayBeCustom)
                RememberUndefined(element);
        }
    }

    // Counts a new document, whose changes scripts hear of from now on.
    private HtmlDocument Inert(HtmlDocument document, bool isCounted = false)
    {
        if (!isCounted)
            Heap.Allocate(SubtreeSize(document));
        document.MutationObserver = new InertMutations(this);
        return document;
    }

    /// <summary>Makes an element of a namespace by its qualified name.</summary>
    internal static HtmlElement ElementIn(HtmlDocument document, string? space, string name)
    {
        HtmlElement element = space is HtmlNamespace or SvgDocument.Namespace
            ? document.CreateElement(name[(name.IndexOf(':') + 1)..])
            : HtmlElement.InNamespace(new ForeignName(space, name));
        element.SetOwnerDocument(document);
        element.IsSvg = space == SvgDocument.Namespace;
        return element;
    }

    // Of an XML document's createElement, for which the whole text is the name: it has no prefix.
    private static HtmlElement NamedElement(HtmlDocument document, bool isHtml, string name)
    {
        if (isHtml)
            return document.CreateElement(name);
        HtmlElement element = HtmlElement.InNamespace(new ForeignName(null, name) { HasNoPrefix = true });
        element.SetOwnerDocument(document);
        return element;
    }

    // What a node goes into may be of another document, which custom elements are told of between leaving and coming.
    private void AdoptInto(HtmlNode parent, HtmlNode node)
    {
        if (
            (parent as HtmlDocument ?? parent.OwnerDocument) is not { } document
            || ReferenceEquals(node.OwnerDocument, document)
            || _definitions.Count == 0 && ReferenceEquals(HomeOf(node), this)
        )
            return;
        Detach(node);
        // A fragment gives its children away and stays where it is.
        if (node is HtmlDocumentFragment)
            foreach (HtmlNode child in node.ChildNodes)
                Adopt(child, document);
        else
            Adopt(node, document);
    }

    // Moves a node without a parent to another document.
    private void Adopt(HtmlNode node, HtmlDocument document)
    {
        if (ReferenceEquals(node.OwnerDocument, document) || node is HtmlDocumentFragment { IsTemplateContent: true })
            return;
        HtmlDocument? old = node.OwnerDocument;
        DomBindings from = HomeOf(node);
        foreach (HtmlNode _ in Walk(node)) { }
        if (!ReferenceEquals(from, this))
            TakeHome(node);
        node.SetOwnerDocument(document);
        if (old is null || _definitions.Count == 0 && ReferenceEquals(from, this))
            return;
        foreach (HtmlElement element in FlatTree.ComposedDescendants(node).OfType<HtmlElement>())
            if (DefinitionOf(element) is { Adopted: { } adopted })
                Enqueue(element, adopted, Wrap(old), Wrap(document));
    }

    // What changes in such a document concerns scripts alone: their live lists, observers and ranges.
    private sealed class InertMutations(DomBindings dom) : IHtmlMutationObserver, IDomObserver
    {
        public DomBindings Dom => dom;

        public void ChildInserted(HtmlNode parent, HtmlNode child)
        {
            dom.TreeChanged(child);
            dom.TellInserted(parent, child);
            if (dom.SelectOfOptions(parent, child) is { } field)
                field.OptionsCame((HtmlElement)child);
            foreach (HtmlElement element in Elements(child).Prepend(child).OfType<HtmlElement>())
                if (element.GetAttributeValue("style") is { } style)
                    ChargeStyle(style);
        }

        public void ChildRemoved(HtmlNode parent, HtmlNode child, HtmlNode? previous)
        {
            dom.TreeChanged(child);
            dom.TellRemoved(parent, child, previous);
            dom.RangesLeave(parent, child, previous);
            dom.IteratorsLeave(parent, child, previous);
            if (dom.SelectOfOptions(parent, child) is { } field)
                field.OptionsLeft((HtmlElement)child);
        }

        public void AttributeChanged(HtmlElement element, string name, string? oldValue)
        {
            dom.AttributeChanged(element, name, oldValue, element.GetAttributeValue(name));
            dom.TellAttribute(element, name, oldValue);
            if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                dom.HandlerAttributeChanged(element, name);
        }

        public void CharacterDataChanged(HtmlNode node, string? oldValue)
        {
            dom.TellCharacters(node, oldValue);
            if (node is HtmlTextNode text && !ReferenceEquals(text, dom._joined))
                dom.MoveRanges(end => TextSelection.AfterChange(end, text, dom._edit));
        }
    }
}

/// <summary>A document's <c>implementation</c>.</summary>
internal sealed class DomImplementation(JsObject prototype, DomNode document) : JsObject(prototype)
{
    public DomNode Document { get; } = document;

    internal override void Trace(HeapTracer tracer)
    {
        base.Trace(tracer);
        tracer.Visit(Document);
    }
}
