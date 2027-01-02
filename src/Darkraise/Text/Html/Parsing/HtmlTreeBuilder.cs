using System.Buffers;
using System.Text;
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
    private static readonly SearchValues<char> SpacesAndNul = SearchValues.Create(" \t\n\f\r\0");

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
        "listing",
        "main",
        "menu",
        "nav",
        "ol",
        "p",
        "pre",
        "search",
        "section",
        "summary",
        "table",
        "ul",
    };

    /// <summary>
    /// The start tags that end foreign content (§13.2.6.5): they never name an element of SVG or MathML.
    /// </summary>
    private static readonly HashSet<string> ForeignBreakoutTags = new HashSet<string>(StringComparer.Ordinal)
    {
        "b",
        "big",
        "blockquote",
        "body",
        "br",
        "center",
        "code",
        "dd",
        "div",
        "dl",
        "dt",
        "em",
        "embed",
        "h1",
        "h2",
        "h3",
        "h4",
        "h5",
        "h6",
        "head",
        "hr",
        "i",
        "img",
        "li",
        "listing",
        "menu",
        "meta",
        "nobr",
        "ol",
        "p",
        "pre",
        "ruby",
        "s",
        "small",
        "span",
        "strong",
        "strike",
        "sub",
        "sup",
        "table",
        "tt",
        "u",
        "ul",
        "var",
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
    /// The elements an end tag closes from anywhere in their scope, whatever special element is open inside them
    /// (§13.2.6.4.7).
    /// </summary>
    private static readonly HashSet<string> BlockEndTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "address",
        "applet",
        "article",
        "aside",
        "blockquote",
        "button",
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
        "header",
        "hgroup",
        "listing",
        "main",
        "marquee",
        "menu",
        "nav",
        "object",
        "ol",
        "pre",
        "search",
        "section",
        "select",
        "summary",
        "ul",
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
        "noembed",
        "textarea",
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

    // The starts of the public identifiers that put a document into quirks mode (§13.2.6.4.1).
    private static readonly string[] QuirksPublicIds =
    [
        "+//Silmaril//dtd html Pro v0r11 19970101//",
        "-//AS//DTD HTML 3.0 asWedit + extensions//",
        "-//AdvaSoft Ltd//DTD HTML 3.0 asWedit + extensions//",
        "-//IETF//DTD HTML",
        "-//Metrius//DTD Metrius Presentational//",
        "-//Microsoft//DTD Internet Explorer 2.0",
        "-//Microsoft//DTD Internet Explorer 3.0",
        "-//Netscape Comm. Corp.//DTD",
        "-//O'Reilly and Associates//DTD HTML",
        "-//SQ//DTD HTML 2.0 HoTMetaL + extensions//",
        "-//SoftQuad",
        "-//Spyglass//DTD HTML 2.0 Extended//",
        "-//Sun Microsystems Corp.//DTD HotJava",
        "-//W3C//DTD HTML 3",
        "-//W3C//DTD HTML 4.0 Frameset//",
        "-//W3C//DTD HTML 4.0 Transitional//",
        "-//W3C//DTD HTML Experimental",
        "-//W3C//DTD W3 HTML",
        "-//W3O//DTD W3 HTML 3.0//",
        "-//WebTechs//DTD Mozilla HTML",
    ];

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

    // The form that is open, outside any template: another form's start tag is ignored until its end tag (§13.2.4.4).
    private HtmlElement? _formElement;

    // The element a fragment is parsed for; null for a document.
    private HtmlElement? _context;

    // No content yet that keeps a frameset from taking the body's place.
    private bool _framesetAllowed = true;

    // A line feed that starts the next token is not text: it follows the start tag of a pre, listing or textarea.
    private bool _dropsLineFeed;

    /// <summary>
    /// When <see langword="true"/>, newly inserted nodes are directed to the foster parent
    /// instead of the current node (used inside table elements for out-of-place content).
    /// </summary>
    private bool _fosterParentingEnabled;

    /// <summary>
    /// Text characters accumulated while in <see cref="InsertionMode.InTableText"/>.
    /// Flushed as a batch when the first non-text token arrives.
    /// </summary>
    private readonly List<TextToken> _pendingTableText = [];

    // =========================================================================
    // Construction
    // =========================================================================

    /// <summary>
    /// Initialises a new <see cref="HtmlTreeBuilder"/> with the given parser options.
    /// </summary>
    /// <param name="options">
    /// Parser configuration. Pass <see cref="HtmlParser.DefaultOptions"/> for defaults.
    /// </param>
    /// <param name="cancellationToken">Checked in the parse loops.</param>
    internal HtmlTreeBuilder(HtmlParserOptions options, CancellationToken cancellationToken = default)
    {
        _options = options;
        _cancellationToken = cancellationToken;
    }

    private readonly CancellationToken _cancellationToken;

    // The stack of template insertion modes: one entry per open template element.
    private readonly Stack<InsertionMode> _templateModes = new();

    // Nodes created by this parse, counted against HtmlParserOptions.MaxNodes.
    private int _nodeCount;

    internal int NodeCount => _nodeCount;

    // What the attributes of clones may hold, in characters, beside their number: written out, each clone has its own.
    private const int MinCloned = 1 << 20;
    private const int MaxClonedPerCharacter = 8;
    private long _cloned;

    /// <summary>The length of the markup, by which the attributes of cloned elements are bounded.</summary>
    internal int MarkupLength { get; init; }

    /// <summary>The caps of the options tree construction reached: nodes and depth, and the attributes of clones.</summary>
    internal HtmlParseLimits LimitsHit { get; private set; }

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
            if (!MayProcess())
            {
                break;
            }

            try
            {
                if (token.Type == TokenType.EndOfFile)
                {
                    FinishBeforeBody(token);
                    break;
                }

                Take(token);
            }
            catch (Exception exception) when (Recoverable(exception))
            {
                // The HTML5 spec requires graceful recovery from individual token errors.
            }
        }

        // Spec "stop parsing": implicitly close every element still on the stack.
        FlushTableText();
        FlushPendingText();
        _openElements.Clear();
        return _document;
    }

    /// <summary>Checks the token for cancellation and the node count against its cap, once per token.</summary>
    private bool MayProcess()
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (_nodeCount < _options.MaxNodes)
        {
            return true;
        }

        LimitsHit |= HtmlParseLimits.Nodes;
        return false;
    }

    private bool Recoverable(Exception exception) =>
        exception is not OperationCanceledException && !_options.RethrowInternalErrors;

    // The elements left open are closed first so that the implicit body lands under html.
    private void FinishBeforeBody(HtmlToken endOfFile)
    {
        if (_openElements.Count > 0 && _openElements[^1] is { LocalName: "script" } script)
        {
            _document.UnclosedScript = script;
        }

        FlushTableText();
        if (_mode == InsertionMode.Text)
        {
            PopCurrentElement();
            _mode = _originalMode;
        }

        while (HasOpenElement("template"))
        {
            CloseTemplate();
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
        var htmlEl = NewElement("html");
        _document.AppendChild(htmlEl);
        var bodyEl = NewElement("body");
        htmlEl.AppendChild(bodyEl);
        HtmlElement? root = null;
        if (contextElement is null)
        {
            _openElements.Add(htmlEl);
            _openElements.Add(bodyEl);
        }
        else
        {
            // The context element is not open (§13.4), so nothing in the fragment closes it: the nodes go into a root of
            // their own first.
            _context = NewElement(contextElement.LocalName);
            _context.IsSvg = contextElement.IsSvg;
            _context.IsMathMl = contextElement.IsMathMl;
            _document.IsQuirksMode = contextElement.OwnerDocument?.IsQuirksMode == true;
            bodyEl.AppendChild(_context);
            _formElement = NearestForm(contextElement);
            root = _document.CreateElement("html");
            _openElements.Add(root);
            if (_context.LocalName == "template")
            {
                _templateModes.Push(InsertionMode.InTemplate);
            }

            ResetInsertionModeAppropriately();
        }

        foreach (var token in tokens)
        {
            if (!MayProcess())
            {
                break;
            }

            try
            {
                if (token.Type == TokenType.EndOfFile)
                {
                    FinishBeforeBody(token);
                    break;
                }

                Take(token);
            }
            catch (Exception exception) when (Recoverable(exception))
            {
                // Graceful recovery.
            }
        }

        FlushTableText();
        FlushPendingText();
        _openElements.Clear();
        while (root?.FirstChild is { } child)
        {
            ContentOf(_context!).AppendChild(child);
        }

        return _document;
    }

    private static HtmlElement? NearestForm(HtmlElement element)
    {
        for (HtmlNode? node = element; node is not null; node = node._parentNode)
        {
            if (node is HtmlElement candidate && HtmlName(candidate) == "form")
            {
                return candidate;
            }
        }

        return null;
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
        _formElement = null;
        _context = null;
        _framesetAllowed = true;
        _dropsLineFeed = false;
        _fosterParentingEnabled = false;
        _nodeCount = 0;
        _cloned = 0;
        _templateModes.Clear();
        _pendingText.Clear();
    }

    // =========================================================================
    // Token dispatch
    // =========================================================================

    // The next token of the markup.
    private void Take(HtmlToken token)
    {
        bool dropsLineFeed = _dropsLineFeed;
        _dropsLineFeed = false;
        if (dropsLineFeed && token is TextToken { Text: ['\n', .. var rest] })
        {
            if (rest.Length == 0)
            {
                return;
            }

            token = new TextToken(rest) { Line = token.Line + 1, Column = 1 };
        }

        DispatchToken(token);
    }

    private void DispatchToken(HtmlToken token)
    {
        if (IsForForeignContent(token))
        {
            ProcessInForeignContent(token);
        }
        else
        {
            DispatchByMode(token);
        }
    }

    private void DispatchByMode(HtmlToken token)
    {
        if (token is TextToken { IsWhitespace: false } text && SplitsLeadingWhitespace)
        {
            int length = text.Text.AsSpan().IndexOfAnyExcept(" \t\n\f\r");
            if (length > 0)
            {
                DispatchByMode(new TextToken(text.Text[..length]) { Line = text.Line, Column = text.Column });
                DispatchToken(new TextToken(text.Text[length..]) { Line = text.Line, Column = text.Column });
                return;
            }
        }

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
            case InsertionMode.AfterBody:
                ProcessAfterBody(token);
                break;
            case InsertionMode.InFrameset:
                ProcessInFrameset(token);
                break;
            case InsertionMode.AfterFrameset:
                ProcessAfterFrameset(token);
                break;
            case InsertionMode.AfterAfterFrameset:
                ProcessAfterAfterFrameset(token);
                break;
            case InsertionMode.AfterAfterBody:
                ProcessAfterAfterBody(token);
                break;
            case InsertionMode.InTemplate:
                ProcessInTemplate(token);
                break;
            default:
                ProcessInBody(token);
                break;
        }
    }

    // The modes that keep white space where it is and take any other character for the start of the next part.
    private bool SplitsLeadingWhitespace =>
        _mode
            is InsertionMode.Initial
                or InsertionMode.BeforeHtml
                or InsertionMode.BeforeHead
                or InsertionMode.InHead
                or InsertionMode.InHeadNoscript
                or InsertionMode.AfterHead
                or InsertionMode.InColumnGroup
                or InsertionMode.AfterBody
                or InsertionMode.AfterAfterBody;

    // =========================================================================
    // Foreign content: SVG and MathML (§13.2.6.5)
    // =========================================================================

    // The current node, or the context element of a fragment while nothing in it is open.
    private HtmlElement? AdjustedCurrentNode => _openElements.Count == 1 && _context is not null ? _context : CurrentNode;

    /// <summary>Whether the current node is an element of SVG or MathML.</summary>
    internal bool InForeignContent => AdjustedCurrentNode is { } node && IsForeign(node);

    /// <summary>Whether the start tag taken last is that of the HTML element now open innermost.</summary>
    internal bool OpenedElement(StartTagToken tag) => HtmlName(CurrentNode) == tag.TagName;

    private bool IsForForeignContent(HtmlToken token)
    {
        if (AdjustedCurrentNode is not { } node || !IsForeign(node) || token.Type == TokenType.EndOfFile)
        {
            return false;
        }

        if (token is TextToken or StartTagToken && IsHtmlIntegrationPoint(node))
        {
            return false;
        }

        return token switch
        {
            TextToken => !IsMathMlTextIntegrationPoint(node),
            StartTagToken { TagName: "mglyph" or "malignmark" } => true,
            StartTagToken { TagName: "svg" } when node is { IsMathMl: true, LocalName: "annotation-xml" } => false,
            StartTagToken => !IsMathMlTextIntegrationPoint(node),
            _ => true,
        };
    }

    private void ProcessInForeignContent(HtmlToken token)
    {
        switch (token)
        {
            case TextToken text:
                AppendText(text.Text.Replace('\0', '\uFFFD'), text);
                _framesetAllowed &= text.Text.AsSpan().IndexOfAnyExcept(SpacesAndNul) < 0;
                return;

            case CommentToken comment:
                InsertComment(comment);
                return;

            case StartTagToken start when EndsForeignContent(start):
            case EndTagToken { TagName: "br" or "p" }:
                while (
                    CurrentNode is { } open
                    && IsForeign(open)
                    && !IsHtmlIntegrationPoint(open)
                    && !IsMathMlTextIntegrationPoint(open)
                )
                {
                    PopCurrentElement();
                }

                DispatchByMode(token);
                return;

            case StartTagToken start:
                InsertForeignElement(start, AdjustedCurrentNode!.IsSvg);
                return;

            case EndTagToken end:
                CloseForeignElement(end);
                return;
        }
    }

    private static bool EndsForeignContent(StartTagToken tag) =>
        ForeignBreakoutTags.Contains(tag.TagName)
        || tag.TagName == "font"
            && (tag.Attributes.ContainsKey("color") || tag.Attributes.ContainsKey("face") || tag.Attributes.ContainsKey("size"));

    private void InsertForeignElement(StartTagToken tag, bool isSvg)
    {
        var element = CreateElementFromTag(tag);
        element.IsSvg = isSvg;
        element.IsMathMl = !isSvg;
        InsertAndPush(element);
        if (tag.IsSelfClosing)
        {
            PopCurrentElement();
        }
    }

    // The end tag of an SVG or MathML element closes what is open inside it; an HTML element on the way takes the tag.
    private void CloseForeignElement(EndTagToken tag)
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            if (!IsForeign(_openElements[i]))
            {
                DispatchByMode(tag);
                return;
            }

            if (_openElements[i].LocalName == tag.TagName)
            {
                while (_openElements.Count > i)
                {
                    PopCurrentElement();
                }

                return;
            }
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
                doctypeToken.Name ?? string.Empty,
                doctypeToken.PublicId ?? string.Empty,
                doctypeToken.SystemId ?? string.Empty
            );
            _nodeCount++;
            doctype.SourcePosition = new HtmlSourcePosition(doctypeToken.Line, doctypeToken.Column);
            _document.AppendChild(doctype);
            _document.IsQuirksMode = AsksForQuirks(doctypeToken);
            _document.HasQuirkyLines = AsksForQuirkyLines(doctypeToken.PublicId);
            _mode = InsertionMode.BeforeHtml;
            return;
        }

        if (TakeBeforeHtml(token))
        {
            return;
        }

        // Anything else — switch to BeforeHtml and reprocess.
        _document.IsQuirksMode = true;
        _mode = InsertionMode.BeforeHtml;
        DispatchToken(token);
    }

    // §13.2.6.4.1: the public and system identifiers of the document types that old pages were written with.
    private static bool AsksForQuirks(DoctypeToken token)
    {
        if (
            token.ForceQuirks
            || token.Name != "html"
            || Is(token.SystemId, "http://www.ibm.com/data/dtd/v11/ibmxhtml1-transitional.dtd")
        )
        {
            return true;
        }

        if (token.PublicId is not { } id)
        {
            return false;
        }

        return Is(id, "-//W3O//DTD W3 HTML Strict 3.0//EN//")
            || Is(id, "-/W3C/DTD HTML 4.0 Transitional/EN")
            || Is(id, "HTML")
            || Array.Exists(QuirksPublicIds, prefix => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            || token.SystemId is null
                && (
                    id.StartsWith("-//W3C//DTD HTML 4.01 Frameset//", StringComparison.OrdinalIgnoreCase)
                    || id.StartsWith("-//W3C//DTD HTML 4.01 Transitional//", StringComparison.OrdinalIgnoreCase)
                );

        static bool Is(string? value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
    }

    // The limited-quirks mode: the document types of quirks mode are not looked at again.
    private static bool AsksForQuirkyLines(string? publicId) =>
        publicId is not null
        && Array.Exists(
            [
                "-//W3C//DTD XHTML 1.0 Frameset//",
                "-//W3C//DTD XHTML 1.0 Transitional//",
                "-//W3C//DTD HTML 4.01 Frameset//",
                "-//W3C//DTD HTML 4.01 Transitional//",
            ],
            prefix => publicId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        );

    // =========================================================================
    // Insertion mode: BeforeHtml
    // =========================================================================

    // Before the html element a comment belongs to the document and white space to nothing; neither ends the mode.
    private bool TakeBeforeHtml(HtmlToken token)
    {
        if (token is CommentToken comment)
        {
            _document.AppendChild(NewComment(comment.Data, comment));
            return true;
        }

        return IsWhitespaceTextToken(token);
    }

    private void ProcessBeforeHtml(HtmlToken token)
    {
        if (token is DoctypeToken || TakeBeforeHtml(token))
        {
            return;
        }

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
        var implicitHtml = NewElement("html");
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
            InsertComment(commentBeforeHead);
            return;
        }

        if (token is DoctypeToken)
        {
            return; // Parse error — ignore.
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
            InsertComment(commentInHead);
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

            if (name == "noscript" && !_options.RunsScripts)
            {
                InsertElement(startInHead);
                _mode = InsertionMode.InHeadNoscript;
                return;
            }

            if (name == "template")
            {
                if (!OpenShadowTree(startInHead))
                {
                    InsertElement(startInHead);
                }

                PushActiveFormattingMarker();
                _framesetAllowed = false;
                _mode = InsertionMode.InTemplate;
                _templateModes.Push(InsertionMode.InTemplate);
                return;
            }

            if (HeadContentElements.Contains(name) || name == "noscript")
            {
                if (RawTextElements.Contains(name))
                {
                    InsertElement(startInHead);
                    _originalMode = _mode;
                    _mode = InsertionMode.Text;
                    return;
                }

                InsertElement(startInHead);
                PopCurrentElement();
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
                CloseTemplate();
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

        if (token is EndTagToken or StartTagToken { TagName: "head" })
        {
            return; // Parse error — ignore stray end tags and a second head.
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

        if (token is StartTagToken { TagName: "head" or "noscript" } or EndTagToken { TagName: not "br" })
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
            InsertComment(commentAfterHead);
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
            _framesetAllowed = false;
            _mode = InsertionMode.InBody;
            return;
        }

        if (token is StartTagToken { TagName: "frameset" } framesetTag)
        {
            InsertElement(framesetTag);
            _mode = InsertionMode.InFrameset;
            return;
        }

        if (
            token is StartTagToken { TagName: not "noscript" } afterHeadStart
            && HeadContentElements.Contains(afterHeadStart.TagName)
        )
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

        if (
            token is StartTagToken { TagName: "head" }
            || token is EndTagToken endAfterHead && endAfterHead.TagName is not ("body" or "html" or "br")
        )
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
                InsertComment(commentInBody);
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
        var content = text.Text.Replace("\0", "", StringComparison.Ordinal);
        if (content.Length == 0)
        {
            return;
        }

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
        AppendText(content, text);
        _framesetAllowed &= TextToken.IsHtmlWhitespace(content);
    }

    // -------------------------------------------------------------------------
    // InBody — start tags
    // -------------------------------------------------------------------------

    private void ProcessBodyStartTag(StartTagToken tag)
    {
        var name = tag.TagName;
        if (EndsFramesetChoice(tag))
        {
            _framesetAllowed = false;
        }

        switch (name)
        {
            // --- <html>: merge missing attributes into the existing html element ---
            case "html":
                if (_openElements.Count > 0 && !HasOpenElement("template"))
                {
                    MergeAttributes(tag, _openElements[0]);
                }

                return;

            case "template":
                ProcessInHead(tag);
                return;

            // --- <body>: merge missing attributes into the existing body element ---
            case "body":
                if (FindOpenElement("body") is { } bodyEl && !HasOpenElement("template"))
                {
                    _framesetAllowed = false;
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
                if (IsHeading(HtmlName(CurrentNode)))
                {
                    PopCurrentElement();
                }

                InsertElement(tag);
                return;

            case "hr":
                ClosePElementInScope();
                if (HasOpenElementInScope("select"))
                {
                    GenerateImpliedEndTags();
                }

                InsertVoidElement(tag);
                return;

            // --- List items ---
            case "li":
                CloseListItem(["li"]);
                ClosePElementInScope();
                InsertElement(tag);
                return;

            case "dt"
            or "dd":
                CloseListItem(["dd", "dt"]);
                ClosePElementInScope();
                InsertElement(tag);
                return;

            // --- Block elements that implicitly close <p> ---
            // A table closes a p too, but then enters the table modes in its own case below.
            case var _ when PClosingElements.Contains(name) && name is not ("table" or "form"):
                ClosePElementInScope();
                InsertElement(tag);
                return;

            // --- Parts of a table, a frameset or a document out of place: ignored ---
            case "caption"
            or "col"
            or "colgroup"
            or "frame"
            or "head"
            or "tbody"
            or "td"
            or "tfoot"
            or "th"
            or "thead"
            or "tr":
                return;

            // --- An input closes the select it stands in ---
            case "input":
                if (_context is not null && HtmlName(_context) == "select")
                {
                    return;
                }

                if (HasOpenElementInScope("select"))
                {
                    PopUntilTagPopped("select");
                }

                ReconstructActiveFormattingElements();
                InsertVoidElement(tag);
                return;

            // --- Void elements: insert and immediately pop ---
            case "area"
            or "br"
            or "embed"
            or "img"
            or "keygen"
            or "wbr":
                ReconstructActiveFormattingElements();
                InsertVoidElement(tag);
                return;

            case "basefont"
            or "bgsound":
            case var _ when HtmlConstants.VoidElements.Contains(name):
                InsertVoidElement(tag);
                return;

            case "image":
                ProcessBodyStartTag(
                    new StartTagToken("img", tag.Attributes, tag.IsSelfClosing) { Line = tag.Line, Column = tag.Column }
                );
                return;

            // --- Raw-text elements (script, style, noscript …) ---
            case "plaintext":
                ClosePElementInScope();
                InsertElement(tag);
                return;

            case "xmp":
                ClosePElementInScope();
                ReconstructActiveFormattingElements();
                goto case "iframe";

            case "iframe":
            case var _ when RawTextElements.Contains(name) && (name != "noscript" || _options.RunsScripts):
                InsertElement(tag);
                _originalMode = _mode;
                _mode = InsertionMode.Text;
                return;

            // --- Formatting elements (b, i, em, strong …) ---
            case "a":
                if (FindLastActiveFormattingElement("a") is { } openLink)
                {
                    RunAdoptionAgency("a");
                    _activeFormattingElements.Remove(openLink);
                    _openElements.Remove(openLink);
                }

                InsertFormattingElement(tag);
                return;

            case "nobr":
                ReconstructActiveFormattingElements();
                if (HasOpenElementInScope("nobr"))
                {
                    RunAdoptionAgency("nobr");
                }

                InsertFormattingElement(tag);
                return;

            case var _ when FormattingElements.Contains(name):
                InsertFormattingElement(tag);
                return;

            case "button":
                if (HasOpenElementInScope("button"))
                {
                    GenerateImpliedEndTags();
                    PopUntilTagPopped("button");
                }

                ReconstructActiveFormattingElements();
                InsertElement(tag);
                return;

            case "applet"
            or "marquee"
            or "object":
                ReconstructActiveFormattingElements();
                InsertElement(tag);
                PushActiveFormattingMarker();
                return;

            // --- Parts of a ruby annotation ---
            case "rb"
            or "rtc":
                if (HasOpenElementInScope("ruby"))
                {
                    GenerateImpliedEndTags();
                }

                InsertElement(tag);
                return;

            case "rp"
            or "rt":
                if (HasOpenElementInScope("ruby"))
                {
                    GenerateImpliedEndTags("rtc");
                }

                InsertElement(tag);
                return;

            case "math"
            or "svg":
                ReconstructActiveFormattingElements();
                InsertForeignElement(tag, name == "svg");
                return;

            // --- <table> ---
            case "table":
                if (!_document.IsQuirksMode)
                {
                    ClosePElementInScope();
                }

                InsertElement(tag);
                _mode = InsertionMode.InTable;
                return;

            // --- <select> ---
            case "select":
                if (_context is not null && HtmlName(_context) == "select")
                {
                    return;
                }

                if (HasOpenElementInScope("select"))
                {
                    PopUntilTagPopped("select");
                    return;
                }

                ReconstructActiveFormattingElements();
                InsertElement(tag);
                return;

            // --- <option> / <optgroup> ---
            case "option"
            or "optgroup":
                if (HasOpenElementInScope("select"))
                {
                    GenerateImpliedEndTags(name == "option" ? "optgroup" : null);
                }
                else if (HtmlName(CurrentNode) is "option")
                {
                    PopCurrentElement();
                }

                ReconstructActiveFormattingElements();
                InsertElement(tag);
                return;

            // --- <frameset>: in place of a body that holds nothing to see ---
            case "frameset":
                if (_framesetAllowed && _openElements.Count > 1 && HtmlName(_openElements[1]) == "body")
                {
                    _openElements[1]._parentNode?.RemoveChild(_openElements[1]);
                    _openElements.RemoveRange(1, _openElements.Count - 1);
                    InsertElement(tag);
                    _mode = InsertionMode.InFrameset;
                }

                return;

            // --- <form> ---
            case "form":
                if (!MayOpenForm())
                {
                    return;
                }

                ClosePElementInScope();
                OpenForm(tag);
                return;

            // --- Any other start tag ---
            default:
                ReconstructActiveFormattingElements();
                InsertElement(tag);
                return;
        }
    }

    private static bool EndsFramesetChoice(StartTagToken tag) =>
        tag.TagName switch
        {
            "applet"
            or "area"
            or "br"
            or "button"
            or "dd"
            or "dt"
            or "embed"
            or "hr"
            or "iframe"
            or "image"
            or "img"
            or "keygen"
            or "li"
            or "listing"
            or "marquee"
            or "object"
            or "pre"
            or "select"
            or "table"
            or "textarea"
            or "wbr"
            or "xmp" => true,
            "input" => !tag.Attributes.TryGetValue("type", out string? type)
                || !type.Equals("hidden", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };

    private void InsertVoidElement(StartTagToken tag)
    {
        InsertElement(tag);
        if (_options.AutoCloseVoidElements)
        {
            PopCurrentElement();
        }
    }

    private void InsertFormattingElement(StartTagToken tag)
    {
        ReconstructActiveFormattingElements();
        PushActiveFormattingElement(InsertElement(tag));
    }

    private bool MayOpenForm() => _formElement is null || HasOpenElement("template");

    private void OpenForm(StartTagToken tag)
    {
        var form = InsertElement(tag);
        if (!HasOpenElement("template"))
        {
            _formElement = form;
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
            case "template":
                ProcessInHead(tag);
                return;

            case "body":
                if (!HasOpenElementInScope("body"))
                {
                    return; // Parse error — ignore.
                }

                _mode = InsertionMode.AfterBody;
                return;

            case "html":
                if (!HasOpenElementInScope("body"))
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

                // The end tag of any level closes the open heading.
                GenerateImpliedEndTags();
                while (!IsHeading(HtmlName(CurrentNode)))
                {
                    PopCurrentElement();
                }

                PopCurrentElement();
                return;

            case "li":
                if (!HasListItemInScope())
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
                if (!HasParagraphInScope())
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
                    InsertNode(NewText("</br>"));
                }
                else
                {
                    ReconstructActiveFormattingElements();
                    InsertElementByTagName("br");
                    PopCurrentElement();
                    _framesetAllowed = false;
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
            AppendText(textInText.Text, textInText);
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
            InsertComment(commentInTable);
            return;
        }

        if (token is DoctypeToken)
        {
            return; // Parse error — ignore.
        }

        if (token is TextToken)
        {
            if (HtmlName(CurrentNode) is not ("table" or "tbody" or "template" or "tfoot" or "thead" or "tr"))
            {
                _fosterParentingEnabled = true;
                ProcessInBody(token);
                _fosterParentingEnabled = false;
                return;
            }

            // Accumulate characters to be flushed as a batch.
            _pendingTableText.Add((TextToken)token);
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

                case var _ when name == "tr" || TableCellElements.Contains(name):
                    ClearStackBackToTableContext();
                    InsertElementByTagName("tbody");
                    _mode = InsertionMode.InTableBody;
                    DispatchToken(token);
                    return;

                case "table":
                    if (HasOpenElementInTableScope("table"))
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
                    if (MayOpenForm())
                    {
                        OpenForm(startInTable);
                        PopCurrentElement();
                    }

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
                if (HasOpenElementInTableScope("table"))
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
            _pendingTableText.Add(moreText);
            return;
        }

        FlushTableText();
        DispatchToken(token);
    }

    private void FlushTableText()
    {
        if (_mode != InsertionMode.InTableText)
        {
            return;
        }

        var first = _pendingTableText.Count > 0 ? _pendingTableText[0] : null;
        var combined = string.Concat(_pendingTableText.Select(t => t.Text)).Replace("\0", "", StringComparison.Ordinal);
        _pendingTableText.Clear();

        if (combined.Length > 0 && (!_options.TrimWhitespace || !TextToken.IsHtmlWhitespace(combined)))
        {
            if (TextToken.IsHtmlWhitespace(combined))
            {
                // Pure whitespace inside a table — insert directly without foster parenting.
                AppendText(combined, first!);
            }
            else
            {
                // Non-whitespace text — foster-parent it outside the table.
                _fosterParentingEnabled = true;
                ReconstructActiveFormattingElements();
                AppendText(combined, first!);
                _framesetAllowed = false;
                _fosterParentingEnabled = false;
            }
        }

        _mode = _originalMode;
    }

    // =========================================================================
    // Insertion mode: InCaption
    // =========================================================================

    private void ProcessInCaption(HtmlToken token)
    {
        if (token is EndTagToken { TagName: "caption" })
        {
            if (HasOpenElementInTableScope("caption"))
            {
                GenerateImpliedEndTags();
                PopUntilTagPopped("caption");
                ClearActiveFormattingElementsToMarker();
                _mode = InsertionMode.InTable;
            }
            else
            {
                // A caption closed at the depth cap took its marker with it, but left this mode.
                ResetInsertionModeAppropriately();
            }

            return;
        }

        if (
            token is StartTagToken captionStart
            && captionStart.TagName is "caption" or "col" or "colgroup" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr"
        )
        {
            if (HasOpenElementInTableScope("caption"))
            {
                GenerateImpliedEndTags();
                PopUntilTagPopped("caption");
                ClearActiveFormattingElementsToMarker();
                _mode = InsertionMode.InTable;
                DispatchToken(token);
            }

            return;
        }

        if (token is EndTagToken { TagName: "table" })
        {
            if (HasOpenElementInTableScope("caption"))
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
            token is EndTagToken
            {
                TagName: "body" or "col" or "colgroup" or "html" or "tbody" or "td" or "tfoot" or "th" or "thead" or "tr",
            }
        )
        {
            return; // Parse error — ignore.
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
            InsertComment(commentColGroup);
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
            if (HtmlName(CurrentNode) == "colgroup")
            {
                PopCurrentElement();
                _mode = InsertionMode.InTable;
            }
            else
            {
                ResetInsertionModeAppropriately();
            }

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
        if (HtmlName(CurrentNode) == "colgroup")
        {
            PopCurrentElement();
            _mode = InsertionMode.InTable;
        }
        else
        {
            ResetInsertionModeAppropriately();
            if (_mode == InsertionMode.InColumnGroup)
            {
                // The context of a fragment or a template: nothing but columns and white space belongs in it.
                if (token is TextToken text)
                {
                    InsertOnlyWhitespace(text);
                }

                return;
            }
        }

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
            && (
                sectionOrCaption.TagName is "caption" or "col" or "colgroup"
                || TableSectionElements.Contains(sectionOrCaption.TagName)
            )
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
            if (CloseTableRow())
            {
                DispatchToken(token);
            }

            return;
        }

        if (token is EndTagToken { TagName: "tr" })
        {
            CloseTableRow();
            return;
        }

        if (token is EndTagToken { TagName: "table" })
        {
            if (CloseTableRow())
            {
                DispatchToken(token);
            }

            return;
        }

        if (
            token is EndTagToken endSection
            && (endSection.TagName == "tbody" || endSection.TagName == "tfoot" || endSection.TagName == "thead")
        )
        {
            if (HasOpenElementInTableScope(endSection.TagName) && CloseTableRow())
            {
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
            if (HasOpenElementInTableScope(endCell.TagName))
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

        if (token is EndTagToken endSection && endSection.TagName is "table" or "tbody" or "tfoot" or "thead" or "tr")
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
            target.AppendChild(NewComment(commentAfterBody.Data, commentAfterBody));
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
            _mode = _context is null ? InsertionMode.AfterAfterBody : _mode;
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
        if (token is TextToken text)
        {
            InsertOnlyWhitespace(text);
            return;
        }

        if (token is CommentToken commentFrameset)
        {
            InsertComment(commentFrameset);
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
                if (HtmlName(CurrentNode) != "frameset" && _context is null)
                {
                    _mode = InsertionMode.AfterFrameset;
                }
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
        if (token is TextToken text)
        {
            InsertOnlyWhitespace(text);
            return;
        }

        if (token is CommentToken commentAfterFrameset)
        {
            InsertComment(commentAfterFrameset);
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

    // Beside a frameset only the white space of a text counts.
    private void InsertOnlyWhitespace(TextToken text)
    {
        string kept = string.Concat(text.Text.Where(c => c is ' ' or '\t' or '\n' or '\f' or '\r'));
        if (kept.Length > 0)
        {
            AppendText(kept, text);
        }
    }

    // =========================================================================
    // Insertion mode: AfterAfterFrameset
    // =========================================================================

    private void ProcessAfterAfterFrameset(HtmlToken token)
    {
        switch (token)
        {
            case CommentToken comment:
                _document.AppendChild(NewComment(comment.Data, comment));
                return;
            case TextToken text:
                InsertOnlyWhitespace(text);
                return;
            case StartTagToken { TagName: "html" }:
                ProcessInBody(token);
                return;
            case StartTagToken { TagName: "noframes" }:
                ProcessInHead(token);
                return;
        }
    }

    // =========================================================================
    // Insertion mode: AfterAfterBody
    // =========================================================================

    private void ProcessAfterAfterBody(HtmlToken token)
    {
        if (token is CommentToken commentAfterAfter)
        {
            _document.AppendChild(NewComment(commentAfterAfter.Data, commentAfterAfter));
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
        if (CurrentNode is not null && HtmlName(CurrentNode) == subject && !_activeFormattingElements.Contains(CurrentNode))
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

            // Step 4.6: Formatting element must be in scope, itself and not another element of its name.
            if (!IsInScope(formattingElement))
            {
                return; // Parse error — ignore.
            }

            // Step 4.9: Find the furthest block — the topmost special element above the
            // formatting element on the open elements stack.
            HtmlElement? furthestBlock = null;
            var formattingIndex = _openElements.IndexOf(formattingElement);
            for (var i = formattingIndex + 1; i < _openElements.Count; i++)
            {
                if (IsSpecialElement(_openElements[i]))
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
            var lastNode = furthestBlock;
            var nodeIndex = _openElements.IndexOf(furthestBlock);

            const int maxClones = 3;
            for (var innerIndex = 1; ; innerIndex++)
            {
                nodeIndex--;
                var node = _openElements[nodeIndex];
                if (ReferenceEquals(node, formattingElement))
                {
                    break;
                }

                var activeIndex = _activeFormattingElements.IndexOf(node);
                if (activeIndex >= 0 && innerIndex > maxClones)
                {
                    RemoveActiveFormattingElement(activeIndex, ref bookmark);
                    activeIndex = -1;
                }

                if (activeIndex < 0)
                {
                    _openElements.RemoveAt(nodeIndex);
                    continue;
                }

                var replacement = CloneOf(node);
                _activeFormattingElements[activeIndex] = replacement;
                _openElements[nodeIndex] = replacement;
                if (ReferenceEquals(lastNode, furthestBlock))
                {
                    bookmark = activeIndex + 1;
                }

                lastNode._parentNode?.RemoveChild(lastNode);
                replacement.AppendChild(lastNode);
                lastNode = replacement;
            }

            // Step 4.15: Insert lastNode into the common ancestor.
            lastNode._parentNode?.RemoveChild(lastNode);
            InsertAt(commonAncestor, lastNode);

            // Step 4.16: Create a replacement for the original formatting element.
            var formattingReplacement = CloneOf(formattingElement);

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
            RemoveActiveFormattingElement(_activeFormattingElements.IndexOf(formattingElement), ref bookmark);
            _activeFormattingElements.Insert(bookmark, formattingReplacement);

            _openElements.Remove(formattingElement);
            var furthestBlockIndex = _openElements.IndexOf(furthestBlock);
            _openElements.Insert(furthestBlockIndex + 1, formattingReplacement);
        }
    }

    private void RemoveActiveFormattingElement(int index, ref int bookmark)
    {
        _activeFormattingElements.RemoveAt(index);
        if (index < bookmark)
        {
            bookmark--;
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
                InsertNode(NewText($"</{tagName}>"));
            }

            return;
        }

        if (BlockEndTags.Contains(tagName))
        {
            CloseBlock(tagName);
            return;
        }

        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            var element = _openElements[i];

            if (HtmlName(element) == tagName)
            {
                GenerateImpliedEndTags(tagName);
                PopUntilTagPopped(tagName);
                return;
            }

            if (IsSpecialElement(element))
            {
                if (_options.PreserveMalformedTags)
                {
                    InsertNode(NewText($"</{tagName}>"));
                }

                return;
            }
        }
    }

    /// <summary>
    /// Closes the nearest <paramref name="tagName"/> in scope with whatever is open inside it.
    /// </summary>
    private void CloseBlock(string tagName)
    {
        // The open form alone is taken out from under what is open inside it.
        bool closesOpenForm = tagName == "form" && !HasOpenElement("template");
        var form = _formElement;
        if (closesOpenForm)
        {
            _formElement = null;
        }

        if (closesOpenForm ? form is null || !IsInScope(form) : !HasOpenElementInScope(tagName))
        {
            if (_options.PreserveMalformedTags)
            {
                InsertNode(NewText($"</{tagName}>"));
            }

            return;
        }

        GenerateImpliedEndTags();
        if (closesOpenForm)
        {
            _openElements.Remove(form!);
        }
        else
        {
            PopUntilTagPopped(tagName);
        }
    }

    // =========================================================================
    // Stack accessors and helpers
    // =========================================================================

    /// <summary>Gets the current node — the top of the open elements stack.</summary>
    private HtmlElement? CurrentNode => _openElements.Count > 0 ? _openElements[^1] : null;

    private static bool IsForeign(HtmlElement element) => element.IsSvg || element.IsMathMl;

    // The name of an HTML element; an element of SVG or MathML has none, since the rules for HTML do not mean it.
    private static string HtmlName(HtmlElement? element) => element is null || IsForeign(element) ? "" : element.LocalName;

    // The elements of SVG and MathML whose content is HTML.
    private static bool IsHtmlIntegrationPoint(HtmlElement element) =>
        element is { IsSvg: true, LocalName: "foreignobject" or "desc" or "title" }
        || element is { IsMathMl: true, LocalName: "annotation-xml" }
            && element.GetAttribute("encoding")?.ToLowerInvariant() is "text/html" or "application/xhtml+xml";

    private static bool IsMathMlTextIntegrationPoint(HtmlElement element) =>
        element is { IsMathMl: true, LocalName: "mi" or "mo" or "mn" or "ms" or "mtext" };

    /// <summary>
    /// The node into which newly created nodes are inserted.
    /// When foster parenting is active this redirects to the foster parent node.
    /// </summary>
    private void InsertNode(HtmlNode node) => InsertAt((HtmlNode?)CurrentNode ?? _document, node);

    private void InsertAt(HtmlNode target, HtmlNode node)
    {
        var (parent, before) = PlaceIn(target);
        if (before is null)
        {
            parent.AppendChild(node);
        }
        else
        {
            parent.InsertBefore(node, before);
        }
    }

    // The appropriate place for inserting a node (§13.2.6.1): with foster parenting on and a table part as the target,
    // just before the last open table, or into a template opened after it.
    private (HtmlNode Parent, HtmlNode? Before) PlaceIn(HtmlNode target)
    {
        if (_fosterParentingEnabled && HtmlName(target as HtmlElement) is "table" or "tbody" or "tfoot" or "thead" or "tr")
        {
            for (var i = _openElements.Count - 1; i >= 0; i--)
            {
                var open = _openElements[i];
                if (HtmlName(open) == "template")
                {
                    target = open;
                    break;
                }

                if (HtmlName(open) == "table")
                {
                    if (open._parentNode is { } parent)
                    {
                        return (parent, open);
                    }

                    target = i > 0 ? _openElements[i - 1] : _document;
                    break;
                }

                if (i == 0)
                {
                    target = open;
                }
            }
        }

        return (ContentOf(target), null);
    }

    private HtmlElement InsertElement(StartTagToken tag)
    {
        HtmlElement element = CreateElementFromTag(tag);
        _dropsLineFeed = _options.BrowserLineBreaks && element.LocalName is ("pre" or "listing" or "textarea");
        return InsertAndPush(element);
    }

    // A template that gives the element it is in a shadow tree (§13.2.6.4.4): it is open while its content is read, and goes
    // into no tree itself.
    private bool OpenShadowTree(StartTagToken tag)
    {
        if (
            !_options.AllowsShadowTrees
            || !tag.Attributes.TryGetValue("shadowrootmode", out string? mode)
            || mode.ToLowerInvariant() is not ("open" or "closed")
            || _openElements.Count < 2
            || PlaceIn(CurrentNode!).Parent is not HtmlElement { ShadowRoot: null } host
            || !HtmlShadowRoot.CanHost(host)
        )
        {
            return false;
        }

        if (_openElements.Count >= _options.MaxDepth)
        {
            LimitsHit |= HtmlParseLimits.Depth;
            CloseAtDepthCap();
        }

        var root = new HtmlShadowRoot(host, isOpen: mode.Equals("open", StringComparison.OrdinalIgnoreCase))
        {
            DelegatesFocus = tag.Attributes.ContainsKey("shadowrootdelegatesfocus"),
            IsClonable = tag.Attributes.ContainsKey("shadowrootclonable"),
            IsSerializable = tag.Attributes.ContainsKey("shadowrootserializable"),
            IsDeclarative = true,
        };
        HtmlElement template = CreateElementFromTag(tag);
        template.FillShadowTree(root);
        host.AttachShadow(root);
        _openElements.Add(template);
        return true;
    }

    private HtmlElement InsertElementByTagName(string tagName) => InsertAndPush(NewElement(tagName));

    /// <summary>
    /// Inserts <paramref name="element"/> at the current node and opens it. At <see cref="HtmlParserOptions.MaxDepth"/>
    /// open elements the deepest one is closed first, so the stack, and every walk over it, stays bounded.
    /// </summary>
    private HtmlElement InsertAndPush(HtmlElement element)
    {
        if (_openElements.Count >= _options.MaxDepth)
        {
            LimitsHit |= HtmlParseLimits.Depth;
            CloseAtDepthCap();
        }

        InsertNode(element);
        _openElements.Add(element);
        return element;
    }

    // The scope marker and the template mode an element opened go with it: left behind, they would pile up past the
    // depth cap, and every formatting end tag searches that list.
    private void CloseAtDepthCap()
    {
        string name = HtmlName(CurrentNode);
        PopCurrentElement();
        if (name is "template" or "caption" or "td" or "th")
        {
            ClearActiveFormattingElementsToMarker();
        }

        if (name == "template" && _templateModes.Count > 0)
        {
            _templateModes.Pop();
        }
    }

    private HtmlElement CreateElementFromTag(StartTagToken tag)
    {
        var element = NewElement(tag.TagName);

        // A start tag's token records the column after its '<', which is on the same line.
        element.SourcePosition = new HtmlSourcePosition(tag.Line, tag.Column - 1);
        element.HasDuplicateAttribute = tag.HasDuplicateAttribute;
        foreach (var (attrName, attrValue) in tag.Attributes)
        {
            element.SetAttribute(attrName, attrValue);
        }

        return element;
    }

    // A start tag's attributes are bounded by the markup; those of its clones, one per later paragraph, are not.
    private HtmlElement CloneOf(HtmlElement element)
    {
        var clone = NewElement(element.LocalName);
        _nodeCount += element.AttributeCount;
        var limit = Math.Max(MinCloned, MaxClonedPerCharacter * (long)MarkupLength);
        foreach (var attribute in element.Attributes)
        {
            _cloned += attribute.Name.Length + attribute.Value.Length;
            if (_cloned > limit)
            {
                LimitsHit |= HtmlParseLimits.Attributes;
                break;
            }

            clone.SetAttribute(attribute.Name, attribute.Value);
        }

        return clone;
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
        if (_openElements.Count == 0)
        {
            return;
        }

        string name = HtmlName(CurrentNode);
        _openElements.RemoveAt(_openElements.Count - 1);

        // Whatever closes these takes their marker along: one left behind per table cell would pile up without bound.
        if (name is "applet" or "marquee" or "object")
        {
            ClearActiveFormattingElementsToMarker();
        }
    }

    private void PopUntilTagPopped(string tagName)
    {
        while (_openElements.Count > 0)
        {
            bool found = HtmlName(CurrentNode) == tagName;
            PopCurrentElement();
            if (found)
            {
                break;
            }
        }
    }

    private static bool IsHeading(string? tagName) => tagName is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";

    private HtmlElement? FindOpenElement(string tagName)
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            if (HtmlName(_openElements[i]) == tagName)
            {
                return _openElements[i];
            }
        }

        return null;
    }

    // §13.2.6.4.7, a start tag li, dd or dt: walk down the stack to the nearest open item of those names and close it,
    // stopping at a special element other than address, div and p, so a list nested in an item keeps the item open.
    private void CloseListItem(string[] names)
    {
        for (int i = _openElements.Count - 1; i >= 0; i--)
        {
            string open = HtmlName(_openElements[i]);
            if (Array.IndexOf(names, open) >= 0)
            {
                GenerateImpliedEndTags(open);
                PopUntilTagPopped(open);
                return;
            }
            if (IsSpecialElement(_openElements[i]) && open is not ("address" or "div" or "p"))
                return;
        }
    }

    private bool HasOpenElement(string tagName)
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            if (HtmlName(_openElements[i]) == tagName)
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
            if (HtmlName(_openElements[i]) == tagName)
            {
                return true;
            }

            if (IsScopeBoundary(_openElements[i]))
            {
                return false;
            }
        }

        return false;
    }

    // Button scope (§13.2.4.2): a button bounds it too.
    private bool HasParagraphInScope()
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            var name = HtmlName(_openElements[i]);
            if (name is "p" or "button" || IsScopeBoundary(_openElements[i]))
            {
                return name == "p";
            }
        }

        return false;
    }

    // List item scope: a list bounds it too.
    private bool HasListItemInScope()
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            var name = HtmlName(_openElements[i]);
            if (name is "li" or "ol" or "ul" || IsScopeBoundary(_openElements[i]))
            {
                return name == "li";
            }
        }

        return false;
    }

    private bool IsInScope(HtmlElement element)
    {
        for (var i = _openElements.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_openElements[i], element))
            {
                return true;
            }

            if (IsScopeBoundary(_openElements[i]))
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
            var name = HtmlName(_openElements[i]);
            if (name == tagName)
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
    /// Returns <see langword="true"/> when <paramref name="element"/> is one of the
    /// standard scope-boundary elements defined by the HTML5 spec.
    /// </summary>
    private static bool IsScopeBoundary(HtmlElement element) =>
        IsForeign(element)
            ? IsForeignSpecialElement(element)
            : element.LocalName
                is "applet"
                    or "caption"
                    or "html"
                    or "marquee"
                    or "object"
                    or "select"
                    or "table"
                    or "td"
                    or "template"
                    or "th";

    private static bool IsForeignSpecialElement(HtmlElement element) =>
        IsMathMlTextIntegrationPoint(element)
        || element is { IsMathMl: true, LocalName: "annotation-xml" }
        || element is { IsSvg: true, LocalName: "foreignobject" or "desc" or "title" };

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="element"/> is a "special"
    /// element per the HTML5 spec. Special elements act as boundaries in the adoption
    /// agency algorithm and the "any other end tag" rule.
    /// </summary>
    private static bool IsSpecialElement(HtmlElement element) =>
        IsForeign(element) ? IsForeignSpecialElement(element) : IsSpecialName(element.LocalName);

    private static bool IsSpecialName(string name) =>
        name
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
            var name = HtmlName(CurrentNode);
            if (exclude is not null && name == exclude)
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
        if (HasParagraphInScope())
        {
            GenerateImpliedEndTags("p");
            PopUntilTagPopped("p");
        }
    }

    private void ClearStackBackToTableContext()
    {
        while (_openElements.Count > 0)
        {
            var name = HtmlName(CurrentNode);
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
            var name = HtmlName(CurrentNode);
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
            var name = HtmlName(CurrentNode);
            if (name is "tr" or "template" or "html")
            {
                break;
            }

            PopCurrentElement();
        }
    }

    /// <summary>
    /// Closes the open row. Without one (a template's cells, a stray cell, a row dropped at the depth cap) the mode
    /// follows the open elements.
    /// </summary>
    /// <returns>Whether the mode changed; a token reprocessed in the same mode would never end.</returns>
    private bool CloseTableRow()
    {
        if (HasOpenElementInTableScope("tr"))
        {
            ClearStackBackToTableRowContext();
            PopCurrentElement(); // pop the <tr>
            _mode = InsertionMode.InTableBody;
            return true;
        }

        var mode = _mode;
        ResetInsertionModeAppropriately();
        return _mode != mode;
    }

    private void CloseTableCell()
    {
        if (HasOpenElementInTableScope("td") || HasOpenElementInTableScope("th"))
        {
            while (HtmlName(CurrentNode) is not ("td" or "th"))
            {
                PopCurrentElement();
            }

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
            // The root of a fragment stands for its context element.
            var last = i == 0 && _context is not null;
            var name = last ? HtmlName(_context) : HtmlName(_openElements[i]);
            InsertionMode? resolved = name switch
            {
                "td" or "th" or "head" when last => InsertionMode.InBody,
                "td" or "th" => InsertionMode.InCell,
                "tr" => InsertionMode.InRow,
                "tbody" or "thead" or "tfoot" => InsertionMode.InTableBody,
                "caption" => InsertionMode.InCaption,
                "colgroup" => InsertionMode.InColumnGroup,
                "table" => InsertionMode.InTable,
                "template" => _templateModes.Count > 0 ? _templateModes.Peek() : InsertionMode.InBody,
                "head" => InsertionMode.InHead,
                "body" => InsertionMode.InBody,
                "frameset" => InsertionMode.InFrameset,
                "html" => _headElement is null ? InsertionMode.BeforeHead : InsertionMode.AfterHead,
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

    // =========================================================================
    // Active formatting elements
    // =========================================================================

    /// <summary>
    /// Pushes <paramref name="element"/> onto the active formatting elements list with the "Noah's ark" rule: at most
    /// three equal elements stand between two scope markers. Nor do more than can be open at once, since every
    /// formatting tag searches them.
    /// </summary>
    private void PushActiveFormattingElement(HtmlElement element)
    {
        int equal = 0;
        int first = _activeFormattingElements.Count;
        while (first > 0 && _activeFormattingElements[first - 1] is { } existing)
        {
            first--;
            if (existing.LocalName == element.LocalName && existing.HasSameAttributes(element) && ++equal == 3)
            {
                _activeFormattingElements.RemoveAt(first);
                _activeFormattingElements.Add(element);
                return;
            }
        }

        if (_activeFormattingElements.Count - first >= _options.MaxDepth)
        {
            _activeFormattingElements.RemoveAt(first);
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

            if (element.LocalName == tagName)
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

            var newElement = CloneOf(entry);
            InsertAndPush(newElement);
            if (entryIndex >= _activeFormattingElements.Count)
            {
                return; // Making room at the depth cap closed a cell, caption or template and cleared the list.
            }

            _activeFormattingElements[entryIndex] = newElement;
            entryIndex++;
        }
    }

    // =========================================================================
    // Node insertion helpers
    // =========================================================================

    private void InsertComment(CommentToken token)
    {
        InsertNode(NewComment(token.Data, token));
    }

    private void InsertWhitespaceText(TextToken token)
    {
        AppendText(token.Text, token);
    }

    // =========================================================================
    // Insertion mode: InTemplate
    // =========================================================================

    private void ProcessInTemplate(HtmlToken token)
    {
        switch (token)
        {
            case TextToken or CommentToken or DoctypeToken:
                ProcessInBody(token);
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
                ProcessInHead(token);
                return;

            case StartTagToken start:
                SwitchTemplateMode(
                    start.TagName switch
                    {
                        "caption" or "colgroup" or "tbody" or "tfoot" or "thead" => InsertionMode.InTable,
                        "col" => InsertionMode.InColumnGroup,
                        "tr" => InsertionMode.InTableBody,
                        "td" or "th" => InsertionMode.InRow,
                        _ => InsertionMode.InBody,
                    },
                    token
                );
                return;

            default:
                return; // Any other end tag: parse error, ignored.
        }
    }

    private void SwitchTemplateMode(InsertionMode mode, HtmlToken token)
    {
        if (_templateModes.Count > 0)
        {
            _templateModes.Pop();
        }

        _templateModes.Push(mode);
        _mode = mode;
        DispatchToken(token);
    }

    /// <summary>Closes the innermost open template and the modes it opened.</summary>
    private void CloseTemplate()
    {
        PopUntilTagPopped("template");
        ClearActiveFormattingElementsToMarker();
        if (_templateModes.Count > 0)
        {
            _templateModes.Pop();
        }

        ResetInsertionModeAppropriately();
    }

    // =========================================================================
    // Node creation, counted against HtmlParserOptions.MaxNodes
    // =========================================================================

    private HtmlElement NewElement(string tagName)
    {
        _nodeCount++;
        HtmlElement element = _document.CreateElement(tagName);
        element.IsReadWithoutScripts = tagName == "noscript" && !_options.RunsScripts;
        return element;
    }

    private HtmlTextNode NewText(string text, HtmlToken? from = null)
    {
        _nodeCount++;
        var node = _document.CreateTextNode(text);
        if (from is not null)
        {
            node.SourcePosition = new HtmlSourcePosition(from.Line, from.Column);
        }

        return node;
    }

    private HtmlComment NewComment(string data, HtmlToken? from = null)
    {
        _nodeCount++;
        var node = _document.CreateComment(data);
        if (from is not null)
        {
            node.SourcePosition = new HtmlSourcePosition(from.Line, from.Column);
        }

        return node;
    }

    // =========================================================================
    // Text merging
    // =========================================================================

    // Text appended to an existing node collects here and is written once, so a run of N tokens merging into one node
    // costs linear work rather than N string copies, also where a table's cells and the text before it take turns.
    private readonly Dictionary<HtmlTextNode, StringBuilder> _pendingText = [];

    private void AppendText(string content, TextToken from)
    {
        var (parent, before) = PlaceIn((HtmlNode?)CurrentNode ?? _document);
        if ((before is null ? parent._lastChild : before._previousSibling) is not HtmlTextNode existing)
        {
            InsertNode(NewText(content, from));
            return;
        }

        if (!_pendingText.TryGetValue(existing, out var pending))
        {
            _pendingText[existing] = pending = new StringBuilder(existing.Text);
        }

        pending.Append(content);
    }

    private void FlushPendingText()
    {
        foreach (var (node, text) in _pendingText)
        {
            node.Text = text.ToString();
        }

        _pendingText.Clear();
    }

    /// <summary>Where children of <paramref name="node"/> go: a <c>template</c> element's content, else the node.</summary>
    private static HtmlNode ContentOf(HtmlNode node) => (node as HtmlElement)?.TemplateContent ?? node;

    // =========================================================================
    // Utility predicates
    // =========================================================================

    private static bool IsWhitespaceTextToken(HtmlToken token) => token is TextToken { IsWhitespace: true };
}
