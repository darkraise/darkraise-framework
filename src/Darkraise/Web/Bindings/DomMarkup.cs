using System.Text;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// The HTML standard's fragment serialization (§13.3), as innerHTML and outerHTML read it: the writer of
// Darkraise.Text.Html refuses raw text that holds its own end tag, which a script can make and browsers write. Each node
// is a step of the task, and the text counts against its memory as it grows.
internal static class DomMarkup
{
    // With the shadow trees that are asked for, each as the template that makes it again.
    internal static string Inner(HtmlNode node, Predicate<HtmlShadowRoot>? withTree = null) => Write(node, own: false, withTree);

    internal static string Outer(HtmlNode node) => Write(node, own: true);

    private static string Write(HtmlNode root, bool own, Predicate<HtmlShadowRoot>? withTree = null)
    {
        var text = new Builder();
        if (own)
        {
            Open(text, root);
            if (root is HtmlElement only && IsVoid(only))
                return text.ToString();
        }
        // Walked by hand, not by recursion: a script can nest nodes to any depth.
        var parents = new Stack<HtmlNode>();
        HtmlNode? next = OpenTree(root) ?? FirstChild(root);
        while (true)
        {
            if (next is null)
            {
                if (!parents.TryPop(out HtmlNode? parent))
                    break;
                if (parent is HtmlShadowRoot tree)
                {
                    text.Append("</template>");
                    next = FirstChild(tree.Host);
                    continue;
                }
                Close(text, parent);
                next = parent.NextSibling;
                continue;
            }
            Heap.Step();
            Open(text, next);
            if (next is HtmlElement element && !IsVoid(element))
            {
                parents.Push(next);
                next = OpenTree(next) ?? FirstChild(next);
            }
            else
                next = next.NextSibling;
        }
        if (own)
            Close(text, root);
        return text.ToString();

        HtmlNode? OpenTree(HtmlNode node)
        {
            if (withTree is null || node is not HtmlElement { ShadowRoot: { } tree } || !withTree(tree))
                return null;
            text.Append("<template shadowrootmode=\"").Append(tree.IsOpen ? "open" : "closed").Append("\"");
            foreach (
                (bool has, string name) in new[]
                {
                    (tree.DelegatesFocus, "delegatesfocus"),
                    (tree.IsSerializable, "serializable"),
                    (tree.IsClonable, "clonable"),
                }
            )
                if (has)
                    text.Append(" shadowroot").Append(name).Append("=\"\"");
            text.Append(">");
            if (tree.FirstChild is null)
            {
                text.Append("</template>");
                return null;
            }
            parents.Push(tree);
            return tree.FirstChild;
        }
    }

    private static HtmlNode? FirstChild(HtmlNode node) =>
        node is HtmlElement { CreatedTemplateContent: { } content } ? content.FirstChild : node.FirstChild;

    private static void Open(Builder text, HtmlNode node)
    {
        switch (node)
        {
            case HtmlElement element:
                text.Append("<").Append(NameOf(element));
                if (element.RuntimeData is DomNode { Is: { } made } && !element.HasAttribute("is"))
                {
                    text.Append(" is=\"");
                    Escape(text, made, quotes: true);
                    text.Append("\"");
                }
                foreach (HtmlAttribute attribute in element.Attributes)
                {
                    text.Append(" ").Append(NameOf(element, attribute)).Append("=\"");
                    Escape(text, attribute.Value, quotes: true);
                    text.Append("\"");
                }
                text.Append(">");
                break;
            case HtmlTextNode { ParentNode: HtmlElement parent } raw when IsRaw(parent):
                text.Append(raw.Text);
                break;
            case HtmlTextNode data:
                Escape(text, data.Text, quotes: false);
                break;
            case HtmlComment comment:
                text.Append("<!--").Append(comment.Data).Append("-->");
                break;
            case HtmlDocumentType type:
                text.Append("<!DOCTYPE ").Append(type.Name).Append(">");
                break;
        }
    }

    private static void Close(Builder text, HtmlNode node)
    {
        if (node is HtmlElement element)
            text.Append("</").Append(NameOf(element)).Append(">");
    }

    // An element's own spelling of its name and of an attribute's: SVG has some in mixed case.
    internal static string NameOf(HtmlElement element) =>
        element.IsSvg ? InlineSvg.ElementName(element.LocalName) : element.Foreign?.QualifiedName ?? element.LocalName;

    internal static string NameOf(HtmlElement element, HtmlAttribute attribute) =>
        element.IsSvg ? InlineSvg.AttributeName(attribute.Name) : attribute.Name;

    internal static bool IsVoid(HtmlElement element) =>
        element is { IsSvg: false, IsMathMl: false, Foreign: null }
        && element.LocalName
            is "area"
                or "base"
                or "basefont"
                or "bgsound"
                or "br"
                or "col"
                or "embed"
                or "frame"
                or "hr"
                or "img"
                or "input"
                or "keygen"
                or "link"
                or "meta"
                or "param"
                or "source"
                or "track"
                or "wbr";

    // Of an element of HTML alone: the style of a drawing holds text like any other element there. A noscript's text is raw
    // only where scripts run: elsewhere it was read as markup, and text that looks like a tag has to stay text.
    private static bool IsRaw(HtmlElement element) =>
        element is { IsSvg: false, IsMathMl: false, Foreign: null }
        && element.LocalName switch
        {
            "style" or "script" or "xmp" or "iframe" or "noembed" or "noframes" or "plaintext" => true,
            "noscript" => !element.IsReadWithoutScripts && element.OwnerDocument is not { Inert: not null },
            _ => false,
        };

    private static void Escape(Builder text, string value, bool quotes)
    {
        int start = 0;
        for (int i = 0; i < value.Length; i++)
        {
            string? escaped = value[i] switch
            {
                '&' => "&amp;",
                '\u00A0' => "&nbsp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' when quotes => "&quot;",
                _ => null,
            };
            if (escaped is null)
                continue;
            text.Append(value, start, i - start).Append(escaped);
            start = i + 1;
        }
        text.Append(value, start, value.Length - start);
    }

    // Counts what it appends before it does.
    internal sealed class Builder
    {
        private readonly StringBuilder _text = new();

        public Builder Append(string value) => Append(value, 0, value.Length);

        public Builder Append(string value, int start, int count)
        {
            if (count == 0)
                return this;
            if (_text.Length + (long)count > Realm.MaxStringLength)
                throw JsException.Range("Invalid string length");
            Heap.Allocate(2L * count);
            Heap.StepText(count);
            _text.Append(value, start, count);
            return this;
        }

        public override string ToString()
        {
            Heap.Allocate(Heap.StringBytes(_text.Length));
            return _text.ToString();
        }
    }
}
