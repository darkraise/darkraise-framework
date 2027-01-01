using System.Text;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// The text of an element as the page shows it, what innerText and outerText give (HTML §3.2.7): by the computed styles alone,
// so that no layout is needed. White space goes as it does in lines, blocks stand on lines of their own, paragraphs with one
// free between them, cells have tabs between them; what has no box and what is not visible is left out.
internal sealed class RenderedText
{
    private readonly IScriptPage _page;
    private readonly StringBuilder _text = new();

    // The line ends that come before what follows, if anything does and something was before.
    private int _lines;

    // A collapsed space that shows once something follows on its line, and whether the line has anything in front of it.
    private bool _hasSpace;
    private bool _isInLine;

    private RenderedText(IScriptPage page) => _page = page;

    internal static string Of(IScriptPage page, HtmlElement element)
    {
        if (!IsRendered(page, element))
            return DomBindings.ContentText(element);
        var text = new RenderedText(page);
        ComputedStyle style = page.StyleOf(element, null)!;
        bool isInline = Display(style) is "inline" or "contents";
        if (isInline)
            text._isInLine = text.Beside(element, before: true) is { } last && !char.IsWhiteSpace(last);
        if (!IsAtomic(element) || element.LocalName == "select")
            text.Walk(element);
        if (isInline && text._hasSpace && text.Beside(element, before: false) is not null)
        {
            text._hasSpace = false;
            text.Put(" ");
        }
        Heap.Allocate(Heap.StringBytes(text._text.Length));
        return text._text.ToString();
    }

    private static bool IsRendered(IScriptPage page, HtmlElement element)
    {
        if (!page.IsShown || !DomBindings.IsInPage(element))
            return false;
        for (HtmlElement at = element; ; )
        {
            Heap.Step();
            if (page.StyleOf(at, null) is not { } style || Display(style) == "none")
                return false;
            if (at.ParentNode is HtmlDocument)
                return true;
            // What a select lists has no box while the list is closed.
            if (FlatTree.Parent(at) is not { } parent || parent.LocalName == "select" || IsHiddenIn(parent, at))
                return false;
            at = parent;
        }
    }

    private static string Display(ComputedStyle style) => style.Keyword(BoxStyles.Display);

    // Shows something of its own instead of its content.
    private static bool IsAtomic(HtmlElement element) =>
        element.LocalName is "object" || !element.IsSvg && ReplacedLayout.KindOf(element, scripting: true) != ReplacedKind.None;

    private static bool IsHiddenIn(HtmlElement parent, HtmlNode child)
    {
        if (parent.LocalName != "details" || parent.IsSvg || parent.HasAttribute("open"))
            return false;
        HtmlElement? first = parent.FirstElementChild;
        while (first is not null and not { LocalName: "summary" })
        {
            Heap.Step();
            first = first.NextElementSibling;
        }
        return !ReferenceEquals(first, child);
    }

    private void Walk(HtmlElement root)
    {
        HtmlElement at = root;
        HtmlNode? node = root.FirstChild;
        while (true)
        {
            Heap.Step();
            if (node is null)
            {
                if (ReferenceEquals(at, root))
                    return;
                Leave(at);
                (node, at) = (at.NextSibling, (HtmlElement)at.ParentNode!);
                continue;
            }
            bool isShown = (at.ShadowRoot is null || FlatTree.Parent(node) is not null) && !IsHiddenIn(at, node);
            if (isShown && node is HtmlElement element && Enter(element))
            {
                at = element;
                node = element.FirstChild;
                continue;
            }
            if (isShown && node is HtmlTextNode text && (!at.IsSvg || at.LocalName is "text" or "tspan" or "textPath" or "a"))
                Add(text.Text, at);
            node = node.NextSibling;
        }
    }

    // Whether its content is looked at; Leave follows then.
    private bool Enter(HtmlElement element)
    {
        if (element.LocalName == "br" && !element.IsSvg)
        {
            if (_page.StyleOf(element, null) is { } shown && Display(shown) != "none" && shown.IsVisible())
                EndLine();
            return false;
        }
        if (_page.StyleOf(element, null) is not { } style || Display(style) == "none" && !IsListed(element))
            return false;
        Begin(element, style);
        if (!IsAtomic(element) || element.LocalName == "select")
            return true;
        Leave(element);
        return false;
    }

