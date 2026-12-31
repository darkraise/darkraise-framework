using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

/// <summary>
/// Writes nodes as XML (DOM Parsing §3.2): every element with the namespace it is in, declared where the ones around it do
/// not, and every tag closed.
/// </summary>
internal static class XmlMarkup
{
    public static string Outer(HtmlNode node)
    {
        var text = new DomMarkup.Builder();
        Write(text, node);
        return text.ToString();
    }

    public static string Inner(HtmlNode node)
    {
        var text = new DomMarkup.Builder();
        Scope? around = node is HtmlElement element ? new Scope(null, null, DomBindings.NamespaceOf(element)) : null;
        for (HtmlNode? child = FirstChild(node); child is not null; child = child.NextSibling)
            Write(text, child, around);
        return text.ToString();
    }

    // Walked by hand, not by recursion: a script can nest nodes to any depth.
    private static void Write(DomMarkup.Builder text, HtmlNode root, Scope? around = null)
    {
        var parents = new Stack<(HtmlNode Node, string? Name, Scope? Around)>();
        Scope? scope = around;
        HtmlNode? next = root;
        while (true)
        {
            if (next is null)
            {
                if (!parents.TryPop(out var parent))
                    return;
                if (parent.Name is { } name)
                    text.Append("</").Append(name).Append(">");
                scope = parent.Around;
                next = ReferenceEquals(parent.Node, root) ? null : parent.Node.NextSibling;
                continue;
            }
            Heap.Step();
            Scope? outer = scope;
            string? open = null;
            if (next is HtmlElement element)
                open = Open(text, element, ref scope);
            else
                WriteLeaf(text, next);
            if (open is not null || next is HtmlDocument or HtmlDocumentFragment)
            {
                Heap.Allocate(3 * IntPtr.Size);
                parents.Push((next, open, outer));
                next = FirstChild(next);
                continue;
            }
            scope = outer;
            next = ReferenceEquals(next, root) ? null : next.NextSibling;
        }
    }

    private static HtmlNode? FirstChild(HtmlNode node) =>
        node is HtmlElement { CreatedTemplateContent: { } content } ? content.FirstChild : node.FirstChild;

    // The start tag; the name to close when the element was not closed at once.
    private static string? Open(DomMarkup.Builder text, HtmlElement element, ref Scope? scope)
    {
        string name = DomMarkup.NameOf(element);
        int colon = name.IndexOf(':');
        string prefix = colon < 0 ? "" : name[..colon];
        string space = DomBindings.NamespaceOf(element) ?? "";
        text.Append("<").Append(name);
        Scope? inherited = scope;
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            Heap.Step();
            if (DeclaredPrefix(attribute.Name) is not { } declared)
                continue;
            // A default namespace that is not the element's own would put it into another one.
            if (declared == prefix && attribute.Value != space)
                continue;
            Declare(ref scope, declared, attribute.Value);
        }
        if (prefix != "xml" && Scope.Find(scope, prefix) is var found && (found ?? "") != space)
        {
            Declare(ref scope, prefix, space);
            WriteAttribute(text, prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix, space);
        }
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            string written = DomMarkup.NameOf(element, attribute);
            if (DeclaredPrefix(attribute.Name) is { } declared)
            {
                if (declared == prefix && attribute.Value != space)
                    continue;
            }
            else if (written.StartsWith("xlink:", StringComparison.Ordinal) && Scope.Find(scope, "xlink") is null)
            {
                Declare(ref scope, "xlink", DomBindings.XlinkNamespace);
                WriteAttribute(text, "xmlns:xlink", DomBindings.XlinkNamespace);
            }
            WriteAttribute(text, written, attribute.Value);
        }
        if (FirstChild(element) is not null)
        {
            text.Append(">");
            return name;
        }
        if (space != DomBindings.HtmlNamespace)
            text.Append("/>");
        else if (DomMarkup.IsVoid(element))
            text.Append(" />");
        else
            text.Append("></").Append(name).Append(">");
        scope = inherited;
        return null;
    }

    private static string? DeclaredPrefix(string name) =>
        name == "xmlns" ? ""
        : name.StartsWith("xmlns:", StringComparison.Ordinal) ? name[6..]
        : null;

    private static void Declare(ref Scope? scope, string prefix, string space)
    {
        Heap.Allocate(Heap.HeaderBytes + 3 * IntPtr.Size);
        scope = new Scope(scope, prefix, space);
    }

    private static void WriteAttribute(DomMarkup.Builder text, string name, string value)
    {
        text.Append(" ").Append(name).Append("=\"");
        Escape(text, value, isAttribute: true);
        text.Append("\"");
    }

    private static void WriteLeaf(DomMarkup.Builder text, HtmlNode node)
    {
        switch (node)
        {
            case HtmlTextNode data:
                Escape(text, data.Text, isAttribute: false);
                break;
            case HtmlComment comment:
                text.Append("<!--").Append(comment.Data).Append("-->");
                break;
            case HtmlDocumentType type:
                text.Append("<!DOCTYPE ").Append(type.Name);
                if (type.PublicId.Length > 0)
                    text.Append(" PUBLIC \"").Append(type.PublicId).Append("\"");
                else if (type.SystemId.Length > 0)
                    text.Append(" SYSTEM");
                if (type.SystemId.Length > 0)
                    text.Append(" \"").Append(type.SystemId).Append("\"");
                text.Append(">");
                break;
        }
    }

    private static void Escape(DomMarkup.Builder text, string value, bool isAttribute)
    {
        int start = 0;
        for (int i = 0; i < value.Length; i++)
        {
            string? escaped = value[i] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' when isAttribute => "&quot;",
                '\t' when isAttribute => "&#9;",
                '\n' when isAttribute => "&#10;",
                '\r' => "&#13;",
                _ => null,
            };
            if (escaped is null)
                continue;
            text.Append(value, start, i - start).Append(escaped);
            start = i + 1;
        }
        text.Append(value, start, value.Length - start);
    }

    // The prefixes declared around an element, the nearest first; a null prefix is the default namespace of what is written.
    private sealed class Scope(Scope? outer, string? prefix, string? space)
    {
        public static string? Find(Scope? scope, string prefix)
        {
            for (Scope? at = scope; at is not null; at = at.Outer)
            {
                Heap.Step();
                if ((at.Prefix ?? "") == prefix)
                    return at.Space;
            }
            return null;
        }

        private Scope? Outer { get; } = outer;

        private string? Prefix { get; } = prefix;

        private string? Space { get; } = space;
    }
}
