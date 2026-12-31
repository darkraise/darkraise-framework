using Darkraise.Imaging.Svg;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Document's members of the DOM surface.
internal sealed partial class DomBindings
{
    // "loading" while the classic scripts run, "interactive" while the deferred ones do, then "complete".
    public string ReadyState { get; private set; } = "loading";

    public void SetReady(string state)
    {
        ReadyState = state;
        if (state == "interactive")
            _times.Interactive = Time;
        if (IsRunnable)
            Fire(Document, EventInterface.Event, "readystatechange", bubbles: false, cancelable: false);
    }

    // How long the scripts of a page that goes may hold up the next one before the rest of them is not asked any more.
    private static readonly TimeSpan LeavingTime = TimeSpan.FromMilliseconds(250);

    private bool _isHidden;

    /// <summary>Tells the scripts that the page goes, in HTML's order (§7.5.10). One that takes too long ends the telling.</summary>
    public void PageHides()
    {
        TimeSpan until = Page.Now + LeavingTime;
        Fire(null, EventInterface.PageTransition, "pagehide", bubbles: false, cancelable: false);
        _isHidden = true;
        if (Page.Now < until)
            Fire(Document, EventInterface.Event, "visibilitychange", bubbles: true, cancelable: false);
        if (Page.Now < until)
            Fire(null, EventInterface.Event, "unload", bubbles: false, cancelable: false);
    }

    /// <summary>Asks the scripts whether the page may go; true when one of them wants the user to be asked.</summary>
    public bool AsksToStay()
    {
        if (!Hears(null, "beforeunload"))
            return false;
        DomEvent e = Make(EventInterface.BeforeUnload, "beforeunload", bubbles: false, cancelable: true, trusted: true);
        Dispatch(e, null);
        return e.IsCanceled || e.Values[^1].ToString().Length > 0;
    }

    // The script element whose script runs, or null.
    public HtmlElement? CurrentScript { get; set; }

    private static HtmlDocument DocumentThis(JsValue self) =>
        (self.ObjectOrNull as DomNode)?.Node as HtmlDocument ?? throw JsException.Type("Illegal invocation");

    private static bool IsInert(JsValue self) => DocumentThis(self).Inert is not null;