    // An option or a group of them, which a select lists whatever its own style says.
    private static bool IsListed(HtmlElement element) =>
        element.LocalName is "option" or "optgroup" && element.ParentNode is HtmlElement { LocalName: "select" or "optgroup" };

    // What is not visible makes no lines either, though what is visible inside it has its own.
    private void Begin(HtmlElement element, ComputedStyle style)
    {
        if (!style.IsVisible())
            return;
        int lines = LinesAround(element, style);
        if (IsBoxInLine(element, style))
        {
            // It has lines of its own inside.
            FlushSpace();
            _isInLine = false;
        }
        else if (IsTablePart(Display(style)))
            (_hasSpace, _isInLine) = (false, false);
        if (lines > 0)
            Break(lines);
    }

    private void Leave(HtmlElement element)
    {
        if (_page.StyleOf(element, null) is not { } style || !style.IsVisible())
            return;
        if (LinesAround(element, style) is > 0 and var lines)
            Break(lines);
        else if (Display(style) is "table-cell" && HasNext(element, "table-cell"))
            Mark('\t');
        else if (Display(style) is "table-row" && HasNext(element, "table-row"))
            Mark('\n');
        else if (!IsInline(element, style))
            (_hasSpace, _isInLine) = (false, !IsTablePart(Display(style)));
    }

    private static bool IsBoxInLine(HtmlElement element, ComputedStyle style) =>
        IsAtomic(element)
            ? !IsBlock(Display(style))
            : Display(style) is "inline-block" or "inline-table" or "inline-flex" or "inline-grid";

    private static bool IsBlock(string display) =>
        display is "block" or "flow-root" or "flex" or "grid" or "table" or "list-item" or "table-caption" or "-webkit-box";

    // The box of a table that is not written stands around it, which begins no line of the text.
    private static bool IsTablePart(string display) =>
        display is "table-cell" or "table-row" or "table-column" or "table-column-group" || IsRowGroup(display);

    private static bool IsInline(HtmlElement element, ComputedStyle style) =>
        Display(style) is "inline" or "contents" or "none" && !IsAtomic(element);

    private static int LinesAround(HtmlElement element, ComputedStyle style) =>
        element is { LocalName: "p", IsSvg: false }
        && Display(style) is not ("none" or "contents")
        && !IsTablePart(Display(style))
            ? 2
        : IsListed(element) || element is { IsSvg: true, LocalName: "text" } || IsBlock(Display(style)) ? 1
        : 0;

    // Whether another cell of the row, or row of the table, comes after one.
    private bool HasNext(HtmlElement element, string display)
    {
        for (HtmlElement? at = element; at is not null; at = (HtmlElement)at.ParentNode!)
        {
            for (HtmlElement? next = at.NextElementSibling; next is not null; next = next.NextElementSibling)
            {
                Heap.Step();
                if (_page.StyleOf(next, null) is not { } style)
                    continue;
                if (Display(style) == display)
                    return true;
                if (display == "table-row" && IsRowGroup(Display(style)) && Holds(next, display))
                    return true;
            }
            if (
                display != "table-row"
                || at.ParentNode is not HtmlElement parent
                || _page.StyleOf(parent, null) is not { } around
                || !IsRowGroup(Display(around))
            )
                return false;
        }
        return false;
    }

    private bool Holds(HtmlElement group, string display)
    {
        for (HtmlElement? child = group.FirstElementChild; child is not null; child = child.NextElementSibling)
        {
            Heap.Step();
            if (_page.StyleOf(child, null) is { } style && Display(style) == display)
                return true;
        }
        return false;
    }

    private static bool IsRowGroup(string display) =>
        display is "table-row-group" or "table-header-group" or "table-footer-group";

