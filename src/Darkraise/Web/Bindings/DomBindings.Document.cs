using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// Document's members of the DOM surface.
internal sealed partial class DomBindings
{
    // "loading" while the classic scripts run, "interactive" while the deferred ones do, then "complete".
    public string ReadyState { get; set; } = "loading";

    // The script element whose script runs, or null.
    public HtmlElement? CurrentScript { get; set; }

    private static HtmlDocument DocumentThis(JsValue self) =>
        (self.ObjectOrNull as DomNode)?.Node as HtmlDocument ?? throw JsException.Type("Illegal invocation");

    private void AddDocument()
    {
        JsObject p = DocumentPrototype;
        Getter(p, "documentElement", static (realm, self, _) => Of(realm).Wrap(DocumentThis(self).DocumentElement));
        Getter(p, "head", static (realm, self, _) => Of(realm).Wrap(DocumentThis(self).Head));
        Getter(p, "body", static (realm, self, _) => Of(realm).Wrap(DocumentThis(self).Body));
        Getter(p, "doctype", static (realm, self, _) => Of(realm).Wrap(DocumentThis(self).DocumentType));
        Getter(p, "title", static (_, self, _) => Title(DocumentThis(self)), SetTitle);
        Getter(p, "readyState", static (realm, self, _) => Of(realm).ReadyState);
        Getter(p, "visibilityState", static (_, _, _) => "visible");
        Getter(p, "hidden", static (_, _, _) => false);
        Getter(
            p,
            "activeElement",
            static (realm, self, _) =>
            {
                HtmlDocument document = DocumentThis(self);
                DomBindings dom = Of(realm);
                return dom.Wrap(dom.Page.FocusedElement ?? document.Body ?? document.DocumentElement);
            }
        );
        Getter(p, "currentScript", static (realm, _, _) => Of(realm).Wrap(Of(realm).CurrentScript));
        Getter(p, "defaultView", static (realm, _, _) => realm.GlobalObject.AsValue());
        Getter(p, "URL", static (realm, _, _) => Of(realm).Page.Address);
        Getter(p, "documentURI", static (realm, _, _) => Of(realm).Page.Address);
        Getter(p, "characterSet", static (_, _, _) => "UTF-8");
        Getter(p, "charset", static (_, _, _) => "UTF-8");
        Getter(p, "inputEncoding", static (_, _, _) => "UTF-8");
        Getter(p, "contentType", static (_, _, _) => "text/html");
        Getter(p, "compatMode", static (_, self, _) => DocumentThis(self).DocumentType is null ? "BackCompat" : "CSS1Compat");
        Getter(p, "location", static (realm, _, _) => realm.GlobalObject.Get("location"));
        Method(
            p,
            "getElementById",
            1,
            static (realm, self, arguments) =>
            {
                HtmlDocument document = DocumentThis(self);
                RequireArguments(arguments, 1, "getElementById", "Document");
                string id = Text(realm, arguments[0]);
                Heap.Step(document.ChildCount);
                return id.Length == 0 ? JsValue.Null : Of(realm).Wrap(document.GetElementById(id));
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
                HtmlElement element = document.CreateElement(AsciiLower(name));
                Heap.Allocate(SizeOf(element));
                return Of(realm).Wrap(element);
            }
        );
        Method(
            p,
            "createTextNode",
            1,
            static (realm, self, arguments) =>
            {
                DocumentThis(self);
                RequireArguments(arguments, 1, "createTextNode", "Document");
                DomBindings dom = Of(realm);
                return dom.Wrap(dom.NewText(Text(realm, arguments[0])));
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
            "getElementsByClassName",
            1,
            static (realm, self, arguments) => Of(realm).ByClassName(DocumentThis(self), arguments, "Document")
        );
    }

    // The first title element's text, its ASCII whitespace stripped and collapsed.
    private static string Title(HtmlDocument document)
    {
        HtmlElement? title = document.DocumentElement?.DescendantElements().FirstOrDefault(e => e.LocalName == "title");
        if (title is null)
            return "";
        string[] words = title.InnerText.Split([' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words);
    }

    private static JsValue SetTitle(Realm realm, JsValue self, ReadOnlySpan<JsValue> arguments)
    {
        HtmlDocument document = DocumentThis(self);
        DomBindings dom = Of(realm);
        string text = Text(realm, Argument(arguments, 0));
        HtmlElement? title = document.DocumentElement?.DescendantElements().FirstOrDefault(e => e.LocalName == "title");
        if (title is null)
        {
            if (document.Head is not { } head)
                return JsValue.Undefined;
            title = document.CreateElement("title");
            Heap.Allocate(SizeOf(title));
            head.AppendChild(title);
        }
        ReplaceAll(title, text.Length == 0 ? null : dom.NewText(text));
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
