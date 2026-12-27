using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing.Tokens;

namespace Darkraise.Text.Html.Parsing;

// The insertion mode of the body (§13.2.6.4.7), and SVG and MathML in it (§13.2.6.5).
internal sealed partial class HtmlTreeBuilder
{
    private void InBody(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text:
                string shown = text.Text.Replace("\0", "");
                if (shown.Length == 0)
                    return;
                Reopen();
                InsertText(shown, text);
                if (!IsWhitespace(shown))
                    ForbidFrameset();
                break;
            case CommentToken comment:
                InsertComment(comment);
                break;
            case StartTagToken tag:
                StartInBody(tag);
                break;
            case EndTagToken tag:
                EndInBody(tag);
                break;
            case EndOfFileToken when _templateModes.Count > 0:
                InTemplate(token);
                break;
        }
    }

    private void StartInBody(StartTagToken tag)
    {
        switch (tag.TagName)
        {
            case "html":
                if (!HasOpen("template"))
                    MergeAttributes(tag, _open[0]);
                break;
            case "base" or "basefont" or "bgsound" or "link" or "meta" or "noframes" or "script" or "style" or "title":
                InHead(tag);
                break;
            case "template":
                ForbidFrameset();
                InHead(tag);
                break;
            case "body":
                if (_open.Count < 2 || !IsHtml(_open[1], "body") || HasOpen("template"))
                    break;
                ForbidFrameset();
                MergeAttributes(tag, _open[1]);
                break;
            case "frameset":
                if (!_allowsFrameset || _open.Count < 2 || !IsHtml(_open[1], "body"))
                    break;
                Detach(_open[1]);
                _open.RemoveRange(1, _open.Count - 1);
                Insert(tag);
                _mode = InsertionMode.InFrameset;
                break;
            case "address"
            or "article"
            or "aside"
            or "blockquote"
            or "center"
            or "details"
            or "dialog"
            or "dir"
            or "div"
            or "dl"
            or "fieldset"
            or "figcaption"
            or "figure"
            or "footer"
            or "header"
            or "hgroup"
            or "main"
            or "menu"
            or "nav"
            or "ol"
            or "p"
            or "search"
            or "section"
            or "summary"
            or "ul":
                CloseParagraph();
                Insert(tag);
                break;
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                CloseParagraph();
                if (Current.Namespace is HtmlNamespace.Html && IsHeading(Current.LocalName))
                    _open.RemoveAt(_open.Count - 1);
                Insert(tag);
                break;
            case "pre" or "listing":
                CloseParagraph();
                Insert(tag);
                _skipsLineFeed = true;
                ForbidFrameset();
                break;
            case "form":
                if (_form is not null && !IsInTemplate)
                    break;
                CloseParagraph();
                InsertForm(tag);
                break;
            case "li" or "dd" or "dt":
                ForbidFrameset();
                CloseItem(tag.TagName);
                CloseParagraph();
                Insert(tag);
                break;
            case "plaintext":
                CloseParagraph();
                Insert(tag);
                if (tokenizer is not null)
                    tokenizer.TextKind = HtmlTextKind.Plain;
                break;
            case "button":
                if (IsInScope("button"))
                {
                    CloseImplied();
                    PopUntil("button");
                }

                Reopen();
                Insert(tag);
                ForbidFrameset();
                break;
            case "a":
                if (FindFormatting("a") is { } link)
                {
                    CloseFormatting(new EndTagToken("a"));
                    _formatting.Remove(link);
                    _open.Remove(link);
                }

                Reopen();
                AddFormatting(Insert(tag));
                break;
            case "nobr":
                Reopen();
                if (IsInScope("nobr"))
                {
                    CloseFormatting(new EndTagToken("nobr"));
                    Reopen();
                }

                AddFormatting(Insert(tag));
                break;
            case "b" or "big" or "code" or "em" or "font" or "i" or "s" or "small" or "strike" or "strong" or "tt" or "u":
                Reopen();
                AddFormatting(Insert(tag));
                break;
            case "applet" or "marquee" or "object":
                Reopen();
                Insert(tag);
                _formatting.Add(null);
                ForbidFrameset();
                break;
            case "table":
                if (!_document.IsQuirksMode)
                    CloseParagraph();
                Insert(tag);
                ForbidFrameset();
                _mode = InsertionMode.InTable;
                break;
            case "area" or "br" or "embed" or "img" or "keygen" or "wbr":
                Reopen();
                InsertEmpty(tag);
                ForbidFrameset();
                break;
            case "input":
                if (_context is not null && IsHtml(_context, "select"))
                    break;
                if (IsInScope("select"))
                    PopUntil("select");
                Reopen();
                InsertEmpty(tag);
                if (!IsHidden(tag))
                    ForbidFrameset();
                break;
            case "param" or "source" or "track":
                InsertEmpty(tag);
                break;
            case "hr":
                CloseParagraph();
                if (IsInScope("select"))
                    CloseImplied();
                InsertEmpty(tag);
                ForbidFrameset();
                break;
            case "image":
                StartInBody(new StartTagToken("img", tag.Attributes, tag.IsSelfClosing) { Line = tag.Line, Column = tag.Column });
                break;
            case "textarea":
                InsertTextElement(tag);
                _skipsLineFeed = true;
                ForbidFrameset();
                break;
            case "xmp":
                CloseParagraph();
                Reopen();
                ForbidFrameset();
                InsertTextElement(tag);
                break;
            case "iframe":
                ForbidFrameset();
                InsertTextElement(tag);
                break;
            case "noembed":
                InsertTextElement(tag);
                break;
            case "select":
                if (_context is not null && IsHtml(_context, "select"))
                    break;
                if (IsInScope("select"))
                {
                    PopUntil("select");
                    break;
                }

                Reopen();
                Insert(tag);
                ForbidFrameset();
                break;
            case "option" or "optgroup":
                if (IsInScope("select"))
                    CloseImplied(tag.TagName == "option" ? "optgroup" : null);
                else if (IsCurrent("option"))
                    _open.RemoveAt(_open.Count - 1);
                Reopen();
                Insert(tag);
                break;
            case "rb" or "rtc":
                if (IsInScope("ruby"))
                    CloseImplied();
                Insert(tag);
                break;
            case "rp" or "rt":
                if (IsInScope("ruby"))
                    CloseImplied("rtc");
                Insert(tag);
                break;
            case "math" or "svg":
                Reopen();
                InsertForeign(tag, tag.TagName == "svg" ? HtmlNamespace.Svg : HtmlNamespace.MathMl);
                break;
            case "caption" or "col" or "colgroup" or "frame" or "head" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr":
                break;
            default:
                Reopen();
                Insert(tag);
                break;
        }
    }

    // The item before this one ends where this one begins, unless something is open that holds a list.
    private void CloseItem(string name)
    {
        for (int i = _open.Count - 1; i > 0; i--)
        {
            HtmlElement element = _open[i];
            if (IsHtml(element, name) || (name != "li" && (IsHtml(element, "dd") || IsHtml(element, "dt"))))
            {
                PopUntil(element);
                return;
            }

            if (
                IsSpecial(element) && !(element.Namespace is HtmlNamespace.Html && element.LocalName is "address" or "div" or "p")
            )
                return;
        }
    }

    private void EndInBody(EndTagToken tag)
    {
        switch (tag.TagName)
        {
            case "template":
                InHead(tag);
                break;
            case "body" or "html":
                if (!IsInScope("body"))
                    break;
                _mode = InsertionMode.AfterBody;
                if (tag.TagName == "html")
                    Process(tag);
                break;
            case "address"
            or "article"
            or "aside"
            or "blockquote"
            or "button"
            or "center"
            or "details"
            or "dialog"
            or "dir"
            or "div"
            or "dl"
            or "fieldset"
            or "figcaption"
            or "figure"
            or "footer"
            or "header"
            or "hgroup"
            or "listing"
            or "main"
            or "menu"
            or "nav"
            or "ol"
            or "pre"
            or "search"
            or "section"
            or "select"
            or "summary"
            or "ul"
            or "dd"
            or "dt":
                if (IsInScope(tag.TagName))
                    PopUntil(tag.TagName);
                break;
            case "li":
                if (IsInScope("li", Scope.List))
                    PopUntil("li");
                break;
            case "form":
                EndForm();
                break;
            case "p":
                if (!IsInScope("p", Scope.Button))
                    Insert("p");
                CloseParagraph();
                break;
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                for (int i = _open.Count - 1; i > 0 && !EndsScope(_open[i], Scope.Any); i--)
                {
                    if (_open[i].Namespace is not HtmlNamespace.Html || !IsHeading(_open[i].LocalName))
                        continue;
                    PopUntil(_open[i]);
                    break;
                }

                break;
            case "a"
            or "b"
            or "big"
            or "code"
            or "em"
            or "font"
            or "i"
            or "nobr"
            or "s"
            or "small"
            or "strike"
            or "strong"
            or "tt"
            or "u":
                CloseFormatting(tag);
                break;
            case "applet" or "marquee" or "object":
                if (!IsInScope(tag.TagName))
                    break;
                PopUntil(tag.TagName);
                ClearFormatting();
                break;
            case "br":
                Reopen();
                Insert("br");
                _open.RemoveAt(_open.Count - 1);
                ForbidFrameset();
                break;
            default:
                CloseOther(tag);
                break;
        }
    }

    // A template's forms are all its own.
    private void InsertForm(StartTagToken tag)
    {
        HtmlElement form = Insert(tag);
        if (!IsInTemplate)
            _form = form;
    }

    private void EndForm()
    {
        if (IsInTemplate)
        {
            if (IsInScope("form"))
                PopUntil("form");
            return;
        }

        HtmlElement? form = _form;
        _form = null;
        if (form is null || !IsInScope(form))
            return;
        CloseImplied();
        _open.Remove(form);
    }

    private void CloseOther(EndTagToken tag)
    {
        for (int i = _open.Count - 1; i > 0; i--)
        {
            HtmlElement element = _open[i];
            if (IsHtml(element, tag.TagName))
            {
                PopUntil(element);
                return;
            }

            if (IsSpecial(element))
                break;
        }

        if (options.PreserveMalformedTags)
            InsertText($"</{tag.TagName}>", tag);
    }

    // -------------------------------------------------------------------------
    // SVG and MathML
    // -------------------------------------------------------------------------

    private bool IsForeign(HtmlToken token)
    {
        if (_open.Count == 0 || token is EndOfFileToken)
            return false;
        HtmlElement element = Adjusted;
        if (element.Namespace is HtmlNamespace.Html)
            return false;
        if (IsMathText(element) && token is TextToken or StartTagToken { TagName: not ("mglyph" or "malignmark") })
            return false;
        if (
            element is { Namespace: HtmlNamespace.MathMl, LocalName: "annotation-xml" }
            && token is StartTagToken { TagName: "svg" }
        )
            return false;
        return !(HoldsHtml(element) && token is TextToken or StartTagToken);
    }

    private static bool IsMathText(HtmlElement element) =>
        element.Namespace is HtmlNamespace.MathMl && element.LocalName is "mi" or "mo" or "mn" or "ms" or "mtext";

    private static bool HoldsHtml(HtmlElement element) =>
        element.Namespace is HtmlNamespace.Svg
            ? element.LocalName is "foreignobject" or "desc" or "title"
            : element is { Namespace: HtmlNamespace.MathMl, LocalName: "annotation-xml" }
                && element.GetAttribute("encoding") is var encoding
                && (
                    encoding.Equals("text/html", StringComparison.OrdinalIgnoreCase)
                    || encoding.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase)
                );

    private void InsertForeign(StartTagToken tag, HtmlNamespace space)
    {
        Open(NewElement(tag, space));
        if (tag.IsSelfClosing)
            _open.RemoveAt(_open.Count - 1);
    }

    private void ProcessForeign(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text:
                InsertText(text.Text.Replace('\0', '\uFFFD'), text);
                if (!IsWhitespace(text.Text.Replace("\0", "")))
                    ForbidFrameset();
                break;
            case CommentToken comment:
                InsertComment(comment);
                break;
            case StartTagToken tag when EndsForeign(tag):
            case EndTagToken { TagName: "br" or "p" }:
                while (
                    _open.Count > 1 && Current.Namespace is not HtmlNamespace.Html && !IsMathText(Current) && !HoldsHtml(Current)
                )
                    _open.RemoveAt(_open.Count - 1);
                ProcessBy(_mode, token);
                break;
            case StartTagToken tag:
                InsertForeign(tag, Adjusted.Namespace);
                break;
            case EndTagToken tag:
                EndInForeign(tag);
                break;
        }
    }

    private void EndInForeign(EndTagToken tag)
    {
        for (int i = _open.Count - 1; i > 0; i--)
        {
            if (_open[i].Namespace is HtmlNamespace.Html)
            {
                ProcessBy(_mode, tag);
                return;
            }

            if (_open[i].LocalName == tag.TagName)
            {
                PopUntil(_open[i]);
                return;
            }
        }
    }

    // Elements of HTML that nobody can have meant to be in a drawing or a formula.
    private static bool EndsForeign(StartTagToken tag) =>
        tag.TagName
            is "b"
                or "big"
                or "blockquote"
                or "body"
                or "br"
                or "center"
                or "code"
                or "dd"
                or "div"
                or "dl"
                or "dt"
                or "em"
                or "embed"
                or "h1"
                or "h2"
                or "h3"
                or "h4"
                or "h5"
                or "h6"
                or "head"
                or "hr"
                or "i"
                or "img"
                or "li"
                or "listing"
                or "menu"
                or "meta"
                or "nobr"
                or "ol"
                or "p"
                or "pre"
                or "ruby"
                or "s"
                or "small"
                or "span"
                or "strong"
                or "strike"
                or "sub"
                or "sup"
                or "table"
                or "tt"
                or "u"
                or "ul"
                or "var"
        || (
            tag.TagName == "font"
            && (tag.Attributes.ContainsKey("color") || tag.Attributes.ContainsKey("face") || tag.Attributes.ContainsKey("size"))
        );
}
