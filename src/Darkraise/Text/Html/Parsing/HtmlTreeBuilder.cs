using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing.Tokens;

namespace Darkraise.Text.Html.Parsing;

/// <summary>
/// Consumes the token stream produced by <see cref="HtmlTokenizer"/> and constructs
/// an <see cref="HtmlDocument"/> tree following the HTML5 tree construction algorithm.
/// </summary>
/// <remarks>
/// <para>
/// The builder implements all standard insertion modes from the WHATWG HTML specification
/// (https://html.spec.whatwg.org/#tree-construction), including implicit tag generation
/// (html / head / body), the adoption agency algorithm for mis-nested formatting elements,
/// void-element auto-closing, foster parenting for mis-placed table content, and raw-text
/// mode for script / style / noscript elements.
/// </para>
/// <para>
/// Error recovery follows the spec's "any other end tag" rules. Mismatched end tags cause
/// elements to be popped from the open-element stack when
/// <see cref="HtmlParserOptions.FixNestedTags"/> is enabled. Unrecognised end tags are
/// optionally preserved as raw text nodes when
/// <see cref="HtmlParserOptions.PreserveMalformedTags"/> is <see langword="true"/>.
/// </para>
/// </remarks>
internal sealed class HtmlTreeBuilder
{
    // =========================================================================
    // Static element-category look-up tables
    // =========================================================================