    private void Add(string text, HtmlElement parent)
    {
        if (text.Length == 0 || _page.StyleOf(parent, null) is not { } style || !style.IsVisible())
            return;
        Heap.Allocate(4L * text.Length);
        Heap.StepText(text.Length);
        // Between the boxes of a table or a flex container no space has a box.
        if (text.AsSpan().IndexOfAnyExcept(" \t\n\r\f") < 0 && HasNoSpaces(Display(style)))
            return;
        text = Transformed(text, parent, style);
        bool collapses = style.CollapsesSpaces() || IsListed(parent);
        bool keepsLines = style.KeepsNewlines() && !IsListed(parent);
        int start = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            char c = i < text.Length ? text[i] : '\n';
            bool isLine = c == '\n' && (keepsLines || i == text.Length);
            if (!isLine && !(collapses && c is ' ' or '\t' or '\n' or '\r' or '\f'))
                continue;
            if (i > start)
                Put(text.AsSpan(start, i - start));
            start = i + 1;
            if (i == text.Length)
                return;
            if (isLine)
                EndLine();
            else
                _hasSpace |= _isInLine;
        }
    }

    private static bool HasNoSpaces(string display) =>
        display is "flex" or "inline-flex" or "grid" or "inline-grid" or "table" or "inline-table" or "table-row"
        || IsRowGroup(display);

    private static string Transformed(string text, HtmlElement element, ComputedStyle style)
    {
        string transform = style.Keyword(BoxStyles.TextTransform);
        if (transform is not ("uppercase" or "lowercase" or "capitalize"))
            return text;
        if (transform == "capitalize")
            return TextCase.Capitalize(text, '\0');
        var language = CaseLanguage.None;
        for (HtmlElement? at = element; at is not null; at = FlatTree.Parent(at))
        {
            Heap.Step();
            if (at.GetAttributeValue("lang") is not { } name)
                continue;
            language = TextCase.LanguageOf(name);
            break;
        }
        return transform == "uppercase" ? TextCase.ToUpper(text, language, out _) : TextCase.ToLower(text, language, out _);
    }

    private void Put(ReadOnlySpan<char> text)
    {
        FlushLines();
        FlushSpace();
        _text.Append(text);
        _isInLine = true;
    }

    private void FlushLines()
    {
        if (_text.Length > 0)
            _text.Append('\n', _lines);
        _lines = 0;
    }

    private void FlushSpace()
    {
        if (!_hasSpace)
            return;
        _hasSpace = false;
        FlushLines();
        _text.Append(' ');
    }

    private void EndLine() => Mark('\n');

    // A character that ends the line in front of it, whether or not anything follows.
    private void Mark(char mark)
    {
        FlushLines();
        _text.Append(mark);
        (_hasSpace, _isInLine) = (false, false);
    }

    private void Break(int lines)
    {
        _lines = Math.Max(_lines, lines);
        (_hasSpace, _isInLine) = (false, false);
    }

    // What stands on the line right in front of an inline element, or the first thing behind it that is no space; null where
    // the line begins or ends there.
    private char? Beside(HtmlElement element, bool before)
    {
        HtmlNode at = element;
        while (true)
        {
            Heap.Step();
            HtmlNode? next = before ? at.PreviousSibling : at.NextSibling;
            if (next is null)
            {
                if (
                    at.ParentNode is not HtmlElement parent
                    || _page.StyleOf(parent, null) is not { } style
                    || !IsInline(parent, style)
                )
                    return null;
                at = parent;
                continue;
            }
            at = next;
            // Into what is inline, to its end that is nearer.
            while (at is HtmlElement inner)
            {
                Heap.Step();
                if (inner.LocalName == "br")
                    return null;
                if (_page.StyleOf(inner, null) is not { } style || Display(style) == "none")
                    break;
                if (!IsInline(inner, style))
                    return LinesAround(inner, style) > 0 ? null : '\uFFFC';
                if ((before ? inner.LastChild : inner.FirstChild) is not { } child)
                    break;
                at = child;
            }
            if (at is not HtmlTextNode text || text.Text.Length == 0)
                continue;
            Heap.StepText(text.Text.Length);
            if (before)
                return text.Text[^1];
            if (text.Text.AsSpan().TrimStart() is { Length: > 0 } rest)
                return rest[0];
        }
    }
}
