using System.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing.Tokens;

namespace Darkraise.Text.Html.Parsing;

/// <summary>
/// Makes the tree of a document from its tokens by the rules of the HTML standard (§13.2.6), which say for any input what it
/// means. Scripts do not run, so that <c>noscript</c> holds elements.
/// </summary>
/// <param name="options">The limits.</param>
/// <param name="tokenizer">Where the tokens are from, which is told how to read what is in some elements.</param>
/// <param name="cancellationToken">Ends the work.</param>
internal sealed partial class HtmlTreeBuilder(
    HtmlParserOptions options,
    HtmlTokenizer? tokenizer = null,
    CancellationToken cancellationToken = default
)
{
    private readonly HtmlDocument _document = new();

    // The text of nodes that got more than one piece, which is written once at the end: text that leaves a table goes on where
    // it was left, again and again.
    private readonly Dictionary<HtmlTextNode, StringBuilder> _texts = [];

    // Elements that are opened again take their attributes with them, so that a few long ones could fill the memory.
    private long _copied;

    // The open elements from the root on.
    private readonly List<HtmlElement> _open = [];

    // The open formatting elements, and nulls that shut off those before them.
    private readonly List<HtmlElement?> _formatting = [];
    private readonly Stack<InsertionMode> _templateModes = new();
    private readonly StringBuilder _tableText = new();
    private InsertionMode _mode = InsertionMode.Initial;
    private InsertionMode _originalMode;
    private HtmlElement? _head;
    private HtmlElement? _form;

    // The element whose inner HTML is read.
    private HtmlElement? _context;
    private bool _allowsFrameset = true;
    private bool _isFostering;
    private bool _skipsLineFeed;
    private int _nodes;
    private HtmlToken? _tableTextToken;

    internal HtmlParseLimits LimitsHit { get; private set; }

    private HtmlElement Current => _open[^1];

    // The standard's "adjusted current node".
    private HtmlElement Adjusted => _open.Count == 1 && _context is not null ? _context : Current;

    private bool IsInTemplate => _templateModes.Count > 0;

    /// <summary>Makes a document.</summary>
    internal HtmlDocument Build(IEnumerable<HtmlToken> tokens)
    {
        Run(tokens);
        return _document;
    }

    /// <summary>
    /// Reads what would be inside of an element. The document has it in its body, in a copy of the element if one is given.
    /// </summary>
    internal HtmlDocument BuildFragment(IEnumerable<HtmlToken> tokens, HtmlElement? context)
    {
        _context = context ?? new HtmlElement("body");
        _document.IsQuirksMode = context?.OwnerDocument?.IsQuirksMode ?? false;
        HtmlElement root = NewElement("html");
        _open.Add(root);
        if (IsHtml(_context, "template"))
            _templateModes.Push(InsertionMode.InTemplate);
        ResetMode();
        for (HtmlNode? node = _context; node is not null; node = node.ParentNode)
        {
            if (node is HtmlElement element && IsHtml(element, "form"))
            {
                _form = element;
                break;
            }
        }

        if (tokenizer is not null && _context.Namespace is HtmlNamespace.Html)
            tokenizer.TextKind = KindOf(_context.LocalName);
        Run(tokens);

        HtmlElement html = NewElement("html"),
            target = NewElement("body");
        _document.AppendChild(html);
        html.AppendChild(target);
        if (context is not null)
        {
            HtmlElement copy = NewElement(context.LocalName, context.Namespace);
            target.AppendChild(copy);
            target = copy;
        }

        HtmlNode content = ContentOf(target);
        while (root.FirstChild is { } child)
            content.AppendChild(child);
        return _document;
    }

    private static HtmlTextKind KindOf(string element) =>
        element switch
        {
            "title" or "textarea" => HtmlTextKind.Escapable,
            "style" or "xmp" or "iframe" or "noembed" or "noframes" => HtmlTextKind.Raw,
            "script" => HtmlTextKind.Script,
            "plaintext" => HtmlTextKind.Plain,
            _ => HtmlTextKind.Data,
        };

    private void Run(IEnumerable<HtmlToken> tokens)
    {
        foreach (HtmlToken token in tokens)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_nodes >= options.MaxNodes)
            {
                LimitsHit |= HtmlParseLimits.Nodes;
                break;
            }

            try
            {
                Read(token);
            }
            catch (Exception exception) when (exception is not OperationCanceledException && !options.RethrowInternalErrors)
            {
                // What cannot be put into the tree is left out.
            }

            if (token.Type == TokenType.EndOfFile)
                break;
            if (tokenizer is not null)
                tokenizer.AllowsCData = _open.Count > 0 && Adjusted.Namespace is not HtmlNamespace.Html;
        }

        WriteTexts();
    }

    private void Read(HtmlToken token)
    {
        if (_skipsLineFeed)
        {
            _skipsLineFeed = false;
            if (token is TextToken { Text: ['\n', .. var rest] } text)
            {
                if (rest.Length == 0)
                    return;
                token = new TextToken(rest) { Line = text.Line + 1, Column = 1 };
            }
        }

        Process(token);
    }

    private void Process(HtmlToken token)
    {
        if (IsForeign(token))
            ProcessForeign(token);
        else
            ProcessBy(_mode, token);
    }

    private void ProcessBy(InsertionMode mode, HtmlToken token)
    {
        switch (mode)
        {
            case InsertionMode.Initial:
                InInitial(token);
                break;
            case InsertionMode.BeforeHtml:
                InBeforeHtml(token);
                break;
            case InsertionMode.BeforeHead:
                InBeforeHead(token);
                break;
            case InsertionMode.InHead:
                InHead(token);
                break;
            case InsertionMode.InHeadNoscript:
                InHeadNoscript(token);
                break;
            case InsertionMode.AfterHead:
                InAfterHead(token);
                break;
            case InsertionMode.InBody:
                InBody(token);
                break;
            case InsertionMode.Text:
                InText(token);
                break;
            case InsertionMode.InTable:
                InTable(token);
                break;
            case InsertionMode.InTableText:
                InTableText(token);
                break;
            case InsertionMode.InCaption:
                InCaption(token);
                break;
            case InsertionMode.InColumnGroup:
                InColumnGroup(token);
                break;
            case InsertionMode.InTableBody:
                InTableBody(token);
                break;
            case InsertionMode.InRow:
                InRow(token);
                break;
            case InsertionMode.InCell:
                InCell(token);
                break;
            case InsertionMode.InTemplate:
                InTemplate(token);
                break;
            case InsertionMode.AfterBody:
                InAfterBody(token);
                break;
            case InsertionMode.InFrameset:
                InFrameset(token);
                break;
            case InsertionMode.AfterFrameset:
                InAfterFrameset(token);
                break;
            case InsertionMode.AfterAfterBody:
                InAfterAfterBody(token);
                break;
            case InsertionMode.AfterAfterFrameset:
                InAfterAfterFrameset(token);
                break;
        }
    }

    // Something can be seen already that a frameset would take the place of.
    private void ForbidFrameset() => _allowsFrameset &= IsInTemplate;

    private void Switch(InsertionMode mode, HtmlToken token)
    {
        _mode = mode;
        Process(token);
    }

    // -------------------------------------------------------------------------
    // Nodes
    // -------------------------------------------------------------------------

    private HtmlElement NewElement(string name, HtmlNamespace space = HtmlNamespace.Html)
    {
        _nodes++;
        HtmlElement element = _document.CreateElement(name);
        element.Namespace = space;
        return element;
    }

    private HtmlElement NewElement(StartTagToken tag, HtmlNamespace space = HtmlNamespace.Html)
    {
        HtmlElement element = NewElement(tag.TagName, space);
        element.SourcePosition = PlaceOf(tag);
        foreach ((string name, string value) in tag.Attributes)
            element.SetAttribute(name, value);
        return element;
    }

    private static HtmlSourcePosition PlaceOf(HtmlToken token) => new(token.Line, token.Column);

    private HtmlElement Insert(StartTagToken tag) => Open(NewElement(tag));

    private HtmlElement Insert(string name) => Open(NewElement(name));

    // An element that holds nothing.
    private void InsertEmpty(StartTagToken tag)
    {
        Insert(tag);
        _open.RemoveAt(_open.Count - 1);
    }

    private HtmlElement Open(HtmlElement element)
    {
        if (_open.Count >= options.MaxDepth && _open.Count > 1)
        {
            LimitsHit |= HtmlParseLimits.Depth;
            CloseTooDeep();
        }

        InsertNode(element);
        _open.Add(element);
        return element;
    }

    // What an element opened goes with it: left behind, the marks would pile up beyond the greatest depth.
    private void CloseTooDeep()
    {
        HtmlElement element = Current;
        _open.RemoveAt(_open.Count - 1);
        if (element.Namespace is not HtmlNamespace.Html)
            return;
        if (element.LocalName is "template" or "caption" or "td" or "th" or "applet" or "marquee" or "object")
            ClearFormatting();
        if (element.LocalName == "template" && _templateModes.Count > 0)
            _templateModes.Pop();
        if (
            _mode is not InsertionMode.Text
            && element.LocalName
                is "template"
                    or "caption"
                    or "td"
                    or "th"
                    or "tr"
                    or "tbody"
                    or "thead"
                    or "tfoot"
                    or "colgroup"
                    or "table"
        )
            ResetMode();
    }

    private void InsertComment(CommentToken token, HtmlNode? parent = null)
    {
        _nodes++;
        HtmlComment comment = _document.CreateComment(token.Data);
        comment.SourcePosition = PlaceOf(token);
        if (parent is null)
            InsertNode(comment);
        else
            parent.AppendChild(comment);
    }

    private void InsertNode(HtmlNode node, HtmlElement? target = null)
    {
        (HtmlNode parent, HtmlNode? before) = FindPlace(target ?? Current);
        if (before is null)
            parent.AppendChild(node);
        else
            parent.InsertBefore(node, before);
    }

    // §13.2.6.1: what does not belong into a table comes before it.
    private (HtmlNode Parent, HtmlNode? Before) FindPlace(HtmlElement target)
    {
        if (!_isFostering || !IsTablePart(target))
            return (ContentOf(target), null);
        for (int i = _open.Count - 1; i > 0; i--)
        {
            HtmlElement element = _open[i];
            if (IsHtml(element, "template"))
                return (ContentOf(element), null);
            if (IsHtml(element, "table"))
                return element.ParentNode is { } parent ? (parent, element) : (ContentOf(_open[i - 1]), null);
        }

        return (_open[0], null);
    }

    private static HtmlNode ContentOf(HtmlNode node) => (node as HtmlElement)?.TemplateContent ?? node;

    private void InsertText(string text, HtmlToken token)
    {
        if (text.Length == 0)
            return;
        (HtmlNode parent, HtmlNode? before) = FindPlace(Current);
        if ((before is null ? parent.LastChild : before.PreviousSibling) is HtmlTextNode node)
        {
            if (!_texts.TryGetValue(node, out StringBuilder? pieces))
                _texts.Add(node, pieces = new StringBuilder(node.Text));
            pieces.Append(text);
            return;
        }

        _nodes++;
        node = _document.CreateTextNode(text);
        node.SourcePosition = PlaceOf(token);
        if (before is null)
            parent.AppendChild(node);
        else
            parent.InsertBefore(node, before);
    }

    private void WriteTexts()
    {
        foreach ((HtmlTextNode node, StringBuilder pieces) in _texts)
            node.Text = pieces.ToString();
        _texts.Clear();
    }

    private static void MergeAttributes(StartTagToken tag, HtmlElement element)
    {
        foreach ((string name, string value) in tag.Attributes)
        {
            if (!element.HasAttribute(name))
                element.SetAttribute(name, value);
        }
    }

    // Its content is text up to its end tag.
    private void InsertTextElement(StartTagToken tag)
    {
        Insert(tag);
        if (tokenizer is not null)
            tokenizer.TextKind = KindOf(tag.TagName);
        _originalMode = _mode;
        _mode = InsertionMode.Text;
    }

    // -------------------------------------------------------------------------
    // Text tokens
    // -------------------------------------------------------------------------

    private static bool IsWhitespace(string text) => !text.AsSpan().ContainsAnyExcept(" \t\n\f\r");

    private static string OnlyWhitespace(string text) =>
        IsWhitespace(text) ? text : string.Concat(text.Where(character => character is ' ' or '\t' or '\n' or '\f' or '\r'));

    // Takes the whitespace off that a text begins with. Null is left when it is all.
    private static TextToken? SkipWhitespace(TextToken token, out string whitespace)
    {
        int length = token.Text.AsSpan().IndexOfAnyExcept(" \t\n\f\r");
        whitespace = length < 0 ? token.Text : token.Text[..length];
        if (length <= 0)
            return length < 0 ? null : token;
        int lines = whitespace.AsSpan().Count('\n');
        return new TextToken(token.Text[length..])
        {
            Line = token.Line + lines,
            Column = lines == 0 ? token.Column + length : length - whitespace.LastIndexOf('\n'),
        };
    }

    // -------------------------------------------------------------------------
    // Open elements
    // -------------------------------------------------------------------------

    private static bool IsHtml(HtmlElement element, string name) =>
        element.Namespace is HtmlNamespace.Html && element.LocalName == name;

    private static bool IsTablePart(HtmlElement element) =>
        element.Namespace is HtmlNamespace.Html && element.LocalName is "table" or "tbody" or "tfoot" or "thead" or "tr";

    private static bool IsHeading(string name) => name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";

    private bool IsCurrent(string name) => IsHtml(Current, name);

    private bool HasOpen(string name) => _open.Exists(element => IsHtml(element, name));

    // The outermost element stays: everything is in it.
    private void PopUntil(string name)
    {
        while (_open.Count > 1)
        {
            bool isLast = IsCurrent(name);
            _open.RemoveAt(_open.Count - 1);
            if (isLast)
                return;
        }
    }

    private void PopUntil(HtmlElement element)
    {
        int at = Math.Max(_open.LastIndexOf(element), 1);
        _open.RemoveRange(at, _open.Count - at);
    }

    private enum Scope
    {
        Any,
        Button,
        List,
        Table,
    }

    private bool IsInScope(string name, Scope scope = Scope.Any)
    {
        for (int i = _open.Count - 1; i >= 0; i--)
        {
            if (IsHtml(_open[i], name))
                return true;
            if (EndsScope(_open[i], scope))
                return false;
        }

        return false;
    }

    private bool IsInScope(HtmlElement element)
    {
        for (int i = _open.Count - 1; i >= 0; i--)
        {
            if (_open[i] == element)
                return true;
            if (EndsScope(_open[i], Scope.Any))
                return false;
        }

        return false;
    }

    private static bool EndsScope(HtmlElement element, Scope scope)
    {
        string name = element.LocalName;
        if (scope is Scope.Table)
            return element.Namespace is HtmlNamespace.Html && name is "html" or "table" or "template";
        return element.Namespace switch
        {
            HtmlNamespace.Svg => name is "foreignobject" or "desc" or "title",
            HtmlNamespace.MathMl => name is "mi" or "mo" or "mn" or "ms" or "mtext" or "annotation-xml",
            _ => name
                is "applet"
                    or "caption"
                    or "html"
                    or "table"
                    or "td"
                    or "th"
                    or "marquee"
                    or "object"
                    or "select"
                    or "template"
                || (scope is Scope.Button && name == "button")
                || (scope is Scope.List && name is "ol" or "ul"),
        };
    }

    private void CloseImplied(string? except = null)
    {
        while (
            _open.Count > 1
            && Current.Namespace is HtmlNamespace.Html
            && Current.LocalName != except
            && Current.LocalName is "dd" or "dt" or "li" or "optgroup" or "option" or "p" or "rb" or "rp" or "rt" or "rtc"
        )
            _open.RemoveAt(_open.Count - 1);
    }

    private void CloseParagraph()
    {
        if (!IsInScope("p", Scope.Button))
            return;
        CloseImplied("p");
        PopUntil("p");
    }

    private void ResetMode()
    {
        for (int i = _open.Count - 1; ; i--)
        {
            bool isLast = i == 0;
            HtmlElement element = isLast && _context is not null ? _context : _open[i];
            InsertionMode? mode = element.Namespace is not HtmlNamespace.Html
                ? null
                : element.LocalName switch
                {
                    "td" or "th" when !isLast => InsertionMode.InCell,
                    "tr" => InsertionMode.InRow,
                    "tbody" or "thead" or "tfoot" => InsertionMode.InTableBody,
                    "caption" => InsertionMode.InCaption,
                    "colgroup" => InsertionMode.InColumnGroup,
                    "table" => InsertionMode.InTable,
                    "template" when _templateModes.Count > 0 => _templateModes.Peek(),
                    "head" when !isLast => InsertionMode.InHead,
                    "body" => InsertionMode.InBody,
                    "frameset" => InsertionMode.InFrameset,
                    "html" => _head is null ? InsertionMode.BeforeHead : InsertionMode.AfterHead,
                    _ => null,
                };
            if (mode is null && !isLast)
                continue;
            _mode = mode ?? InsertionMode.InBody;
            return;
        }
    }

    // -------------------------------------------------------------------------
    // Formatting elements
    // -------------------------------------------------------------------------

    // Of elements that are quite the same, three are opened again at most, and of all together so many.
    private const int MaxFormatting = 42;
    private const int MaxListed = 2048;

    // What the copies of attributes may cost, in characters.
    private const int MinCopied = 1 << 20;
    private const int MaxCopiedPerCharacter = 8;
    private const int AttributeCost = 32;

    private void AddFormatting(HtmlElement element)
    {
        int same = 0,
            all = 0,
            first = _formatting.Count;
        for (int i = _formatting.Count - 1; i >= 0 && _formatting[i] is { } other; i--)
        {
            first = i;
            all++;
            if (IsSame(element, other) && ++same == 3)
                break;
        }

        if (same == 3 || all == MaxFormatting)
            _formatting.RemoveAt(first);
        _formatting.Add(element);
    }

    private static bool IsSame(HtmlElement one, HtmlElement other) =>
        one.LocalName == other.LocalName && one.HasSameAttributes(other);

    // Cells may leave marks behind that nothing takes away. The oldest are no longer of use.
    private void MarkFormatting()
    {
        if (_formatting.Count >= MaxListed)
            _formatting.RemoveRange(0, MaxListed / 2);
        _formatting.Add(null);
    }

    private void ClearFormatting()
    {
        int mark = _formatting.LastIndexOf(null);
        _formatting.RemoveRange(Math.Max(mark, 0), _formatting.Count - Math.Max(mark, 0));
    }

    private HtmlElement? FindFormatting(string name)
    {
        for (int i = _formatting.Count - 1; i >= 0 && _formatting[i] is { } element; i--)
        {
            if (element.LocalName == name)
                return element;
        }

        return null;
    }

    // Opens the formatting elements again that something else has closed.
    private void Reopen()
    {
        int at = _formatting.Count;
        while (at > 0 && _formatting[at - 1] is { } element && !_open.Contains(element))
            at--;
        for (; at < _formatting.Count; at++)
        {
            HtmlElement copy = Copy(_formatting[at]!);
            int count = _formatting.Count;
            Open(copy);
            if (_formatting.Count != count)
                return; // Making room at the greatest depth has cleared the list.
            _formatting[at] = copy;
        }
    }

    private HtmlElement Copy(HtmlElement element)
    {
        HtmlElement copy = NewElement(element.LocalName, element.Namespace);
        long limit = Math.Max(MinCopied, MaxCopiedPerCharacter * (long)(tokenizer?.Length ?? 0));
        foreach (HtmlAttribute attribute in element.Attributes)
        {
            _copied += AttributeCost + attribute.Name.Length + attribute.Value.Length;
            if (_copied > limit)
            {
                LimitsHit |= HtmlParseLimits.Attributes;
                break;
            }

            copy.SetAttribute(attribute.Name, attribute.Value);
        }

        return copy;
    }

    // The "adoption agency algorithm" (§13.2.6.4.7), for ends of formatting elements that are not nested as they should be.
    private void CloseFormatting(EndTagToken tag)
    {
        string name = tag.TagName;
        if (IsCurrent(name) && !_formatting.Contains(Current))
        {
            _open.RemoveAt(_open.Count - 1);
            return;
        }

        for (int round = 0; round < 8; round++)
        {
            if (FindFormatting(name) is not { } element)
            {
                CloseOther(tag);
                return;
            }

            int at = _open.LastIndexOf(element);
            if (at < 0)
            {
                _formatting.Remove(element);
                return;
            }

            if (!IsInScope(element))
                return;
            int block = _open.FindIndex(at + 1, IsSpecial);
            if (block < 0)
            {
                PopUntil(element);
                _formatting.Remove(element);
                return;
            }

            MoveOut(element, at, block);
        }
    }

    private void MoveOut(HtmlElement element, int at, int block)
    {
        HtmlElement furthest = _open[block],
            last = furthest;
        int mark = _formatting.LastIndexOf(element),
            i = block - 1;
        for (int step = 1; i > at; step++, i--)
        {
            HtmlElement node = _open[i];
            int listed = _formatting.LastIndexOf(node);
            if (step > 3 && listed >= 0)
            {
                _formatting.RemoveAt(listed);
                mark -= listed < mark ? 1 : 0;
                listed = -1;
            }

            if (listed < 0)
            {
                _open.RemoveAt(i);
                continue;
            }

            HtmlElement inner = Copy(node);
            _open[i] = _formatting[listed] = inner;
            if (last == furthest)
                mark = listed + 1;
            inner.AppendChild(Detach(last));
            last = inner;
        }

        InsertNode(Detach(last), _open[at - 1]);
        HtmlElement copy = Copy(element);
        while (furthest.FirstChild is { } child)
            copy.AppendChild(child);
        furthest.AppendChild(copy);

        int old = _formatting.LastIndexOf(element);
        _formatting.Insert(mark, copy);
        _formatting.RemoveAt(old < mark ? old : old + 1);
        _open.RemoveAt(at);
        _open.Insert(_open.LastIndexOf(furthest) + 1, copy);
    }

    private static HtmlNode Detach(HtmlNode node)
    {
        node.ParentNode?.RemoveChild(node);
        return node;
    }

    private static bool IsSpecial(HtmlElement element) =>
        element.Namespace switch
        {
            HtmlNamespace.Svg => element.LocalName is "foreignobject" or "desc" or "title",
            HtmlNamespace.MathMl => element.LocalName is "mi" or "mo" or "mn" or "ms" or "mtext" or "annotation-xml",
            _ => s_special.Contains(element.LocalName),
        };

    private static readonly HashSet<string> s_special =
    [
        .. (
            "address applet area article aside base basefont bgsound blockquote body br button caption center col colgroup dd "
            + "details dir div dl dt embed fieldset figcaption figure footer form frame frameset h1 h2 h3 h4 h5 h6 head header "
            + "hgroup hr html iframe img input keygen li link listing main marquee menu meta nav noembed noframes noscript "
            + "object ol p param plaintext pre script search section select source style summary table tbody td template "
            + "textarea tfoot th thead title tr track ul wbr xmp"
        ).Split(' '),
    ];
}