    /// <summary>
    /// Formatting elements tracked by the active formatting elements list for the
    /// adoption agency algorithm (https://html.spec.whatwg.org/#formatting).
    /// </summary>
    private static readonly HashSet<string> FormattingElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "a",
        "b",
        "big",
        "code",
        "em",
        "font",
        "i",
        "nobr",
        "s",
        "small",
        "strike",
        "strong",
        "tt",
        "u",
    };

    /// <summary>
    /// Block-like elements that, when opened, cause any currently open &lt;p&gt; element to
    /// be implicitly closed first.
    /// </summary>
    private static readonly HashSet<string> PClosingElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "address",
        "article",
        "aside",
        "blockquote",
        "center",
        "details",
        "dialog",
        "dir",
        "div",
        "dl",
        "fieldset",
        "figcaption",
        "figure",
        "footer",
        "form",
        "h1",
        "h2",
        "h3",
        "h4",
        "h5",
        "h6",
        "header",
        "hgroup",
        "hr",
        "listing",
        "main",
        "menu",
        "nav",
        "ol",
        "p",
        "pre",
        "section",
        "summary",
        "table",
        "ul",
    };

    /// <summary>
    /// Table-section elements that are valid direct children of a &lt;table&gt;.
    /// </summary>
    private static readonly HashSet<string> TableSectionElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "thead",
        "tbody",
        "tfoot",
    };

    /// <summary>
    /// Table-cell elements that are valid direct children of a &lt;tr&gt;.
    /// </summary>
    private static readonly HashSet<string> TableCellElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "td",
        "th",
    };

    /// <summary>
    /// Elements whose textual content is treated as raw text by the tokenizer —
    /// no child element tags are recognised inside them.
    /// </summary>
    private static readonly HashSet<string> RawTextElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "script",
        "style",
        "title",
        "noscript",
        "noframes",
        "xmp",
        "iframe",
        "textarea",
        "plaintext",
    };

    /// <summary>
    /// Elements that are legal content of the &lt;head&gt; section.
    /// </summary>
    private static readonly HashSet<string> HeadContentElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "base",
        "basefont",
        "bgsound",
        "link",
        "meta",
        "title",
        "noframes",
        "noscript",
        "script",
        "style",
        "template",
    };

    // =========================================================================
    // Instance state
    // =========================================================================

    private readonly HtmlParserOptions _options;

    private HtmlDocument _document = new();

    /// <summary>
    /// The stack of open elements. The last entry is the current node (innermost open element).
    /// </summary>
    private readonly List<HtmlElement> _openElements = [];

    /// <summary>
    /// Active formatting elements list used by the adoption agency algorithm.
    /// A <see langword="null"/> entry acts as a scope marker.
    /// </summary>
    private readonly List<HtmlElement?> _activeFormattingElements = [];

    private InsertionMode _mode = InsertionMode.Initial;

    /// <summary>
    /// Saved insertion mode restored after leaving <see cref="InsertionMode.Text"/>
    /// or <see cref="InsertionMode.InTableText"/>.
    /// </summary>
    private InsertionMode _originalMode = InsertionMode.Initial;

    /// <summary>Cached reference to the &lt;head&gt; element once it has been inserted.</summary>
    private HtmlElement? _headElement;

    /// <summary>
    /// When <see langword="true"/>, newly inserted nodes are directed to the foster parent
    /// instead of the current node (used inside table elements for out-of-place content).
    /// </summary>
    private bool _fosterParentingEnabled;

    /// <summary>
    /// Text characters accumulated while in <see cref="InsertionMode.InTableText"/>.
    /// Flushed as a batch when the first non-text token arrives.
    /// </summary>
    private readonly List<string> _pendingTableText = [];

    // =========================================================================
    // Construction
    // =========================================================================

    /// <summary>
    /// Initialises a new <see cref="HtmlTreeBuilder"/> with the given parser options.
    /// </summary>
    /// <param name="options">
    /// Parser configuration. Pass <see cref="HtmlParser.DefaultOptions"/> for defaults.
    /// </param>
    internal HtmlTreeBuilder(HtmlParserOptions options)
    {
        _options = options;
    }

    // =========================================================================
    // Public interface (called by HtmlParser)
    // =========================================================================

    /// <summary>
    /// Processes all tokens from <paramref name="tokens"/> and returns the resulting document.
    /// Individual token errors are swallowed so that parsing always produces a partial document
    /// rather than throwing.
    /// </summary>
    internal HtmlDocument Build(IEnumerable<HtmlToken> tokens)
    {
        ResetState();

        foreach (var token in tokens)
        {
            try
            {
                if (token.Type == TokenType.EndOfFile)
                {
                    FinishBeforeBody(token);
                    break;
                }

                DispatchToken(token);
            }
            catch
            {
                // The HTML5 spec requires graceful recovery from individual token errors.
            }
        }

        // Spec "stop parsing": implicitly close every element still on the stack.
        _openElements.Clear();
        return _document;
    }

    // The elements left open are closed first so that the implicit body lands under html.
    private void FinishBeforeBody(HtmlToken endOfFile)
    {
        if (_mode == InsertionMode.Text)
        {
            PopCurrentElement();
            _mode = _originalMode;
        }

        if (_mode == InsertionMode.InHead && _headElement is not null)
        {
            while (_openElements.Count > 0 && !ReferenceEquals(_openElements[^1], _headElement))
            {
                PopCurrentElement();
            }
        }

        if (_mode == InsertionMode.AfterHead)
        {
            while (_openElements.Count > 1)
            {
                PopCurrentElement();
            }
        }

        if (
            _mode
            is InsertionMode.Initial
                or InsertionMode.BeforeHtml
                or InsertionMode.BeforeHead
                or InsertionMode.InHead
                or InsertionMode.InHeadNoscript
                or InsertionMode.AfterHead
        )
        {
            DispatchToken(endOfFile);
        }
    }

    /// <summary>
    /// Parses <paramref name="tokens"/> as an HTML fragment rooted at
    /// <paramref name="contextElement"/> (or a generic &lt;body&gt; when
    /// <see langword="null"/>), and returns the containing document.
    /// </summary>
    internal HtmlDocument BuildFragment(IEnumerable<HtmlToken> tokens, HtmlElement? contextElement)
    {
        ResetState();
        _mode = InsertionMode.InBody;

        // Seed the stack with a synthetic html > body wrapper so the builder always
        // has a valid insertion point regardless of the fragment content.
        var htmlEl = _document.CreateElement("html");
        _document.AppendChild(htmlEl);
        _openElements.Add(htmlEl);

        var bodyEl = _document.CreateElement("body");
        htmlEl.AppendChild(bodyEl);
        _openElements.Add(bodyEl);

        if (contextElement is not null)
        {
            var ctx = _document.CreateElement(contextElement.LocalName);
            bodyEl.AppendChild(ctx);
            _openElements.Add(ctx);
        }

        foreach (var token in tokens)
        {
            try
            {
                if (token.Type == TokenType.EndOfFile)
                {
                    break;
                }

                DispatchToken(token);
            }
            catch
            {
                // Graceful recovery.
            }
        }

        _openElements.Clear();
        return _document;
    }

    // =========================================================================
    // State reset
    // =========================================================================

    private void ResetState()
    {
        _document = new HtmlDocument();
        _openElements.Clear();
        _activeFormattingElements.Clear();
        _pendingTableText.Clear();
        _mode = InsertionMode.Initial;
        _originalMode = InsertionMode.Initial;
        _headElement = null;
        _fosterParentingEnabled = false;
    }

    // =========================================================================
    // Token dispatch
    // =========================================================================

    private void DispatchToken(HtmlToken token)
    {
        switch (_mode)
        {
            case InsertionMode.Initial:
                ProcessInitial(token);
                break;
            case InsertionMode.BeforeHtml:
                ProcessBeforeHtml(token);
                break;
            case InsertionMode.BeforeHead:
                ProcessBeforeHead(token);
                break;
            case InsertionMode.InHead:
                ProcessInHead(token);
                break;
            case InsertionMode.InHeadNoscript:
                ProcessInHeadNoscript(token);
                break;
            case InsertionMode.AfterHead:
                ProcessAfterHead(token);
                break;
            case InsertionMode.InBody:
                ProcessInBody(token);
                break;
            case InsertionMode.Text:
                ProcessText(token);
                break;
            case InsertionMode.InTable:
                ProcessInTable(token);
                break;
            case InsertionMode.InTableText:
                ProcessInTableText(token);
                break;
            case InsertionMode.InCaption:
                ProcessInCaption(token);
                break;
            case InsertionMode.InColumnGroup:
                ProcessInColumnGroup(token);
                break;
            case InsertionMode.InTableBody:
                ProcessInTableBody(token);
                break;
            case InsertionMode.InRow:
                ProcessInRow(token);
                break;
            case InsertionMode.InCell:
                ProcessInCell(token);
                break;
            case InsertionMode.InSelect:
                ProcessInSelect(token);
                break;
            case InsertionMode.InSelectInTable:
                ProcessInSelectInTable(token);
                break;
            case InsertionMode.AfterBody:
                ProcessAfterBody(token);
                break;
            case InsertionMode.InFrameset:
                ProcessInFrameset(token);
                break;
            case InsertionMode.AfterFrameset:
                ProcessAfterFrameset(token);
                break;
            case InsertionMode.AfterAfterBody:
            case InsertionMode.AfterAfterFrameset:
                ProcessAfterAfterBody(token);
                break;
            default:
                ProcessInBody(token);
                break;
        }
    }

    // =========================================================================
    // Insertion mode: Initial
    // =========================================================================

    private void ProcessInitial(HtmlToken token)
    {
        if (token is DoctypeToken doctypeToken)
        {
            var doctype = _document.CreateDocumentType(
                doctypeToken.Name ?? "html",
                doctypeToken.PublicId ?? string.Empty,
                doctypeToken.SystemId ?? string.Empty
            );
            _document.AppendChild(doctype);
            _mode = InsertionMode.BeforeHtml;
            return;
        }

        // Anything else — switch to BeforeHtml (implicit doctype) and reprocess.
        _mode = InsertionMode.BeforeHtml;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: BeforeHtml
    // =========================================================================

    private void ProcessBeforeHtml(HtmlToken token)
    {
        if (token is StartTagToken { TagName: "html" } htmlTag)
        {
            var htmlElement = CreateElementFromTag(htmlTag);
            _document.AppendChild(htmlElement);
            _openElements.Add(htmlElement);
            _mode = InsertionMode.BeforeHead;
            return;
        }

        if (token is EndTagToken endBefore && endBefore.TagName is not ("head" or "body" or "html" or "br"))
        {
            return; // Parse error — ignore.
        }

        // Anything else — insert an implicit <html> and reprocess.
        var implicitHtml = _document.CreateElement("html");
        _document.AppendChild(implicitHtml);
        _openElements.Add(implicitHtml);
        _mode = InsertionMode.BeforeHead;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: BeforeHead
    // =========================================================================

    private void ProcessBeforeHead(HtmlToken token)
    {
        if (IsWhitespaceTextToken(token))
        {
            return; // Ignore inter-element whitespace before <head>.
        }

        if (token is CommentToken commentBeforeHead)
        {
            InsertComment(commentBeforeHead.Data);
            return;
        }

        if (token is StartTagToken { TagName: "html" } htmlBeforeHead)
        {
            ProcessInBody(htmlBeforeHead);
            return;
        }

        if (token is StartTagToken { TagName: "head" } headTag)
        {
            _headElement = InsertElement(headTag);
            _mode = InsertionMode.InHead;
            return;
        }

        if (token is EndTagToken endBeforeHead && endBeforeHead.TagName is not ("head" or "body" or "html" or "br"))
        {
            return; // Parse error — ignore.
        }

        // Anything else — insert an implicit <head> and reprocess.
        _headElement = InsertElementByTagName("head");
        _mode = InsertionMode.InHead;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: InHead
    // =========================================================================

    private void ProcessInHead(HtmlToken token)
    {
        if (IsWhitespaceTextToken(token))
        {
            InsertWhitespaceText((TextToken)token);
            return;
        }

        if (token is CommentToken commentInHead)
        {
            InsertComment(commentInHead.Data);
            return;
        }

        if (token is DoctypeToken)
        {
            return; // Parse error — ignore.
        }

        if (token is StartTagToken { TagName: "html" } htmlInHead)
        {
            ProcessInBody(htmlInHead);
            return;
        }

        if (token is StartTagToken startInHead)
        {
            var name = startInHead.TagName;

            if (name == "noscript")
            {
                InsertElement(startInHead);
                _mode = InsertionMode.InHeadNoscript;
                return;
            }

            if (name == "template")
            {
                InsertElement(startInHead);
                return;
            }

            if (HeadContentElements.Contains(name))
            {
                if (RawTextElements.Contains(name))
                {
                    InsertElement(startInHead);
                    _originalMode = _mode;
                    _mode = InsertionMode.Text;
                    return;
                }

                var headChild = InsertElement(startInHead);

                // Void elements and explicit self-closes are immediately popped.
                if (headChild.IsVoidElement || startInHead.IsSelfClosing)
                {
                    PopCurrentElement();
                }

                return;
            }
        }

        if (token is EndTagToken { TagName: "head" })
        {
            PopCurrentElement();
            _mode = InsertionMode.AfterHead;
            return;
        }

        if (token is EndTagToken { TagName: "template" })
        {
            if (HasOpenElement("template"))
            {
                GenerateImpliedEndTags();
                PopUntilTagPopped("template");
            }

            return;
        }

        if (token is EndTagToken endInHead && endInHead.TagName is "body" or "html" or "br")
        {
            // Implicitly close <head> and reprocess in AfterHead.
            PopCurrentElement();
            _mode = InsertionMode.AfterHead;
            DispatchToken(token);
            return;
        }

        if (token is EndTagToken)
        {
            return; // Parse error — ignore stray end tags in head.
        }

        // Anything else — close <head> implicitly and reprocess.
        PopCurrentElement();
        _mode = InsertionMode.AfterHead;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: InHeadNoscript
    // =========================================================================

    private void ProcessInHeadNoscript(HtmlToken token)
    {
        if (token is DoctypeToken)
        {
            return;
        }

        if (token is StartTagToken { TagName: "html" } htmlNoscript)
        {
            ProcessInBody(htmlNoscript);
            return;
        }

        if (token is EndTagToken { TagName: "noscript" })
        {
            PopCurrentElement();
            _mode = InsertionMode.InHead;
            return;
        }

        // Whitespace, comments, and certain head-legal tags are delegated to InHead.
        if (
            IsWhitespaceTextToken(token)
            || token is CommentToken
            || (
                token is StartTagToken noscriptChild
                && noscriptChild.TagName is "basefont" or "bgsound" or "link" or "meta" or "noframes" or "style"
            )
        )
        {
            ProcessInHead(token);
            return;
        }

        if (token is StartTagToken noscriptIgnore && noscriptIgnore.TagName is "head" or "noscript")
        {
            return; // Parse error — ignore.
        }

        // Anything else — close <noscript> and reprocess in InHead.
        PopCurrentElement();
        _mode = InsertionMode.InHead;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: AfterHead
    // =========================================================================

    private void ProcessAfterHead(HtmlToken token)
    {
        if (IsWhitespaceTextToken(token))
        {
            InsertWhitespaceText((TextToken)token);
            return;
        }

        if (token is CommentToken commentAfterHead)
        {
            InsertComment(commentAfterHead.Data);
            return;
        }

        if (token is DoctypeToken)
        {
            return;
        }

        if (token is StartTagToken { TagName: "html" } htmlAfterHead)
        {
            ProcessInBody(htmlAfterHead);
            return;
        }

        if (token is StartTagToken { TagName: "body" } bodyTag)
        {
            InsertElement(bodyTag);
            _mode = InsertionMode.InBody;
            return;
        }

        if (token is StartTagToken { TagName: "frameset" } framesetTag)
        {
            InsertElement(framesetTag);
            _mode = InsertionMode.InFrameset;
            return;
        }

        if (token is StartTagToken afterHeadStart && HeadContentElements.Contains(afterHeadStart.TagName))
        {
            // Re-open head (best-effort), process the head-content tag, then remove head again.
            if (_headElement is not null)
            {
                _openElements.Add(_headElement);
            }

            ProcessInHead(token);

            if (_headElement is not null)
            {
                _openElements.Remove(_headElement);
            }

            return;
        }

        if (token is EndTagToken endAfterHead && endAfterHead.TagName is not ("body" or "html" or "br"))
        {
            return; // Parse error — ignore.
        }

        // Anything else — insert an implicit <body> and reprocess.
        InsertElementByTagName("body");
        _mode = InsertionMode.InBody;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: InBody
    // =========================================================================

    private void ProcessInBody(HtmlToken token)
    {
        switch (token)
        {
            case TextToken textToken:
                ProcessBodyText(textToken);
                return;
            case CommentToken commentInBody:
                InsertComment(commentInBody.Data);
                return;
            case DoctypeToken:
                return; // Parse error — ignore.
            case StartTagToken startInBody:
                ProcessBodyStartTag(startInBody);
                return;
            case EndTagToken endInBody:
                ProcessBodyEndTag(endInBody);
                return;
        }
    }

    // -------------------------------------------------------------------------
    // InBody — text
    // -------------------------------------------------------------------------

    private void ProcessBodyText(TextToken text)
    {
        var content = text.Text;

        if (_options.TrimWhitespace)
        {
            content = content.Trim();
            if (content.Length == 0)
            {
                return;
            }
        }
        else if (text.IsWhitespace && _openElements.Count == 0)
        {
            return; // Discard whitespace before any open element exists.
        }

        ReconstructActiveFormattingElements();

        // Merge into a trailing text node of the current element when possible to avoid
        // creating many tiny adjacent text nodes.
        var current = CurrentNode;
        if (current is not null && current._lastChild is HtmlTextNode existingText)
        {
            existingText.Text += content;
        }
        else
        {
            InsertNode(_document.CreateTextNode(content));
        }
    }

    // -------------------------------------------------------------------------
    // InBody — start tags
    // -------------------------------------------------------------------------

    private void ProcessBodyStartTag(StartTagToken tag)
    {
        var name = tag.TagName;

        switch (name)
        {
            // --- <html>: merge missing attributes into the existing html element ---
            case "html":
                if (_openElements.Count > 0)
                {
                    MergeAttributes(tag, _openElements[0]);
                }

                return;

            // --- <body>: merge missing attributes into the existing body element ---
            case "body":
                var bodyEl = FindOpenElement("body");
                if (bodyEl is not null)
                {
                    MergeAttributes(tag, bodyEl);
                }

                return;

            // --- Headings ---
            case "h1"
            or "h2"
            or "h3"
            or "h4"
            or "h5"
            or "h6":
                ClosePElementInScope();
                // Close any already-open heading of any level.
                if (
                    HasOpenElementInScope("h1")
                    || HasOpenElementInScope("h2")
                    || HasOpenElementInScope("h3")
                    || HasOpenElementInScope("h4")
                    || HasOpenElementInScope("h5")
                    || HasOpenElementInScope("h6")
                )
                {
                    GenerateImpliedEndTags();
                    PopCurrentElement();
                }

                InsertElement(tag);
                return;

            // --- List items ---
            case "li":
                ClosePElementInScope();
                if (HasOpenElement("li"))
                {
                    GenerateImpliedEndTags("li");
                    PopUntilTagPopped("li");
                }

                InsertElement(tag);
                return;

            case "dt"
            or "dd":
                ClosePElementInScope();
                if (HasOpenElement(name))
                {
                    GenerateImpliedEndTags(name);
                    PopUntilTagPopped(name);
                }

                InsertElement(tag);
                return;

            // --- Block elements that implicitly close <p> ---
            case var _ when PClosingElements.Contains(name):
                ClosePElementInScope();
                InsertElement(tag);
                return;

            // --- Void elements: insert and immediately pop ---
            case var _ when HtmlConstants.VoidElements.Contains(name) && _options.AutoCloseVoidElements:
                InsertElement(tag);
                PopCurrentElement();
                return;

            // --- Raw-text elements (script, style, noscript …) ---
            case var _ when RawTextElements.Contains(name):
                InsertElement(tag);
                _originalMode = _mode;
                _mode = InsertionMode.Text;
                return;

            // --- Formatting elements (b, i, em, strong …) ---
            case var _ when FormattingElements.Contains(name):
                ReconstructActiveFormattingElements();
                var fmtEl = InsertElement(tag);
                PushActiveFormattingElement(fmtEl);
                return;

            // --- <table> ---
            case "table":
                ClosePElementInScope();
                InsertElement(tag);
                _mode = InsertionMode.InTable;
                return;

            // --- <select> ---
            case "select":
                ReconstructActiveFormattingElements();
                InsertElement(tag);
                _mode = IsInsideTableContext() ? InsertionMode.InSelectInTable : InsertionMode.InSelect;
                return;

            // --- <option> / <optgroup> ---
            case "option"
            or "optgroup":
                if (CurrentNode?.LocalName is "option")
                {
                    PopCurrentElement();
                }

                ReconstructActiveFormattingElements();
                InsertElement(tag);
                return;

            // --- <frameset> ---
            case "frameset":
                InsertElement(tag);
                _mode = InsertionMode.InFrameset;
                return;

            // --- <form> ---
            case "form":
                ClosePElementInScope();
                InsertElement(tag);
                return;

            // --- Explicit self-closing (XHTML / XML syntax) ---
            case var _ when tag.IsSelfClosing && _options.AutoCloseVoidElements:
                InsertElement(tag);
                PopCurrentElement();
                return;

            // --- Any other start tag ---
            default:
                ReconstructActiveFormattingElements();
                InsertElement(tag);
                return;
        }
    }

    // -------------------------------------------------------------------------
    // InBody — end tags
    // -------------------------------------------------------------------------

    private void ProcessBodyEndTag(EndTagToken tag)
    {
        var name = tag.TagName;

        switch (name)
        {
            case "body":
                if (!HasOpenElement("body"))
                {
                    return; // Parse error — ignore.
                }

                _mode = InsertionMode.AfterBody;
                return;

            case "html":
                if (!HasOpenElement("body"))
                {
                    return;
                }

                _mode = InsertionMode.AfterBody;
                DispatchToken(tag); // reprocess as AfterBody
                return;

            case "h1"
            or "h2"
            or "h3"
            or "h4"
            or "h5"
            or "h6":
                if (
                    !HasOpenElementInScope("h1")
                    && !HasOpenElementInScope("h2")
                    && !HasOpenElementInScope("h3")
                    && !HasOpenElementInScope("h4")
                    && !HasOpenElementInScope("h5")
                    && !HasOpenElementInScope("h6")
                )
                {
                    return; // Parse error.
                }

                GenerateImpliedEndTags();
                PopUntilTagPopped(name);
                return;

            case "li":
                if (!HasOpenElementInScope("li"))
                {
                    return;
                }

                GenerateImpliedEndTags("li");
                PopUntilTagPopped("li");
                return;

            case "dt"
            or "dd":
                if (!HasOpenElementInScope(name))
                {
                    return;
                }

                GenerateImpliedEndTags(name);
                PopUntilTagPopped(name);
                return;

            case "p":
                if (!HasOpenElementInScope("p"))
                {
                    // Insert an implied <p> then immediately close it.
                    InsertElementByTagName("p");
                }

                ClosePElementInScope();
                return;

            case var _ when FormattingElements.Contains(name):
                RunAdoptionAgency(name);
                return;

            case "br":
                // </br> is treated as <br> per the spec.
                if (_options.PreserveMalformedTags)
                {
                    InsertNode(_document.CreateTextNode("</br>"));
                }
                else
                {
                    InsertElementByTagName("br");
                    PopCurrentElement();
                }

                return;

            default:
                CloseElementInBody(name);
                return;
        }
    }

    // =========================================================================
    // Insertion mode: Text
    // =========================================================================

    private void ProcessText(HtmlToken token)
    {
        if (token is TextToken textInText)
        {
            var content = textInText.Text;
            var current = CurrentNode;
            if (current is not null && current._lastChild is HtmlTextNode existingText)
            {
                existingText.Text += content;
            }
            else
            {
                InsertNode(_document.CreateTextNode(content));
            }

            return;
        }

        if (token is EndTagToken)
        {
            // End tag closes the raw-text element (e.g. </script>, </style>).
            PopCurrentElement();
            _mode = _originalMode;
            return;
        }

        // Any other token type — exit text mode and reprocess.
        _mode = _originalMode;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: InTable
    // =========================================================================

    private void ProcessInTable(HtmlToken token)
    {
        if (token is CommentToken commentInTable)
        {
            InsertComment(commentInTable.Data);
            return;
        }

        if (token is DoctypeToken)
        {
            return; // Parse error — ignore.
        }

        if (token is TextToken textInTable)
        {
            // Accumulate characters to be flushed as a batch.
            _pendingTableText.Add(textInTable.Text);
            _originalMode = _mode;
            _mode = InsertionMode.InTableText;
            return;
        }

        if (token is StartTagToken startInTable)
        {
            var name = startInTable.TagName;

            switch (name)
            {
                case "caption":
                    ClearStackBackToTableContext();
                    PushActiveFormattingMarker();
                    InsertElement(startInTable);
                    _mode = InsertionMode.InCaption;
                    return;

                case "colgroup":
                    ClearStackBackToTableContext();
                    InsertElement(startInTable);
                    _mode = InsertionMode.InColumnGroup;
                    return;

                case "col":
                    ClearStackBackToTableContext();
                    InsertElementByTagName("colgroup");
                    _mode = InsertionMode.InColumnGroup;
                    DispatchToken(token);
                    return;

                case var _ when TableSectionElements.Contains(name):
                    ClearStackBackToTableContext();
                    InsertElement(startInTable);
                    _mode = InsertionMode.InTableBody;
                    return;

                case "tr":
                    ClearStackBackToTableContext();
                    InsertElementByTagName("tbody");
                    _mode = InsertionMode.InTableBody;
                    DispatchToken(token);
                    return;

                case var _ when TableCellElements.Contains(name):
                    ProcessInTableBody(token);
                    return;

                case "table":
                    if (HasOpenElement("table"))
                    {
                        PopUntilTagPopped("table");
                        ResetInsertionModeAppropriately();
                        DispatchToken(token);
                    }

                    return;

                case "style"
                or "script"
                or "template":
                    ProcessInHead(token);
                    return;

                case "input":
                    // Only hidden inputs are allowed without foster parenting.
                    startInTable.Attributes.TryGetValue("type", out var inputType);
                    if (string.Equals(inputType, "hidden", StringComparison.OrdinalIgnoreCase))
                    {
                        InsertElement(startInTable);
                        PopCurrentElement();
                        return;
                    }

                    goto default;

                case "form":
                    InsertElement(startInTable);
                    PopCurrentElement();
                    return;

                default:
                    // Foster-parent any content that cannot legally appear in a table.
                    _fosterParentingEnabled = true;
                    ProcessInBody(token);
                    _fosterParentingEnabled = false;
                    return;
            }
        }

        if (token is EndTagToken endInTable)
        {
            var name = endInTable.TagName;

            if (name == "table")
            {
                if (HasOpenElement("table"))
                {
                    PopUntilTagPopped("table");
                    ResetInsertionModeAppropriately();
                }

                return;
            }

            if (
                name
                is "body"
                    or "caption"
                    or "col"
                    or "colgroup"
                    or "html"
                    or "tbody"
                    or "td"
                    or "tfoot"
                    or "th"
                    or "thead"
                    or "tr"
            )
            {
                return; // Parse error — ignore.
            }

            _fosterParentingEnabled = true;
            ProcessInBody(token);
            _fosterParentingEnabled = false;
        }
    }

    // =========================================================================
    // Insertion mode: InTableText
    // =========================================================================

    private void ProcessInTableText(HtmlToken token)
    {
        if (token is TextToken moreText)
        {
            _pendingTableText.Add(moreText.Text);
            return;
        }

        // Flush the accumulated text batch.
        var combined = string.Concat(_pendingTableText);
        _pendingTableText.Clear();

        if (combined.Length > 0 && (!_options.TrimWhitespace || !string.IsNullOrWhiteSpace(combined)))
        {
            if (string.IsNullOrWhiteSpace(combined))
            {
                // Pure whitespace inside a table — insert directly without foster parenting.
                InsertNode(_document.CreateTextNode(combined));
            }
            else
            {
                // Non-whitespace text — foster-parent it outside the table.
                _fosterParentingEnabled = true;
                InsertNode(_document.CreateTextNode(combined));
                _fosterParentingEnabled = false;
            }
        }

        _mode = _originalMode;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: InCaption
    // =========================================================================

    private void ProcessInCaption(HtmlToken token)
    {
        if (token is EndTagToken { TagName: "caption" })
        {
            if (HasOpenElementInScope("caption"))
            {
                GenerateImpliedEndTags();
                PopUntilTagPopped("caption");
            }

            ClearActiveFormattingElementsToMarker();
            _mode = InsertionMode.InTable;
            return;
        }

        if (
            token is StartTagToken captionStart
            && captionStart.TagName is "caption" or "col" or "colgroup" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr"
        )
        {
            if (HasOpenElementInScope("caption"))
            {
                GenerateImpliedEndTags();
                PopUntilTagPopped("caption");
                ClearActiveFormattingElementsToMarker();
                _mode = InsertionMode.InTable;
                DispatchToken(token);
            }

            return;
        }

        if (
            token is EndTagToken endCaption
            && endCaption.TagName
                is "table"
                    or "tbody"
                    or "tfoot"
                    or "thead"
                    or "tr"
                    or "td"
                    or "th"
                    or "body"
                    or "col"
                    or "colgroup"
                    or "html"
        )
        {
            if (HasOpenElementInScope("caption"))
            {
                GenerateImpliedEndTags();
                PopUntilTagPopped("caption");
                ClearActiveFormattingElementsToMarker();
                _mode = InsertionMode.InTable;
                DispatchToken(token);
            }

            return;
        }

        ProcessInBody(token);
    }

    // =========================================================================
    // Insertion mode: InColumnGroup
    // =========================================================================

    private void ProcessInColumnGroup(HtmlToken token)
    {
        if (IsWhitespaceTextToken(token))
        {
            InsertWhitespaceText((TextToken)token);
            return;
        }

        if (token is CommentToken commentColGroup)
        {
            InsertComment(commentColGroup.Data);
            return;
        }

        if (token is DoctypeToken)
        {
            return;
        }

        if (token is StartTagToken { TagName: "html" } htmlColGroup)
        {
            ProcessInBody(htmlColGroup);
            return;
        }

        if (token is StartTagToken { TagName: "col" } colTag)
        {
            InsertElement(colTag);
            PopCurrentElement();
            return;
        }

        if (token is EndTagToken { TagName: "colgroup" })
        {
            if (CurrentNode?.LocalName == "colgroup")
            {
                PopCurrentElement();
            }

            _mode = InsertionMode.InTable;
            return;
        }

        if (token is EndTagToken { TagName: "col" })
        {
            return; // Parse error — ignore.
        }

        if (token is StartTagToken { TagName: "template" } or EndTagToken { TagName: "template" })
        {
            ProcessInHead(token);
            return;
        }

        // Anything else — close <colgroup> and reprocess in InTable.
        if (CurrentNode?.LocalName == "colgroup")
        {
            PopCurrentElement();
        }

        _mode = InsertionMode.InTable;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: InTableBody
    // =========================================================================

    private void ProcessInTableBody(HtmlToken token)
    {
        if (token is StartTagToken { TagName: "tr" } trTag)
        {
            ClearStackBackToTableBodyContext();
            InsertElement(trTag);
            _mode = InsertionMode.InRow;
            return;
        }

        if (token is StartTagToken cellStart && TableCellElements.Contains(cellStart.TagName))
        {
            // Imply a <tr> before the cell.
            ClearStackBackToTableBodyContext();
            InsertElementByTagName("tr");
            _mode = InsertionMode.InRow;
            DispatchToken(token);
            return;
        }

        if (
            token is StartTagToken sectionOrCaption
            && (sectionOrCaption.TagName == "caption" || TableSectionElements.Contains(sectionOrCaption.TagName))
        )
        {
            if (HasOpenElementInTableScope("tbody") || HasOpenElementInTableScope("thead") || HasOpenElementInTableScope("tfoot"))
            {
                ClearStackBackToTableBodyContext();
                PopCurrentElement();
                _mode = InsertionMode.InTable;
                DispatchToken(token);
            }

            return;
        }

        if (token is EndTagToken endSection && TableSectionElements.Contains(endSection.TagName))
        {
            if (HasOpenElementInTableScope(endSection.TagName))
            {
                ClearStackBackToTableBodyContext();
                PopCurrentElement();
                _mode = InsertionMode.InTable;
            }

            return;
        }

        if (token is EndTagToken { TagName: "table" })
        {
            if (HasOpenElementInTableScope("tbody") || HasOpenElementInTableScope("thead") || HasOpenElementInTableScope("tfoot"))
            {
                ClearStackBackToTableBodyContext();
                PopCurrentElement();
                _mode = InsertionMode.InTable;
                DispatchToken(token);
            }

            return;
        }

        if (
            token is EndTagToken endSkip
            && endSkip.TagName is "body" or "caption" or "col" or "colgroup" or "html" or "td" or "th" or "tr"
        )
        {
            return; // Parse error — ignore.
        }

        ProcessInTable(token);
    }

    // =========================================================================
    // Insertion mode: InRow
    // =========================================================================

    private void ProcessInRow(HtmlToken token)
    {
        if (token is StartTagToken cellStart && TableCellElements.Contains(cellStart.TagName))
        {
            ClearStackBackToTableRowContext();
            InsertElement(cellStart);
            _mode = InsertionMode.InCell;
            PushActiveFormattingMarker();
            return;
        }

        if (
            token is StartTagToken rowBlock
            && rowBlock.TagName is "caption" or "col" or "colgroup" or "tbody" or "tfoot" or "thead" or "tr"
        )
        {
            CloseTableRow();
            DispatchToken(token);
            return;
        }

        if (token is EndTagToken { TagName: "tr" })
        {
            CloseTableRow();
            return;
        }

        if (token is EndTagToken { TagName: "table" })
        {
            CloseTableRow();
            DispatchToken(token);
            return;
        }

        if (
            token is EndTagToken endSection
            && (endSection.TagName == "tbody" || endSection.TagName == "tfoot" || endSection.TagName == "thead")
        )
        {
            if (HasOpenElementInTableScope(endSection.TagName))
            {
                CloseTableRow();
                DispatchToken(token);
            }

            return;
        }

        if (
            token is EndTagToken endIgnore
            && endIgnore.TagName is "body" or "caption" or "col" or "colgroup" or "html" or "td" or "th"
        )
        {
            return; // Parse error — ignore.
        }

        ProcessInTable(token);
    }

    // =========================================================================
    // Insertion mode: InCell
    // =========================================================================

    private void ProcessInCell(HtmlToken token)
    {
        if (token is EndTagToken endCell && TableCellElements.Contains(endCell.TagName))
        {
            if (HasOpenElementInScope(endCell.TagName))
            {
                GenerateImpliedEndTags();
                PopUntilTagPopped(endCell.TagName);
                ClearActiveFormattingElementsToMarker();
                _mode = InsertionMode.InRow;
            }

            return;
        }

        if (
            token is StartTagToken cellCloser
            && cellCloser.TagName is "caption" or "col" or "colgroup" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr"
        )
        {
            if (HasOpenElementInTableScope("td") || HasOpenElementInTableScope("th"))
            {
                CloseTableCell();
                DispatchToken(token);
            }

            return;
        }

        if (token is EndTagToken { TagName: "table" })
        {
            if (HasOpenElementInTableScope("td") || HasOpenElementInTableScope("th"))
            {
                CloseTableCell();
                DispatchToken(token);
            }

            return;
        }

        if (token is EndTagToken endSection && endSection.TagName is "tbody" or "tfoot" or "thead")
        {
            if (HasOpenElementInTableScope(endSection.TagName))
            {
                CloseTableCell();
                DispatchToken(token);
            }

            return;
        }

        if (token is EndTagToken endIgnore && endIgnore.TagName is "body" or "caption" or "col" or "colgroup" or "html")
        {
            return; // Parse error — ignore.
        }

        ProcessInBody(token);
    }

    // =========================================================================
    // Insertion mode: InSelect
    // =========================================================================

    private void ProcessInSelect(HtmlToken token)
    {
        if (token is TextToken textSelect)
        {
            InsertNode(_document.CreateTextNode(textSelect.Text));
            return;
        }

        if (token is CommentToken commentSelect)
        {
            InsertComment(commentSelect.Data);
            return;
        }

        if (token is DoctypeToken)
        {
            return;
        }

        if (token is StartTagToken startSelect)
        {
            var name = startSelect.TagName;

            if (name == "html")
            {
                ProcessInBody(startSelect);
                return;
            }

            if (name == "option")
            {
                if (CurrentNode?.LocalName == "option")
                {
                    PopCurrentElement();
                }

                InsertElement(startSelect);
                return;
            }

            if (name == "optgroup")
            {
                if (CurrentNode?.LocalName == "option")
                {
                    PopCurrentElement();
                }

                if (CurrentNode?.LocalName == "optgroup")
                {
                    PopCurrentElement();
                }

                InsertElement(startSelect);
                return;
            }

            if (name == "select")
            {
                if (HasOpenElementInSelectScope("select"))
                {
                    PopUntilTagPopped("select");
                    ResetInsertionModeAppropriately();
                }

                return;
            }

            if (name is "input" or "keygen" or "textarea")
            {
                if (HasOpenElementInSelectScope("select"))
                {
                    PopUntilTagPopped("select");
                    ResetInsertionModeAppropriately();
                    DispatchToken(token);
                }

                return;
            }

            if (name is "script" or "template")
            {
                ProcessInHead(token);
                return;
            }

            return; // Parse error — ignore.
        }

        if (token is EndTagToken endSelect)
        {
            var name = endSelect.TagName;

            if (name == "optgroup")
            {
                if (CurrentNode?.LocalName == "option" && _openElements.Count >= 2 && _openElements[^2].LocalName == "optgroup")
                {
                    PopCurrentElement(); // pop <option>
                }

                if (CurrentNode?.LocalName == "optgroup")
                {
                    PopCurrentElement();
                }

                return;
            }

            if (name == "option")
            {
                if (CurrentNode?.LocalName == "option")
                {
                    PopCurrentElement();
                }

                return;
            }

            if (name == "select")
            {
                if (HasOpenElementInSelectScope("select"))
                {
                    PopUntilTagPopped("select");
                    ResetInsertionModeAppropriately();
                }

                return;
            }

            if (name == "template")
            {
                ProcessInHead(token);
                return;
            }

            return; // Parse error — ignore.
        }
    }

    // =========================================================================
    // Insertion mode: InSelectInTable
    // =========================================================================

    private void ProcessInSelectInTable(HtmlToken token)
    {
        if (
            token is StartTagToken startSit
            && startSit.TagName is "caption" or "table" or "tbody" or "tfoot" or "thead" or "tr" or "td" or "th"
        )
        {
            PopUntilTagPopped("select");
            ResetInsertionModeAppropriately();
            DispatchToken(token);
            return;
        }

        if (
            token is EndTagToken endSit
            && endSit.TagName is "caption" or "table" or "tbody" or "tfoot" or "thead" or "tr" or "td" or "th"
        )
        {
            if (HasOpenElementInTableScope(endSit.TagName))
            {
                PopUntilTagPopped("select");
                ResetInsertionModeAppropriately();
                DispatchToken(token);
            }

            return;
        }

        ProcessInSelect(token);
    }

    // =========================================================================
    // Insertion mode: AfterBody
    // =========================================================================

    private void ProcessAfterBody(HtmlToken token)
    {
        if (IsWhitespaceTextToken(token))
        {
            ProcessInBody(token);
            return;
        }

        if (token is CommentToken commentAfterBody)
        {
            // Spec: comment is appended as the last child of the html element.
            var target = _openElements.Count > 0 ? (HtmlNode)_openElements[0] : _document;
            target.AppendChild(_document.CreateComment(commentAfterBody.Data));
            return;
        }

        if (token is DoctypeToken)
        {
            return;
        }

        if (token is StartTagToken { TagName: "html" } htmlAfterBody)
        {
            ProcessInBody(htmlAfterBody);
            return;
        }

        if (token is EndTagToken { TagName: "html" })
        {
            _mode = InsertionMode.AfterAfterBody;
            return;
        }

        // Parse error — switch back to InBody and reprocess.
        _mode = InsertionMode.InBody;
        DispatchToken(token);
    }

    // =========================================================================
    // Insertion mode: InFrameset
    // =========================================================================

    private void ProcessInFrameset(HtmlToken token)
    {
        if (IsWhitespaceTextToken(token))
        {
            InsertWhitespaceText((TextToken)token);
            return;
        }

        if (token is CommentToken commentFrameset)
        {
            InsertComment(commentFrameset.Data);
            return;
        }

        if (token is DoctypeToken)
        {
            return;
        }

        if (token is StartTagToken { TagName: "html" } htmlFrameset)
        {
            ProcessInBody(htmlFrameset);
            return;
        }

        if (token is StartTagToken { TagName: "frameset" } framesetNested)
        {
            InsertElement(framesetNested);
            return;
        }

        if (token is EndTagToken { TagName: "frameset" })
        {
            if (_openElements.Count > 1)
            {
                PopCurrentElement();
            }

            if (CurrentNode?.LocalName != "frameset")
            {
                _mode = InsertionMode.AfterFrameset;
            }

            return;
        }

        if (token is StartTagToken { TagName: "frame" } frameTag)
        {
            InsertElement(frameTag);
            PopCurrentElement();
            return;
        }

        if (token is StartTagToken { TagName: "noframes" } noframesTag)
        {
            ProcessInHead(noframesTag);
            return;
        }

        // Parse error — ignore.
    }

    // =========================================================================
    // Insertion mode: AfterFrameset
    // =========================================================================

    private void ProcessAfterFrameset(HtmlToken token)
    {
        if (IsWhitespaceTextToken(token))
        {
            InsertWhitespaceText((TextToken)token);
            return;
        }

        if (token is CommentToken commentAfterFrameset)
        {
            InsertComment(commentAfterFrameset.Data);
            return;
        }

        if (token is DoctypeToken)
        {
            return;
        }

        if (token is StartTagToken { TagName: "html" } htmlAfterFrameset)
        {
            ProcessInBody(htmlAfterFrameset);
            return;
        }

        if (token is EndTagToken { TagName: "html" })
        {
            _mode = InsertionMode.AfterAfterFrameset;
            return;
        }

        if (token is StartTagToken { TagName: "noframes" } noframesAfterFrameset)
        {
            ProcessInHead(noframesAfterFrameset);
            return;
        }

        // Parse error — ignore.
    }

    // =========================================================================
    // Insertion mode: AfterAfterBody / AfterAfterFrameset
    // =========================================================================

    private void ProcessAfterAfterBody(HtmlToken token)
    {
        if (token is CommentToken commentAfterAfter)
        {
            _document.AppendChild(_document.CreateComment(commentAfterAfter.Data));
            return;
        }

        if (token is DoctypeToken || IsWhitespaceTextToken(token))
        {
            ProcessInBody(token);
            return;
        }

        if (token is StartTagToken { TagName: "html" } htmlAfterAfter)
        {
            ProcessInBody(htmlAfterAfter);
            return;
        }

        // Parse error — switch back to InBody and reprocess.
        _mode = InsertionMode.InBody;
        DispatchToken(token);
    }

    // =========================================================================
    // Adoption agency algorithm
    // =========================================================================

    /// <summary>
    /// Runs the adoption agency algorithm for the given formatting element subject tag name.
    /// This resolves mis-nested formatting elements such as
    /// <c>&lt;b&gt;text &lt;i&gt;overlap&lt;/b&gt; more&lt;/i&gt;</c> by restructuring the
    /// tree so that each element's content is correctly scoped.
    /// </summary>
    /// <remarks>
    /// Implements https://html.spec.whatwg.org/#adoption-agency-algorithm.
    /// </remarks>
    private void RunAdoptionAgency(string subject)
    {
        // Step 1: If current node is the subject and is not in the AFE list, simply pop it.
        if (
            CurrentNode is not null
            && CurrentNode.LocalName.Equals(subject, StringComparison.OrdinalIgnoreCase)
            && !_activeFormattingElements.Contains(CurrentNode)
        )
        {
            PopCurrentElement();
            return;
        }

        const int maxOuterIterations = 8;
        for (var outerIndex = 0; outerIndex < maxOuterIterations; outerIndex++)
        {
            // Step 4.3: Find the most recent formatting element.
            var formattingElement = FindLastActiveFormattingElement(subject);
            if (formattingElement is null)
            {
                CloseElementInBody(subject); // treat as "any other end tag"
                return;
            }

            // Step 4.5: Formatting element must be in the open elements stack.
            if (!_openElements.Contains(formattingElement))
            {
                _activeFormattingElements.Remove(formattingElement);
                return;
            }

            // Step 4.6: Formatting element must be in scope.
            if (!HasOpenElementInScope(formattingElement.LocalName))
            {
                return; // Parse error — ignore.
            }

            // Step 4.9: Find the furthest block — the topmost special element above the
            // formatting element on the open elements stack.
            HtmlElement? furthestBlock = null;
            var formattingIndex = _openElements.IndexOf(formattingElement);
            for (var i = formattingIndex + 1; i < _openElements.Count; i++)
            {
                if (IsSpecialElement(_openElements[i].LocalName))
                {
                    furthestBlock = _openElements[i];
                    break;
                }
            }

            // Step 4.10: No furthest block — pop up to and including the formatting element.
            if (furthestBlock is null)
            {
                while (_openElements.Count > 0 && !ReferenceEquals(CurrentNode, formattingElement))
                {
                    PopCurrentElement();
                }

                PopCurrentElement();
                _activeFormattingElements.Remove(formattingElement);
                return;
            }

            // Step 4.11: Common ancestor is immediately below the formatting element.
            var commonAncestor = _openElements[formattingIndex > 0 ? formattingIndex - 1 : 0];

            // Step 4.12: Bookmark for later insertion of the replacement into the AFE list.
            var bookmark = _activeFormattingElements.IndexOf(formattingElement);

            // Steps 4.13–4.14: Inner loop — reparent nodes between the formatting element
            // and the furthest block.
            var node = furthestBlock;
            var lastNode = furthestBlock;

            const int maxInnerIterations = 3;
            for (var innerIndex = 0; innerIndex < maxInnerIterations; innerIndex++)
            {
                var nodeIndex = _openElements.IndexOf(node);
                if (nodeIndex <= 0)
                {
                    break;
                }

                node = _openElements[nodeIndex - 1];

                if (ReferenceEquals(node, formattingElement))
                {
                    break;
                }

                if (!_activeFormattingElements.Contains(node))
                {
                    _openElements.Remove(node);
                    continue;
                }

                // Create a replacement clone for this active formatting node.
                var replacement = _document.CreateElement(node.LocalName);
                foreach (var attr in node.Attributes)
                {
                    replacement.SetAttribute(attr.Name, attr.Value);
                }

                var aeIndex = _activeFormattingElements.IndexOf(node);
                if (aeIndex >= 0)
                {
                    _activeFormattingElements[aeIndex] = replacement;
                }

                var openIndex = _openElements.IndexOf(node);
                if (openIndex >= 0)
                {
                    _openElements[openIndex] = replacement;
                }

                node = replacement;

                if (ReferenceEquals(lastNode, furthestBlock))
                {
                    bookmark = _activeFormattingElements.IndexOf(node) + 1;
                }

                if (lastNode._parentNode is not null)
                {
                    lastNode._parentNode.RemoveChild(lastNode);
                }

                node.AppendChild(lastNode);
                lastNode = node;
            }

            // Step 4.15: Insert lastNode into the common ancestor.
            if (lastNode._parentNode is not null)
            {
                lastNode._parentNode.RemoveChild(lastNode);
            }

            commonAncestor.AppendChild(lastNode);

            // Step 4.16: Create a replacement for the original formatting element.
            var formattingReplacement = _document.CreateElement(formattingElement.LocalName);
            foreach (var attr in formattingElement.Attributes)
            {
                formattingReplacement.SetAttribute(attr.Name, attr.Value);
            }

            // Step 4.17: Move all children of furthestBlock into the replacement.
            var child = furthestBlock._firstChild;
            while (child is not null)
            {
                var next = child._nextSibling;
                furthestBlock.RemoveChild(child);
                formattingReplacement.AppendChild(child);
                child = next;
            }

            furthestBlock.AppendChild(formattingReplacement);

            // Steps 4.18–4.19: Update the AFE list and open elements stack.
            _activeFormattingElements.Remove(formattingElement);
            var clampedBookmark = Math.Clamp(bookmark, 0, _activeFormattingElements.Count);
            _activeFormattingElements.Insert(clampedBookmark, formattingReplacement);

            _openElements.Remove(formattingElement);
            var furthestBlockIndex = _openElements.IndexOf(furthestBlock);
            _openElements.Insert(furthestBlockIndex + 1, formattingReplacement);
        }
    }

    // =========================================================================
    // Close-element-in-body (any other end tag)
    // =========================================================================

    /// <summary>
    /// Handles an end tag with no explicit rule in the current insertion mode.
    /// Walks the open elements stack from the top looking for a matching element and
    /// pops up to and including it; stops at a special element boundary.
    /// </summary>
    private void CloseElementInBody(string tagName)
    {
        if (!_options.FixNestedTags)
        {
            if (_options.PreserveMalformedTags)
            {
                InsertNode(_document.CreateTextNode($"</{tagName}>"));
            }

            return;
        }

        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            var element = _openElements[i];

            if (element.LocalName.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                GenerateImpliedEndTags(tagName);
                PopUntilTagPopped(tagName);
                return;
            }

            if (IsSpecialElement(element.LocalName))
            {
                if (_options.PreserveMalformedTags)
                {
                    InsertNode(_document.CreateTextNode($"</{tagName}>"));
                }

                return;
            }
        }
    }

    // =========================================================================
    // Stack accessors and helpers
    // =========================================================================

    /// <summary>Gets the current node — the top of the open elements stack.</summary>
    private HtmlElement? CurrentNode => _openElements.Count > 0 ? _openElements[^1] : null;

    /// <summary>
    /// The node into which newly created nodes are inserted.
    /// When foster parenting is active this redirects to the foster parent node.
    /// </summary>
    private HtmlNode InsertionTarget => _fosterParentingEnabled ? FindFosterParent() : ((HtmlNode?)CurrentNode ?? _document);

    private void InsertNode(HtmlNode node)
    {
        InsertionTarget.AppendChild(node);
    }

    private HtmlElement InsertElement(StartTagToken tag)
    {
        var element = CreateElementFromTag(tag);
        InsertNode(element);
        _openElements.Add(element);
        return element;
    }

    private HtmlElement InsertElementByTagName(string tagName)
    {
        var element = _document.CreateElement(tagName);
        InsertNode(element);
        _openElements.Add(element);
        return element;
    }

    private HtmlElement CreateElementFromTag(StartTagToken tag)
    {
        var element = _document.CreateElement(tag.TagName);
        foreach (var (attrName, attrValue) in tag.Attributes)
        {
            element.SetAttribute(attrName, attrValue);
        }

        return element;
    }

    /// <summary>
    /// Adds attributes from <paramref name="source"/> to <paramref name="target"/>
    /// without overwriting any that already exist on <paramref name="target"/>.
    /// </summary>
    private static void MergeAttributes(StartTagToken source, HtmlElement target)
    {
        foreach (var (attrName, attrValue) in source.Attributes)
        {
            if (!target.HasAttribute(attrName))
            {
                target.SetAttribute(attrName, attrValue);
            }
        }
    }

    private void PopCurrentElement()
    {
        if (_openElements.Count > 0)
        {
            _openElements.RemoveAt(_openElements.Count - 1);
        }
    }

    private void PopUntilTagPopped(string tagName)
    {
        while (_openElements.Count > 0)
        {
            var top = _openElements[^1];
            _openElements.RemoveAt(_openElements.Count - 1);
            if (top.LocalName.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }
    }

    private HtmlElement? FindOpenElement(string tagName)
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            if (_openElements[i].LocalName.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                return _openElements[i];
            }
        }

        return null;
    }

    private bool HasOpenElement(string tagName)
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            if (_openElements[i].LocalName.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when an element with <paramref name="tagName"/> is in
    /// the standard "scope" defined by the HTML5 spec — exists on the open elements stack
    /// above the nearest scope-boundary element.
    /// </summary>
    private bool HasOpenElementInScope(string tagName)
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            var name = _openElements[i].LocalName;
            if (name.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (IsStandardScopeBoundary(name))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Scope check restricted to table elements; boundaries are html, table, and template.
    /// </summary>
    private bool HasOpenElementInTableScope(string tagName)
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            var name = _openElements[i].LocalName;
            if (name.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (name is "html" or "table" or "template")
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Scope check restricted to select elements; the only non-boundary elements are
    /// <c>optgroup</c> and <c>option</c>.
    /// </summary>
    private bool HasOpenElementInSelectScope(string tagName)
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            var name = _openElements[i].LocalName;
            if (name.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (name is not ("optgroup" or "option"))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="tagName"/> is one of the
    /// standard scope-boundary elements defined by the HTML5 spec.
    /// </summary>
    private static bool IsStandardScopeBoundary(string tagName) =>
        tagName
            is "html"
                or "table"
                or "applet"
                or "caption"
                or "td"
                or "th"
                or "marquee"
                or "object"
                or "template"
                or "mi"
                or "mo"
                or "mn"
                or "ms"
                or "mtext"
                or "annotation-xml"
                or "foreignObject"
                or "desc"
                or "title"
                or "svg";

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="tagName"/> is a "special"
    /// element per the HTML5 spec. Special elements act as boundaries in the adoption
    /// agency algorithm and the "any other end tag" rule.
    /// </summary>
    private static bool IsSpecialElement(string tagName) =>
        tagName
            is "address"
                or "applet"
                or "area"
                or "article"
                or "aside"
                or "base"
                or "basefont"
                or "bgsound"
                or "blockquote"
                or "body"
                or "br"
                or "button"
                or "caption"
                or "center"
                or "col"
                or "colgroup"
                or "dd"
                or "details"
                or "dir"
                or "div"
                or "dl"
                or "dt"
                or "embed"
                or "fieldset"
                or "figcaption"
                or "figure"
                or "footer"
                or "form"
                or "frame"
                or "frameset"
                or "h1"
                or "h2"
                or "h3"
                or "h4"
                or "h5"
                or "h6"
                or "head"
                or "header"
                or "hgroup"
                or "hr"
                or "html"
                or "iframe"
                or "img"
                or "input"
                or "keygen"
                or "li"
                or "link"
                or "listing"
                or "main"
                or "marquee"
                or "menu"
                or "meta"
                or "nav"
                or "noembed"
                or "noframes"
                or "noscript"
                or "object"
                or "ol"
                or "p"
                or "param"
                or "plaintext"
                or "pre"
                or "script"
                or "section"
                or "select"
                or "source"
                or "style"
                or "summary"
                or "table"
                or "tbody"
                or "td"
                or "template"
                or "textarea"
                or "tfoot"
                or "th"
                or "thead"
                or "title"
                or "tr"
                or "track"
                or "ul"
                or "wbr"
                or "xmp";

    // =========================================================================
    // Implied end tags and closing helpers
    // =========================================================================

    /// <summary>
    /// Generates implied end tags by popping elements whose end tags may be omitted,
    /// stopping (but not popping) when <paramref name="exclude"/> is reached.
    /// </summary>
    private void GenerateImpliedEndTags(string? exclude = null)
    {
        while (_openElements.Count > 0)
        {
            var name = CurrentNode!.LocalName;
            if (exclude is not null && name.Equals(exclude, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            if (name is "dd" or "dt" or "li" or "optgroup" or "option" or "p" or "rb" or "rp" or "rt" or "rtc")
            {
                PopCurrentElement();
            }
            else
            {
                break;
            }
        }
    }

    /// <summary>
    /// Implicitly closes any open &lt;p&gt; element in standard scope.
    /// </summary>
    private void ClosePElementInScope()
    {
        if (HasOpenElementInScope("p"))
        {
            GenerateImpliedEndTags("p");
            PopUntilTagPopped("p");
        }
    }

    private void ClearStackBackToTableContext()
    {
        while (_openElements.Count > 0)
        {
            var name = CurrentNode!.LocalName;
            if (name is "table" or "template" or "html")
            {
                break;
            }

            PopCurrentElement();
        }
    }

    private void ClearStackBackToTableBodyContext()
    {
        while (_openElements.Count > 0)
        {
            var name = CurrentNode!.LocalName;
            if (name is "tbody" or "tfoot" or "thead" or "template" or "html")
            {
                break;
            }

            PopCurrentElement();
        }
    }

    private void ClearStackBackToTableRowContext()
    {
        while (_openElements.Count > 0)
        {
            var name = CurrentNode!.LocalName;
            if (name is "tr" or "template" or "html")
            {
                break;
            }

            PopCurrentElement();
        }
    }

    private void CloseTableRow()
    {
        if (HasOpenElementInTableScope("tr"))
        {
            ClearStackBackToTableRowContext();
            PopCurrentElement(); // pop the <tr>
            _mode = InsertionMode.InTableBody;
        }
    }

    private void CloseTableCell()
    {
        GenerateImpliedEndTags();
        if (CurrentNode?.LocalName is "td" or "th")
        {
            PopCurrentElement();
        }

        ClearActiveFormattingElementsToMarker();
        _mode = InsertionMode.InRow;
    }

    // =========================================================================
    // Insertion-mode reset
    // =========================================================================

    /// <summary>
    /// Infers the correct insertion mode from the current open elements stack. Used after
    /// closing a &lt;table&gt;, &lt;select&gt;, or similar structural element.
    /// </summary>
    private void ResetInsertionModeAppropriately()
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            var name = _openElements[i].LocalName;
            InsertionMode? resolved = name switch
            {
                "select" => IsInsideTableContext() ? InsertionMode.InSelectInTable : InsertionMode.InSelect,
                "td" or "th" => InsertionMode.InCell,
                "tr" => InsertionMode.InRow,
                "tbody" or "thead" or "tfoot" => InsertionMode.InTableBody,
                "caption" => InsertionMode.InCaption,
                "colgroup" => InsertionMode.InColumnGroup,
                "table" => InsertionMode.InTable,
                "template" => InsertionMode.InBody,
                "head" => InsertionMode.InHead,
                "body" => InsertionMode.InBody,
                "frameset" => InsertionMode.InFrameset,
                "html" => InsertionMode.BeforeHead,
                _ => null,
            };

            if (resolved.HasValue)
            {
                _mode = resolved.Value;
                return;
            }
        }

        _mode = InsertionMode.InBody;
    }

    /// <summary>
    /// Returns <see langword="true"/> when the open elements stack currently contains a
    /// table-like context element, indicating that a &lt;select&gt; is nested inside a table.
    /// </summary>
    private bool IsInsideTableContext()
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            var name = _openElements[i].LocalName;
            if (name is "table" or "tbody" or "tfoot" or "thead" or "tr")
            {
                return true;
            }

            if (name is "template" or "html")
            {
                return false;
            }
        }

        return false;
    }

    // =========================================================================
    // Active formatting elements
    // =========================================================================

    /// <summary>
    /// Pushes <paramref name="element"/> onto the active formatting elements list,
    /// enforcing the "Noah's ark" rule: at most three elements with the same tag name
    /// may appear between any two scope markers.
    /// </summary>
    private void PushActiveFormattingElement(HtmlElement element)
    {
        var count = 0;
        for (var i = _activeFormattingElements.Count - 1; i >= 0; i--)
        {
            var existing = _activeFormattingElements[i];
            if (existing is null)
            {
                break; // Hit a scope marker — stop counting.
            }

            if (existing.LocalName.Equals(element.LocalName, StringComparison.OrdinalIgnoreCase))
            {
                count++;
                if (count == 3)
                {
                    _activeFormattingElements.RemoveAt(i);
                    break;
                }
            }
        }

        _activeFormattingElements.Add(element);
    }

    /// <summary>
    /// Inserts a <see langword="null"/> scope marker into the active formatting elements list.
    /// Markers are placed when entering table cells, captions, and similar scoping contexts.
    /// </summary>
    private void PushActiveFormattingMarker()
    {
        _activeFormattingElements.Add(null);
    }

    /// <summary>
    /// Removes entries from the active formatting elements list back to and including the
    /// most recent scope marker.
    /// </summary>
    private void ClearActiveFormattingElementsToMarker()
    {
        while (_activeFormattingElements.Count > 0)
        {
            var last = _activeFormattingElements[^1];
            _activeFormattingElements.RemoveAt(_activeFormattingElements.Count - 1);
            if (last is null)
            {
                break; // null is the marker
            }
        }
    }

    private HtmlElement? FindLastActiveFormattingElement(string tagName)
    {
        for (var i = _activeFormattingElements.Count - 1; i >= 0; i--)
        {
            var element = _activeFormattingElements[i];
            if (element is null)
            {
                break; // Scope marker — stop searching.
            }

            if (element.LocalName.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                return element;
            }
        }

        return null;
    }

    /// <summary>
    /// Reconstructs active formatting elements that have been closed since the last scope
    /// marker. Any formatting elements in the list that are no longer in the open elements
    /// stack are re-inserted so that formatting is preserved across element boundaries.
    /// </summary>
    private void ReconstructActiveFormattingElements()
    {
        if (_activeFormattingElements.Count == 0)
        {
            return;
        }

        var last = _activeFormattingElements[^1];
        if (last is null || _openElements.Contains(last))
        {
            return; // Either a marker or already on the stack — nothing to reconstruct.
        }

        // Walk backwards to find the first open or marker entry.
        var entryIndex = _activeFormattingElements.Count - 1;
        while (entryIndex > 0)
        {
            entryIndex--;
            var entry = _activeFormattingElements[entryIndex];
            if (entry is null || _openElements.Contains(entry))
            {
                entryIndex++; // Start reconstruction from the entry after this one.
                break;
            }
        }

        // Re-open each formatting element from entryIndex onward.
        while (entryIndex < _activeFormattingElements.Count)
        {
            var entry = _activeFormattingElements[entryIndex];
            if (entry is null)
            {
                entryIndex++;
                continue;
            }

            var newElement = _document.CreateElement(entry.LocalName);
            foreach (var attr in entry.Attributes)
            {
                newElement.SetAttribute(attr.Name, attr.Value);
            }

            InsertNode(newElement);
            _openElements.Add(newElement);
            _activeFormattingElements[entryIndex] = newElement;
            entryIndex++;
        }
    }

    // =========================================================================
    // Foster parenting
    // =========================================================================

    /// <summary>
    /// Returns the foster parent node — the parent of the last &lt;table&gt; element on the
    /// open elements stack. Content that cannot legally appear inside a table is redirected here.
    /// Falls back to the html element or the document when no table is open.
    /// </summary>
    private HtmlNode FindFosterParent()
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            if (_openElements[i].LocalName == "table")
            {
                return (HtmlNode?)_openElements[i]._parentNode ?? (i > 0 ? _openElements[i - 1] : (HtmlNode)_document);
            }
        }

        return _openElements.Count > 0 ? (HtmlNode)_openElements[0] : _document;
    }

    // =========================================================================
    // Node insertion helpers
    // =========================================================================

    private void InsertComment(string data)
    {
        InsertNode(_document.CreateComment(data));
    }

    private void InsertWhitespaceText(TextToken token)
    {
        InsertNode(_document.CreateTextNode(token.Text));
    }

    // =========================================================================
    // Utility predicates
    // =========================================================================

    private static bool IsWhitespaceTextToken(HtmlToken token) => token is TextToken { IsWhitespace: true };
}
