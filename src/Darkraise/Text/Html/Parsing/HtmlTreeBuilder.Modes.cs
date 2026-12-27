using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing.Tokens;

namespace Darkraise.Text.Html.Parsing;

// The insertion modes but that of the body: the head, tables, templates, framesets and what comes after them.
internal sealed partial class HtmlTreeBuilder
{
    private void InInitial(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text:
                if (SkipWhitespace(text, out _) is not { } rest)
                    return;
                token = rest;
                break;
            case CommentToken comment:
                InsertComment(comment, _document);
                return;
            case DoctypeToken doctype:
                _nodes++;
                HtmlDocumentType node = _document.CreateDocumentType(
                    doctype.Name ?? "",
                    doctype.PublicId ?? "",
                    doctype.SystemId ?? ""
                );
                node.SourcePosition = PlaceOf(doctype);
                _document.AppendChild(node);
                _document.IsQuirksMode = MeansQuirks(doctype);
                _mode = InsertionMode.BeforeHtml;
                return;
        }

        _document.IsQuirksMode = true;
        Switch(InsertionMode.BeforeHtml, token);
    }

    // §13.2.6.4.1.
    private static bool MeansQuirks(DoctypeToken doctype)
    {
        string publicId = doctype.PublicId ?? "",
            systemId = doctype.SystemId ?? "";
        return doctype.ForceQuirks
            || doctype.Name != "html"
            || publicId.Equals("-//W3O//DTD W3 HTML Strict 3.0//EN//", StringComparison.OrdinalIgnoreCase)
            || publicId.Equals("-/W3C/DTD HTML 4.0 Transitional/EN", StringComparison.OrdinalIgnoreCase)
            || publicId.Equals("HTML", StringComparison.OrdinalIgnoreCase)
            || systemId.Equals("http://www.ibm.com/data/dtd/v11/ibmxhtml1-transitional.dtd", StringComparison.OrdinalIgnoreCase)
            || Array.Exists(s_quirks, start => publicId.StartsWith(start, StringComparison.OrdinalIgnoreCase))
            || (
                doctype.SystemId is null
                && (
                    publicId.StartsWith("-//W3C//DTD HTML 4.01 Frameset//", StringComparison.OrdinalIgnoreCase)
                    || publicId.StartsWith("-//W3C//DTD HTML 4.01 Transitional//", StringComparison.OrdinalIgnoreCase)
                )
            );
    }

    private static readonly string[] s_quirks =
    [
        "+//Silmaril//dtd html Pro v0r11 19970101//",
        "-//AS//DTD HTML 3.0 asWedit + extensions//",
        "-//AdvaSoft Ltd//DTD HTML 3.0 asWedit + extensions//",
        "-//IETF//DTD HTML 2.0 Level 1//",
        "-//IETF//DTD HTML 2.0 Level 2//",
        "-//IETF//DTD HTML 2.0 Strict Level 1//",
        "-//IETF//DTD HTML 2.0 Strict Level 2//",
        "-//IETF//DTD HTML 2.0 Strict//",
        "-//IETF//DTD HTML 2.0//",
        "-//IETF//DTD HTML 2.1E//",
        "-//IETF//DTD HTML 3.0//",
        "-//IETF//DTD HTML 3.2 Final//",
        "-//IETF//DTD HTML 3.2//",
        "-//IETF//DTD HTML 3//",
        "-//IETF//DTD HTML Level 0//",
        "-//IETF//DTD HTML Level 1//",
        "-//IETF//DTD HTML Level 2//",
        "-//IETF//DTD HTML Level 3//",
        "-//IETF//DTD HTML Strict Level 0//",
        "-//IETF//DTD HTML Strict Level 1//",
        "-//IETF//DTD HTML Strict Level 2//",
        "-//IETF//DTD HTML Strict Level 3//",
        "-//IETF//DTD HTML Strict//",
        "-//IETF//DTD HTML//",
        "-//Metrius//DTD Metrius Presentational//",
        "-//Microsoft//DTD Internet Explorer 2.0 HTML Strict//",
        "-//Microsoft//DTD Internet Explorer 2.0 HTML//",
        "-//Microsoft//DTD Internet Explorer 2.0 Tables//",
        "-//Microsoft//DTD Internet Explorer 3.0 HTML Strict//",
        "-//Microsoft//DTD Internet Explorer 3.0 HTML//",
        "-//Microsoft//DTD Internet Explorer 3.0 Tables//",
        "-//Netscape Comm. Corp.//DTD HTML//",
        "-//Netscape Comm. Corp.//DTD Strict HTML//",
        "-//O'Reilly and Associates//DTD HTML 2.0//",
        "-//O'Reilly and Associates//DTD HTML Extended 1.0//",
        "-//O'Reilly and Associates//DTD HTML Extended Relaxed 1.0//",
        "-//SQ//DTD HTML 2.0 HoTMetaL + extensions//",
        "-//SoftQuad Software//DTD HoTMetaL PRO 6.0::19990601::extensions to HTML 4.0//",
        "-//SoftQuad//DTD HoTMetaL PRO 4.0::19971010::extensions to HTML 4.0//",
        "-//Spyglass//DTD HTML 2.0 Extended//",
        "-//Sun Microsystems Corp.//DTD HotJava HTML//",
        "-//Sun Microsystems Corp.//DTD HotJava Strict HTML//",
        "-//W3C//DTD HTML 3 1995-03-24//",
        "-//W3C//DTD HTML 3.2 Draft//",
        "-//W3C//DTD HTML 3.2 Final//",
        "-//W3C//DTD HTML 3.2//",
        "-//W3C//DTD HTML 3.2S Draft//",
        "-//W3C//DTD HTML 4.0 Frameset//",
        "-//W3C//DTD HTML 4.0 Transitional//",
        "-//W3C//DTD HTML Experimental 19960712//",
        "-//W3C//DTD HTML Experimental 970421//",
        "-//W3C//DTD W3 HTML//",
        "-//W3O//DTD W3 HTML 3.0//",
        "-//WebTechs//DTD Mozilla HTML 2.0//",
        "-//WebTechs//DTD Mozilla HTML//",
    ];

    private void InBeforeHtml(HtmlToken token)
    {
        switch (token)
        {
            case DoctypeToken:
            case EndTagToken { TagName: not ("head" or "body" or "html" or "br") }:
                return;
            case CommentToken comment:
                InsertComment(comment, _document);
                return;
            case TextToken text:
                if (SkipWhitespace(text, out _) is not { } rest)
                    return;
                token = rest;
                break;
            case StartTagToken { TagName: "html" } tag:
                AddRoot(NewElement(tag));
                return;
        }

        AddRoot(NewElement("html"));
        Process(token);
    }

    private void AddRoot(HtmlElement root)
    {
        _document.AppendChild(root);
        _open.Add(root);
        _mode = InsertionMode.BeforeHead;
    }

    private void InBeforeHead(HtmlToken token)
    {
        switch (token)
        {
            case DoctypeToken:
            case EndTagToken { TagName: not ("head" or "body" or "html" or "br") }:
                return;
            case CommentToken comment:
                InsertComment(comment);
                return;
            case TextToken text:
                if (SkipWhitespace(text, out _) is not { } rest)
                    return;
                token = rest;
                break;
            case StartTagToken { TagName: "html" }:
                InBody(token);
                return;
            case StartTagToken { TagName: "head" } tag:
                _head = Insert(tag);
                _mode = InsertionMode.InHead;
                return;
        }

        _head = Insert("head");
        Switch(InsertionMode.InHead, token);
    }

    private void InHead(HtmlToken token)
    {
        switch (token)
        {
            case DoctypeToken:
            case StartTagToken { TagName: "head" }:
                return;
            case CommentToken comment:
                InsertComment(comment);
                return;
            case TextToken text:
                TextToken? rest = SkipWhitespace(text, out string whitespace);
                InsertText(whitespace, text);
                if (rest is null)
                    return;
                token = rest;
                break;
            case StartTagToken { TagName: "html" }:
                InBody(token);
                return;
            case StartTagToken { TagName: "base" or "basefont" or "bgsound" or "link" or "meta" } tag:
                InsertEmpty(tag);
                return;
            case StartTagToken { TagName: "title" or "noframes" or "style" or "script" } tag:
                InsertTextElement(tag);
                return;
            case StartTagToken { TagName: "noscript" } tag:
                Insert(tag);
                _mode = InsertionMode.InHeadNoscript;
                return;
            case StartTagToken { TagName: "template" } tag:
                _formatting.Add(null);
                _mode = InsertionMode.InTemplate;
                _templateModes.Push(InsertionMode.InTemplate);
                Insert(tag);
                return;
            case EndTagToken { TagName: "template" }:
                if (HasOpen("template"))
                    CloseTemplate();
                return;
            case EndTagToken { TagName: "head" }:
                PopUntil("head");
                _mode = InsertionMode.AfterHead;
                return;
            case EndTagToken { TagName: not ("body" or "html" or "br") }:
                return;
        }

        PopUntil("head");
        Switch(InsertionMode.AfterHead, token);
    }

    private void CloseTemplate()
    {
        PopUntil("template");
        ClearFormatting();
        if (_templateModes.Count > 0)
            _templateModes.Pop();
        ResetMode();
    }

    private void InHeadNoscript(HtmlToken token)
    {
        switch (token)
        {
            case DoctypeToken:
            case StartTagToken { TagName: "head" or "noscript" }:
                return;
            case CommentToken:
            case StartTagToken { TagName: "basefont" or "bgsound" or "link" or "meta" or "noframes" or "style" or "html" }:
                InHead(token);
                return;
            case TextToken text:
                TextToken? rest = SkipWhitespace(text, out string whitespace);
                InsertText(whitespace, text);
                if (rest is null)
                    return;
                token = rest;
                break;
            case EndTagToken { TagName: "noscript" }:
                PopUntil("noscript");
                _mode = InsertionMode.InHead;
                return;
            case EndTagToken { TagName: not "br" }:
                return;
        }

        PopUntil("noscript");
        Switch(InsertionMode.InHead, token);
    }

    private void InAfterHead(HtmlToken token)
    {
        switch (token)
        {
            case DoctypeToken:
            case StartTagToken { TagName: "head" }:
                return;
            case CommentToken comment:
                InsertComment(comment);
                return;
            case TextToken text:
                TextToken? rest = SkipWhitespace(text, out string whitespace);
                InsertText(whitespace, text);
                if (rest is null)
                    return;
                token = rest;
                break;
            case StartTagToken { TagName: "html" }:
                InBody(token);
                return;
            case StartTagToken { TagName: "body" } tag:
                Insert(tag);
                ForbidFrameset();
                _mode = InsertionMode.InBody;
                return;
            case StartTagToken { TagName: "frameset" } tag:
                Insert(tag);
                _mode = InsertionMode.InFrameset;
                return;
            case StartTagToken
            {
                TagName: "base"
                    or "basefont"
                    or "bgsound"
                    or "link"
                    or "meta"
                    or "noframes"
                    or "script"
                    or "style"
                    or "template"
                    or "title",
            } when _head is not null:
                _open.Add(_head);
                InHead(token);
                _open.Remove(_head);
                return;
            case EndTagToken { TagName: "template" }:
                InHead(token);
                return;
            case EndTagToken { TagName: not ("body" or "html" or "br") }:
                return;
        }

        Insert("body");
        Switch(InsertionMode.InBody, token);
    }

    // The text of title, style, script and the like.
    private void InText(HtmlToken token)
    {
        if (token is TextToken text)
        {
            InsertText(text.Text, text);
            return;
        }

        if (_open.Count > 1)
            _open.RemoveAt(_open.Count - 1);
        _mode = _originalMode;
        if (token is not EndTagToken)
            Process(token);
    }

    // -------------------------------------------------------------------------
    // Tables
    // -------------------------------------------------------------------------

    private void PopToTable()
    {
        while (_open.Count > 1 && !(Current.Namespace is HtmlNamespace.Html && Current.LocalName is "table" or "template"))
            _open.RemoveAt(_open.Count - 1);
    }

    private void PopToTableBody()
    {
        while (
            _open.Count > 1
            && !(Current.Namespace is HtmlNamespace.Html && Current.LocalName is "tbody" or "tfoot" or "thead" or "template")
        )
            _open.RemoveAt(_open.Count - 1);
    }

    private void PopToRow()
    {
        while (_open.Count > 1 && !(Current.Namespace is HtmlNamespace.Html && Current.LocalName is "tr" or "template"))
            _open.RemoveAt(_open.Count - 1);
    }

    private void InTable(HtmlToken token)
    {
        switch (token)
        {
            case TextToken when IsTablePart(Current) || IsCurrent("template"):
                _tableText.Clear();
                _tableTextToken = token;
                _originalMode = _mode;
                Switch(InsertionMode.InTableText, token);
                return;
            case CommentToken comment:
                InsertComment(comment);
                return;
            case DoctypeToken:
                return;
            case StartTagToken { TagName: "caption" } tag:
                PopToTable();
                _formatting.Add(null);
                Insert(tag);
                _mode = InsertionMode.InCaption;
                return;
            case StartTagToken { TagName: "colgroup" } tag:
                PopToTable();
                Insert(tag);
                _mode = InsertionMode.InColumnGroup;
                return;
            case StartTagToken { TagName: "col" }:
                PopToTable();
                Insert("colgroup");
                Switch(InsertionMode.InColumnGroup, token);
                return;
            case StartTagToken { TagName: "tbody" or "tfoot" or "thead" } tag:
                PopToTable();
                Insert(tag);
                _mode = InsertionMode.InTableBody;
                return;
            case StartTagToken { TagName: "td" or "th" or "tr" }:
                PopToTable();
                Insert("tbody");
                Switch(InsertionMode.InTableBody, token);
                return;
            case StartTagToken { TagName: "table" }:
                if (!IsInScope("table", Scope.Table))
                    return;
                PopUntil("table");
                ResetMode();
                Process(token);
                return;
            case EndTagToken { TagName: "table" }:
                if (!IsInScope("table", Scope.Table))
                    return;
                PopUntil("table");
                ResetMode();
                return;
            case EndTagToken
            {
                TagName: "body"
                    or "caption"
                    or "col"
                    or "colgroup"
                    or "html"
                    or "tbody"
                    or "td"
                    or "tfoot"
                    or "th"
                    or "thead"
                    or "tr",
            }:
                return;
            case StartTagToken { TagName: "style" or "script" or "template" }:
            case EndTagToken { TagName: "template" }:
                InHead(token);
                return;
            case StartTagToken { TagName: "input" } tag when IsHidden(tag):
                InsertEmpty(tag);
                return;
            case StartTagToken { TagName: "form" } tag:
                if (_form is not null && !IsInTemplate)
                    return;
                InsertForm(tag);
                _open.RemoveAt(_open.Count - 1);
                return;
            case EndOfFileToken:
                InBody(token);
                return;
        }

        FosterInBody(token);
    }

    private void FosterInBody(HtmlToken token)
    {
        _isFostering = true;
        try
        {
            InBody(token);
        }
        finally
        {
            _isFostering = false;
        }
    }

    private static bool IsHidden(StartTagToken input) =>
        input.Attributes.TryGetValue("type", out string? type) && type.Equals("hidden", StringComparison.OrdinalIgnoreCase);

    private void InTableText(HtmlToken token)
    {
        if (token is TextToken text)
        {
            _tableText.Append(text.Text.Replace("\0", ""));
            return;
        }

        string all = _tableText.ToString();
        HtmlToken first = _tableTextToken!;
        _mode = _originalMode;
        if (IsWhitespace(all))
            InsertText(all, first);
        else
            FosterInBody(new TextToken(all) { Line = first.Line, Column = first.Column });
        Process(token);
    }

    private void InCaption(HtmlToken token)
    {
        switch (token)
        {
            case EndTagToken { TagName: "caption" }:
                CloseCaption();
                return;
            case StartTagToken
            {
                TagName: "caption" or "col" or "colgroup" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr",
            }:
            case EndTagToken { TagName: "table" }:
                if (CloseCaption())
                    Process(token);
                return;
            case EndTagToken
            {
                TagName: "body" or "col" or "colgroup" or "html" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr",
            }:
                return;
        }

        InBody(token);
    }

    private bool CloseCaption()
    {
        if (!IsInScope("caption", Scope.Table))
            return false;
        PopUntil("caption");
        ClearFormatting();
        _mode = InsertionMode.InTable;
        return true;
    }

    private void InColumnGroup(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text:
                TextToken? rest = SkipWhitespace(text, out string whitespace);
                InsertText(whitespace, text);
                if (rest is null)
                    return;
                token = rest;
                break;
            case CommentToken comment:
                InsertComment(comment);
                return;
            case DoctypeToken:
            case EndTagToken { TagName: "col" }:
                return;
            case StartTagToken { TagName: "html" }:
            case EndOfFileToken:
                InBody(token);
                return;
            case StartTagToken { TagName: "col" } tag:
                InsertEmpty(tag);
                return;
            case StartTagToken { TagName: "template" }:
            case EndTagToken { TagName: "template" }:
                InHead(token);
                return;
        }

        if (!IsCurrent("colgroup"))
            return;
        _open.RemoveAt(_open.Count - 1);
        _mode = InsertionMode.InTable;
        if (token is not EndTagToken { TagName: "colgroup" })
            Process(token);
    }

    private void InTableBody(HtmlToken token)
    {
        switch (token)
        {
            case StartTagToken { TagName: "tr" } tag:
                PopToTableBody();
                Insert(tag);
                _mode = InsertionMode.InRow;
                return;
            case StartTagToken { TagName: "th" or "td" }:
                PopToTableBody();
                Insert("tr");
                Switch(InsertionMode.InRow, token);
                return;
            case EndTagToken { TagName: "tbody" or "tfoot" or "thead" } tag:
                if (IsInScope(tag.TagName, Scope.Table))
                    CloseTableBody();
                return;
            case StartTagToken { TagName: "caption" or "col" or "colgroup" or "tbody" or "tfoot" or "thead" }:
            case EndTagToken { TagName: "table" }:
                if (!IsInScope("tbody", Scope.Table) && !IsInScope("thead", Scope.Table) && !IsInScope("tfoot", Scope.Table))
                    return;
                CloseTableBody();
                Process(token);
                return;
            case EndTagToken { TagName: "body" or "caption" or "col" or "colgroup" or "html" or "td" or "th" or "tr" }:
                return;
        }

        InTable(token);
    }

    private void CloseTableBody()
    {
        PopToTableBody();
        if (_open.Count > 1)
            _open.RemoveAt(_open.Count - 1);
        _mode = InsertionMode.InTable;
    }

    private void InRow(HtmlToken token)
    {
        switch (token)
        {
            case StartTagToken { TagName: "th" or "td" } tag:
                PopToRow();
                Insert(tag);
                _mode = InsertionMode.InCell;
                _formatting.Add(null);
                return;
            case EndTagToken { TagName: "tr" }:
                CloseRow();
                return;
            case StartTagToken { TagName: "caption" or "col" or "colgroup" or "tbody" or "tfoot" or "thead" or "tr" }:
            case EndTagToken { TagName: "table" }:
                if (CloseRow())
                    Process(token);
                return;
            case EndTagToken { TagName: "tbody" or "tfoot" or "thead" } tag:
                if (IsInScope(tag.TagName, Scope.Table) && CloseRow())
                    Process(token);
                return;
            case EndTagToken { TagName: "body" or "caption" or "col" or "colgroup" or "html" or "td" or "th" }:
                return;
        }

        InTable(token);
    }

    private bool CloseRow()
    {
        if (!IsInScope("tr", Scope.Table))
            return false;
        PopToRow();
        _open.RemoveAt(_open.Count - 1);
        _mode = InsertionMode.InTableBody;
        return true;
    }

    private void InCell(HtmlToken token)
    {
        switch (token)
        {
            case EndTagToken { TagName: "td" or "th" } tag:
                if (IsInScope(tag.TagName, Scope.Table))
                    CloseCell(tag.TagName);
                return;
            case StartTagToken
            {
                TagName: "caption" or "col" or "colgroup" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr",
            }:
                if (CloseCell())
                    Process(token);
                return;
            case EndTagToken { TagName: "body" or "caption" or "col" or "colgroup" or "html" }:
                return;
            case EndTagToken { TagName: "table" or "tbody" or "tfoot" or "thead" or "tr" } tag:
                if (IsInScope(tag.TagName, Scope.Table) && CloseCell())
                    Process(token);
                return;
        }

        InBody(token);
    }

    private bool CloseCell()
    {
        string? name =
            IsInScope("td", Scope.Table) ? "td"
            : IsInScope("th", Scope.Table) ? "th"
            : null;
        if (name is not null)
            CloseCell(name);
        return name is not null;
    }

    private void CloseCell(string name)
    {
        PopUntil(name);
        ClearFormatting();
        _mode = InsertionMode.InRow;
    }

    // -------------------------------------------------------------------------
    // Templates
    // -------------------------------------------------------------------------

    private void InTemplate(HtmlToken token)
    {
        switch (token)
        {
            case TextToken or CommentToken or DoctypeToken:
                InBody(token);
                return;
            case StartTagToken
            {
                TagName: "base"
                    or "basefont"
                    or "bgsound"
                    or "link"
                    or "meta"
                    or "noframes"
                    or "script"
                    or "style"
                    or "template"
                    or "title",
            }:
            case EndTagToken { TagName: "template" }:
                InHead(token);
                return;
            case StartTagToken tag:
                InsertionMode mode = tag.TagName switch
                {
                    "caption" or "colgroup" or "tbody" or "tfoot" or "thead" => InsertionMode.InTable,
                    "col" => InsertionMode.InColumnGroup,
                    "tr" => InsertionMode.InTableBody,
                    "td" or "th" => InsertionMode.InRow,
                    _ => InsertionMode.InBody,
                };
                if (_templateModes.Count > 0)
                    _templateModes.Pop();
                _templateModes.Push(mode);
                Switch(mode, token);
                return;
            case EndOfFileToken when HasOpen("template"):
                CloseTemplate();
                Process(token);
                return;
        }
    }

    // -------------------------------------------------------------------------
    // After the body, and framesets
    // -------------------------------------------------------------------------

    private void InAfterBody(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text when IsWhitespace(text.Text):
            case StartTagToken { TagName: "html" }:
                InBody(token);
                return;
            case CommentToken comment:
                InsertComment(comment, _open[0]);
                return;
            case DoctypeToken or EndOfFileToken:
                return;
            case EndTagToken { TagName: "html" }:
                if (_context is null)
                    _mode = InsertionMode.AfterAfterBody;
                return;
        }

        Switch(InsertionMode.InBody, token);
    }

    private void InAfterAfterBody(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text when IsWhitespace(text.Text):
            case StartTagToken { TagName: "html" }:
                InBody(token);
                return;
            case CommentToken comment:
                InsertComment(comment, _document);
                return;
            case DoctypeToken or EndOfFileToken:
                return;
        }

        Switch(InsertionMode.InBody, token);
    }

    private void InFrameset(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text:
                InsertText(OnlyWhitespace(text.Text), text);
                break;
            case CommentToken comment:
                InsertComment(comment);
                break;
            case StartTagToken { TagName: "html" }:
                InBody(token);
                break;
            case StartTagToken { TagName: "frameset" } tag:
                Insert(tag);
                break;
            case StartTagToken { TagName: "frame" } tag:
                InsertEmpty(tag);
                break;
            case StartTagToken { TagName: "noframes" }:
                InHead(token);
                break;
            case EndTagToken { TagName: "frameset" } when _open.Count > 1:
                _open.RemoveAt(_open.Count - 1);
                if (_context is null && !IsCurrent("frameset"))
                    _mode = InsertionMode.AfterFrameset;
                break;
        }
    }

    private void InAfterFrameset(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text:
                InsertText(OnlyWhitespace(text.Text), text);
                break;
            case CommentToken comment:
                InsertComment(comment);
                break;
            case StartTagToken { TagName: "html" }:
                InBody(token);
                break;
            case StartTagToken { TagName: "noframes" }:
                InHead(token);
                break;
            case EndTagToken { TagName: "html" }:
                _mode = InsertionMode.AfterAfterFrameset;
                break;
        }
    }

    private void InAfterAfterFrameset(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text:
                InsertText(OnlyWhitespace(text.Text), text);
                break;
            case CommentToken comment:
                InsertComment(comment, _document);
                break;
            case StartTagToken { TagName: "html" }:
                InBody(token);
                break;
            case StartTagToken { TagName: "noframes" }:
                InHead(token);
                break;
        }
    }
}