    private void AddDocument()
    {
        JsObject p = DocumentPrototype;
        Getter(p, "documentElement", static (realm, self, _) => Of(realm).Wrap(DocumentThis(self).DocumentElement));
        Getter(p, "head", static (realm, self, _) => Of(realm).Wrap(HeadOf(DocumentThis(self))));
        Getter(p, "body", static (realm, self, _) => Of(realm).Wrap(BodyOf(DocumentThis(self))));
        Getter(p, "doctype", static (realm, self, _) => Of(realm).Wrap(DocumentThis(self).DocumentType));
        Getter(p, "title", static (_, self, _) => Title(DocumentThis(self)), SetTitle);
        Getter(p, "readyState", static (realm, self, _) => IsInert(self) ? "complete" : Of(realm).ReadyState);
        Getter(p, "visibilityState", static (realm, self, _) => IsInert(self) || Of(realm)._isHidden ? "hidden" : "visible");
        Getter(p, "hidden", static (realm, self, _) => IsInert(self) || Of(realm)._isHidden);
        Getter(
            p,
            "activeElement",
            static (realm, self, _) =>
            {
                HtmlDocument document = DocumentThis(self);
                DomBindings dom = Of(realm);
                return document.Inert is null && dom.Page.FocusedElement is { } focused
                    ? dom.Wrap(Retarget(focused, document))
                    : dom.Wrap(BodyOf(document) ?? document.DocumentElement);
            }
        );
        Getter(p, "currentScript", static (realm, self, _) => IsInert(self) ? JsValue.Null : CurrentIn(Of(realm)));
        Getter(p, "defaultView", static (realm, self, _) => IsInert(self) ? JsValue.Null : realm.GlobalObject.AsValue());
        Getter(p, "URL", static (realm, self, _) => DocumentThis(self).Inert?.Address ?? Of(realm).Href());
        Getter(p, "documentURI", static (realm, self, _) => DocumentThis(self).Inert?.Address ?? Of(realm).Href());
        Getter(p, "referrer", static (realm, self, _) => IsInert(self) ? "" : Of(realm).Page.Identity.Referrer);
        // What is set changes nothing: pages of two hosts never reach each other's scripts.
        Getter(
            p,
            "domain",
            static (realm, self, _) => IsInert(self) ? "" : Of(realm).Page.Identity.Origin.Host,
            static (_, _, _) => JsValue.Undefined
        );
        // A file has no cookies: one that is set is dropped, as in Chrome.
        Getter(
            p,
            "cookie",
            static (realm, self, _) =>
            {
                if (IsInert(self))
                    return "";
                Of(realm).RequireOrigin("Failed to read the 'cookie' property from 'Document': ");
                string cookies = Of(realm).Page.Cookies;
                Heap.Allocate(Heap.StringBytes(cookies.Length));
                return cookies;
            },
            static (realm, self, arguments) =>
            {
                if (IsInert(self))
                    return JsValue.Undefined;
                Of(realm).RequireOrigin("Failed to set the 'cookie' property on 'Document': ");
                string cookie = Text(realm, Argument(arguments, 0));
                Heap.StepText(cookie.Length);
                Of(realm).Page.SetCookie(cookie);
                return JsValue.Undefined;
            }
        );
        foreach (string name in new[] { "characterSet", "charset", "inputEncoding" })
            Getter(p, name, static (realm, self, _) => IsInert(self) ? "UTF-8" : Of(realm).Page.Charset);
        Getter(p, "contentType", static (realm, self, _) => DocumentThis(self).Inert?.ContentType ?? Of(realm).Page.ContentType);
        Getter(p, "compatMode", static (_, self, _) => DocumentThis(self).DocumentType is null ? "BackCompat" : "CSS1Compat");
        Getter(p, "scrollingElement", static (realm, self, _) => Of(realm).Wrap(DocumentThis(self).DocumentElement));
        AddAbsentFeatures(p);
        DocumentList("forms", static e => e.LocalName == "form", static dom => dom.ElementVersion);
        DocumentList("images", static e => e.LocalName == "img", static dom => dom.ElementVersion);
        DocumentList("scripts", static e => e is { LocalName: "script", IsSvg: false }, static dom => dom.ElementVersion);
        DocumentList(
            "links",
            static e => e is { LocalName: "a" or "area", IsSvg: false } && e.HasAttribute("href"),
            static dom => dom._changes
        );
        Getter(
            p,
            "location",
            static (realm, self, _) => IsInert(self) ? JsValue.Null : realm.GlobalObject.Get("location"),
            static (realm, self, arguments) => IsInert(self) ? JsValue.Undefined : Navigate(realm, self, arguments)
        );
        Method(
            p,
            "getElementById",
            1,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                RequireArguments(arguments, 1, "getElementById", "Document");
                string id = Text(realm, arguments[0]);
                return id.Length == 0 ? JsValue.Null : Of(realm).Wrap(ById(document, id));
            }
        );
        Method(
            FragmentPrototype,
            "getElementById",
            1,
            static (realm, self, arguments) =>
            {
                if ((self.ObjectOrNull as DomNode)?.Node is not HtmlDocumentFragment fragment)
                    throw JsException.Type("Illegal invocation");
                RequireArguments(arguments, 1, "getElementById", "DocumentFragment");
                string id = Text(realm, arguments[0]);
                return id.Length == 0
                    ? JsValue.Null
                    : Of(realm).Wrap(Elements(fragment).FirstOrDefault(element => element.GetAttributeValue("id") == id));
            }
        );
        Method(
            p,
            "createElement",
            1,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                RequireArguments(arguments, 1, "createElement", "Document");
                string name = Text(realm, arguments[0]);
                if (!IsValidName(name))
                    throw Of(realm)
                        .Error(
                            "InvalidCharacterError",
                            "createElement",
                            "Document",
                            $"The tag name provided ('{name}') is not a valid name."
                        );
                return document.Inert is { IsHtml: false } kind
                    ? Of(realm).Made(NamedElement(document, isHtml: kind.ContentType == "application/xhtml+xml", name))
                    : Of(realm).NewElement(document, AsciiLower(name), Argument(arguments, 1));
            }
        );
        Method(
            p,
            "createElementNS",
            2,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                RequireArguments(arguments, 2, "createElementNS", "Document");
                string? space = NamespaceArgument(realm, arguments[0]);
                string name = Text(realm, arguments[1]);
                Of(realm).QualifiedName(space, name, "createElementNS", "Document");
                return space == HtmlNamespace
                    ? Of(realm).NewElement(document, name[(name.IndexOf(':') + 1)..], Argument(arguments, 2))
                    : Of(realm).Made(ElementIn(document, space, name));
            }
        );
        Method(
            p,
            "createTextNode",
            1,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                RequireArguments(arguments, 1, "createTextNode", "Document");
                DomBindings dom = Of(realm);
                HtmlTextNode text = dom.NewText(Text(realm, arguments[0]));
                text.SetOwnerDocument(document);
                return dom.Wrap(text);
            }
        );
        Method(
            p,
            "createComment",
            1,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                RequireArguments(arguments, 1, "createComment", "Document");
                HtmlComment comment = document.CreateComment(Text(realm, arguments[0]));
                Heap.Allocate(SizeOf(comment));
                return Of(realm).Wrap(comment);
            }
        );
        Method(
            p,
            "createDocumentFragment",
            0,
            static (realm, self, _) =>
            {
                HtmlDocument document = DocumentThis(self);
                var fragment = new HtmlDocumentFragment(document);
                Heap.Allocate(SizeOf(fragment));
                return Of(realm).Wrap(fragment);
            }
        );
        Method(
            p,
            "getElementsByTagName",
            1,
            static (realm, self, arguments) => Of(realm).ByTagName(DocumentThis(self), arguments, "Document")
        );
        Method(
            p,
            "getElementsByTagNameNS",
            2,
            static (realm, self, arguments) => Of(realm).ByTagNameNS(DocumentThis(self), arguments, "Document")
        );
        Method(
            p,
            "getElementsByClassName",
            1,
            static (realm, self, arguments) => Of(realm).ByClassName(DocumentThis(self), arguments, "Document")
        );
        Method(
            p,
            "getElementsByName",
            1,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                RequireArguments(arguments, 1, "getElementsByName", "Document");
                string name = Text(realm, arguments[0]);
                DomBindings dom = Of(realm);
                return DomList
                    .Live(
                        dom.NodeListPrototype,
                        dom,
                        document,
                        root => Collect(root, e => NamespaceOf(e) == HtmlNamespace && e.GetAttributeValue("name") == name),
                        () => dom.NameVersion
                    )
                    .AsValue();
            }
        );
        Method(
            p,
            "importNode",
            1,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                HtmlNode node = NodeArgument(arguments, 0, "importNode", "Document");
                if (node is HtmlDocument)
                    throw Of(realm)
                        .Error(
                            "NotSupportedError",
                            "importNode",
                            "Document",
                            "The node provided is a document, which may not be imported."
                        );
                return Of(realm).Copy(node, Operations.ToBoolean(Argument(arguments, 1)), document);
            }
        );
        Method(
            p,
            "adoptNode",
            1,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                HtmlNode node = NodeArgument(arguments, 0, "adoptNode", "Document");
                if (node is HtmlDocument)
                    throw Of(realm)
                        .Error(
                            "NotSupportedError",
                            "adoptNode",
                            "Document",
                            "The node provided is of type '#document', which may not be adopted."
                        );
                if (node is HtmlShadowRoot)
                    throw Of(realm)
                        .Error(
                            "HierarchyRequestError",
                            "adoptNode",
                            "Document",
                            "The node provided is a shadow root, which may not be adopted."
                        );
                node.ParentNode?.RemoveChild(node);
                Of(realm).Adopt(node, document);
                return arguments[0];
            }
        );
        // The host does not say whether its window is in front: the page is taken to be, as visibilityState has it.
        Method(p, "hasFocus", 0, static (_, self, _) => !IsInert(self));
    }

    // A script in a shadow tree is not told: its tree may be closed.
    private static JsValue CurrentIn(DomBindings dom) =>
        dom.CurrentScript is { } script && IsInDocument(script) ? dom.Wrap(script) : JsValue.Null;

    // A live list of the document, the same object each time.
    private void DocumentList(string name, Func<HtmlElement, bool> belongs, Func<DomBindings, long> version) =>
        Getter(
            DocumentPrototype,
            name,
            (_, self, _) =>
            {
                DocumentThis(self);
                return This(self)
                    .List(name, node => node.Dom.Collection(node.Node, root => Collect(root, belongs), () => version(node.Dom)))
                    .AsValue();
            }
        );

    private void AddDocumentType()
    {
        JsObject p = DocumentTypePrototype;
        Getter(p, "name", static (_, self, _) => DoctypeThis(self).Name);
        Getter(p, "publicId", static (_, self, _) => DoctypeThis(self).PublicId);
        Getter(p, "systemId", static (_, self, _) => DoctypeThis(self).SystemId);
    }

    private static HtmlDocumentType DoctypeThis(JsValue self) =>
        (self.ObjectOrNull as DomNode)?.Node as HtmlDocumentType ?? throw JsException.Type("Illegal invocation");

    // A script element that a script makes runs once it is in the document.
    private JsValue Made(HtmlElement element)
    {
        Heap.Allocate(SizeOf(element));
        JsValue wrapped = Wrap(element);
        if (element is { LocalName: "script", IsSvg: false })
        {
            DomNode script = This(wrapped);
            script.IsUnstarted = script.ForcesAsync = true;
        }
        return wrapped;
    }

    // The html element's first child of these names: read often, so not looked for in the whole document.
    private static HtmlElement? HeadOf(HtmlDocument document) => RootChild(document, "head", "head");

    private static HtmlElement? BodyOf(HtmlDocument document) => RootChild(document, "body", "frameset");

    private static HtmlElement? RootChild(HtmlDocument document, string name, string other)
    {
        if (document.DocumentElement is not { LocalName: "html" } root)
            return null;
        for (HtmlNode? node = root.FirstChild; node is not null; node = node.NextSibling)
        {
            Heap.Step();
            if (node is HtmlElement element && (element.LocalName == name || element.LocalName == other))
                return element;
        }
        return null;
    }

    private static HtmlElement? TitleOf(HtmlDocument document) =>
        Elements(document).FirstOrDefault(element => element is { LocalName: "title", IsSvg: false });

    // The first title element's text, its ASCII whitespace stripped and collapsed.
    private static string Title(HtmlDocument document)
    {
        if (TitleOf(document) is not { } title)
            return "";
        string text = string.Join(' ', Words(TextContent(title).ToString()));
        Heap.Allocate(Heap.StringBytes(text.Length));
        return text;
    }

    private static JsValue SetTitle(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        HtmlDocument document = DocumentThis(self);
        DomBindings dom = Of(realm);
        string text = Text(realm, Argument(arguments, 0));
        HtmlElement? title = TitleOf(document);
        if (title is null)
        {
            if (HeadOf(document) is not { } head)
                return JsValue.Undefined;
            title = document.CreateElement("title");
            Heap.Allocate(SizeOf(title));
            head.AppendChild(title);
        }
        dom.ReplaceAll(title, text.Length == 0 ? null : dom.NewText(text));
        return JsValue.Undefined;
    }

    // The DOM standard's valid element local name, as createElement checks it.
    private static bool IsValidName(string name)
    {
        if (name.Length == 0 || name[0] is not ((>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or ':' or '_' or >= '\u0080'))
            return false;
        foreach (char c in name)
            if (c is '\0' or ' ' or '\t' or '\n' or '\f' or '\r' or '/' or '>')
                return false;
        return true;
    }

    private static string AsciiLower(string text) =>
        string.Create(
            text.Length,
            text,
            static (span, source) =>
            {
                for (int i = 0; i < source.Length; i++)
                    span[i] = source[i] is >= 'A' and <= 'Z' ? (char)(source[i] + 32) : source[i];
            }
        );
}
