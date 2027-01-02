using System.Text;
using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>A position in the document's text: before the character at an offset of a text node's data.</summary>
internal readonly record struct TextPoint(HtmlTextNode Node, int Offset);

/// <summary>
/// The page's text selection (D11, UX-5): two ends over the document that a script's changes move as they move those of a
/// DOM range, so it survives restyles, new layouts, new texts and removed elements. The copied text is read from the DOM in
/// document order, white space collapsed as it is rendered, with a line break between blocks; text under
/// <c>user-select: none</c> is skipped.
/// </summary>
internal sealed class TextSelection(HtmlDocument document, StyleEngine styles, bool scripting)
{
    private Dictionary<HtmlTextNode, int>? _order;
    private HtmlTextNode? _lastText;

    private TextAnchor? _anchor;
    private TextAnchor? _focus;

    // What the click that began the selection took, and which of a double or triple click it was: extending keeps the one
    // whole and goes by characters, words or paragraphs after the other.
    private TextAnchor? _first;
    private TextAnchor? _last;
    private int _clicks;

    // What Ctrl+A selected, whatever becomes of its content.
    private HtmlElement? _all;

    // Runs when the selection has other ends, but not when nodes that leave the document or are joined move them.
    internal Action? Moved { get; init; }

    private (TextAnchor? Anchor, TextAnchor? Focus, HtmlElement? All) _told;

    internal bool IsStarted => _all is not null || _first is not null;

    // As a script sees them; null once what Ctrl+A selected is gone.
    internal (TextAnchor Anchor, TextAnchor Focus)? Ends =>
        _all is { } all
            ? DomBindings.IsInPage(all)
                ? (new TextAnchor(all, -1), new TextAnchor(all, -1, all.LastChild))
                : null
            : _anchor is { } anchor && _focus is { } focus
                ? (anchor, focus)
                : null;

    // The user goes on from there by characters.
    internal void Select(TextAnchor anchor, TextAnchor focus)
    {
        Forget();
        _first = _last = _anchor = anchor;
        _focus = focus;
        Tell();
    }

    private void Tell()
    {
        (TextAnchor?, TextAnchor?, HtmlElement?) now = (_anchor, _focus, _all);
        if (now == _told)
            return;
        _told = now;
        Moved?.Invoke();
    }

    internal bool IsEmpty => Range() is not { } range || range.Start == range.End;

    // A click selects nothing yet, a double click the word and a triple click the paragraph.
    internal void Begin(TextPlace place, int clicks)
    {
        Forget();
        if (Resolve(place.At) is { } at)
        {
            _clicks = clicks;
            (_first, _last) = Around(place, at) is var (start, end)
                ? (TextAnchor.Of(start), TextAnchor.Of(end))
                : (place.At, place.At);
            (_anchor, _focus) = (_first, _last);
        }
        Tell();
    }

    // Goes on to another place, from the far edge of what the selection began with.
    internal void Extend(TextPlace place)
    {
        // The frame can still show text that a script has removed since.
        if (Resolve(place.At) is not { } to)
            return;
        if (_all is { } all && Within(all) is { } whole)
        {
            Forget();
            _first = _last = TextAnchor.Of(whole.Start);
        }
        if (
            _first is not { } begun
            || _last is not { } ended
            || Resolve(begun) is not { } first
            || Resolve(ended) is not { } last
        )
        {
            Begin(place, clicks: 1);
            return;
        }
        (TextPoint Start, TextPoint End)? unit = Around(place, to);
        if (Compare(to, first) < 0)
            (_anchor, _focus) = (_last, unit is { } before ? TextAnchor.Of(before.Start) : place.At);
        else if (Compare(unit?.End ?? to, last) < 0)
            (_anchor, _focus) = (_first, _last);
        else
            (_anchor, _focus) = (_first, unit is { } after ? TextAnchor.Of(after.End) : place.At);
        Tell();
    }

    internal void SelectAll(HtmlElement root)
    {
        Forget();
        _all = root;
        Tell();
    }

    internal void Clear()
    {
        Forget();
        Tell();
    }

    private void Forget()
    {
        _anchor = _focus = _first = _last = null;
        _all = null;
        _clicks = 1;
    }

    // The document changed shape: text nodes were added or removed.
    internal void Invalidate() => _order = null;

    // A script gave a text other characters: an end inside it goes to its start.
    internal void TextChanged(HtmlTextNode text, TextEdit? edit)
    {
        // What was told moves with the ends, so that they count as changed from where they stand.
        (TextAnchor?, TextAnchor?, HtmlElement?) told = _told;
        Move(end => AfterChange(end, text, edit));
        _told = told;
        Tell();
    }

    // The standard's "replace data": an end among the characters that went stands where they began.
    internal static TextAnchor AfterChange(TextAnchor end, HtmlTextNode text, TextEdit? edit)
    {
        (int from, int removed, int added) = edit ?? new TextEdit(0, int.MaxValue, 0);
        return !ReferenceEquals(end.Node, text) || end.Offset <= from ? end
            : end.Offset - from <= removed ? end with { Offset = from }
            : end with { Offset = end.Offset - removed + added };
    }

    // A text takes the characters of the one after it behind a length of others: an end in that one or between the two goes
    // along.
    internal void TextJoined(HtmlTextNode text, int length, HtmlTextNode next) => Move(end => AfterJoin(end, text, length, next));

    internal static TextAnchor AfterJoin(TextAnchor end, HtmlTextNode text, int length, HtmlTextNode next) =>
        ReferenceEquals(end.Node, next) ? new TextAnchor(text, length + end.Offset)
        : ReferenceEquals(end.Previous, text) ? new TextAnchor(text, length)
        : end;

    // A node left a parent, where it stood after a sibling, or first.
    internal void NodeRemoved(HtmlNode parent, HtmlNode? previous)
    {
        Invalidate();
        Move(end => end.AfterRemoval(parent, previous));
    }

    private void Move(Func<TextAnchor, TextAnchor> moved)
    {
        if (_first is { } first)
            _first = moved(first);
        if (_last is { } last)
            _last = moved(last);
        if (_anchor is { } anchor)
            _anchor = moved(anchor);
        if (_focus is { } focus)
            _focus = moved(focus);
        _told = (_anchor, _focus, _all);
    }

    internal (TextPoint Start, TextPoint End)? Range()
    {
        if (_all is { } all)
            return Within(all) is { } whole && Order().ContainsKey(whole.Start.Node) && Order().ContainsKey(whole.End.Node)
                ? whole
                : null;
        if (_anchor is not { } from || _focus is not { } to || Resolve(from) is not { } anchor || Resolve(to) is not { } focus)
            return null;
        return Compare(anchor, focus) <= 0 ? (anchor, focus) : (focus, anchor);
    }

    // The place in a text that an end stands for: among nodes, the start of the next text of the document or else the end of
    // its last one. Null once its node is out of the document.
    internal TextPoint? Resolve(TextAnchor end, ISelectorMeter? meter = null)
    {
        Dictionary<HtmlTextNode, int> order = Order();
        if (end.Node is HtmlTextNode own)
            return order.ContainsKey(own) ? new TextPoint(own, Math.Min(end.Offset, own.Text.Length)) : null;
        if (!DomBindings.IsInPage(end.Node))
            return null;
        HtmlNode? node = end.Previous is { } previous
            ? Past(previous, null)
            : FlatTree.FirstChild(end.Node) ?? Past(end.Node, null);
        for (; node is not null; node = FlatTree.FirstChild(node) ?? Past(node, null))
        {
            meter?.Step(1);
            if (node is HtmlTextNode next && order.ContainsKey(next))
                return new TextPoint(next, 0);
        }
        return _lastText is { } last ? new TextPoint(last, last.Text.Length) : null;
    }

    // Where in a run the character starts whose near edge is the nearest one to a point, or the run's length for its end.
    internal static int UnitAt(TextRunItem run, float x) =>
        UnitAt(run.Text.AsMemory(), run.Advances, 0, run.X, RunPlaces.Of(run).Across(x));

    // The text's advances start at an index of the list, and x is that of the walk along the run (RunPlaces).
    internal static int UnitAt(ReadOnlyMemory<char> text, IReadOnlyList<float> advances, int from, float left, float x)
    {
        foreach ((int start, float? width) in Widths(text, advances, from))
        {
            if (width is not { } share)
                continue;
            if (x < left + share / 2)
                return start;
            left += share;
        }
        return text.Length;
    }

    // Where each character of a run starts in its text and its part of the run's width, null for one without a glyph. Letters
    // drawn in one glyph, whose whole width is the last one's, share it evenly.
    internal static IEnumerable<(int Start, float? Width)> Widths(
        ReadOnlyMemory<char> text,
        IReadOnlyList<float> advances,
        int from
    )
    {
        for (int start = 0; start < text.Length; )
        {
            int end = start;
            int letters = 0;
            float width = 0;
            do
            {
                if (Characters.IsDrawn(text.Span[end]))
                    letters++;
                for (int next = end + Characters.LengthAt(text.Span, end); end < next; end++)
                    width += advances[from + end];
            } while (width == 0 && letters > 0 && end < text.Length);

            float share = width / Math.Max(1, letters);
            for (; start < end; start += Characters.LengthAt(text.Span, start))
                yield return (start, letters > 0 && !Characters.IsDrawn(text.Span[start]) ? null : share);
        }
    }

    // Out of the middle of a surrogate pair.
    internal static int CharacterStart(string text, int offset) =>
        offset > 0 && offset < text.Length && char.IsLowSurrogate(text[offset]) && char.IsHighSurrogate(text[offset - 1])
            ? offset - 1
            : offset;

    // What the clicks that began the selection take around a place: a word, a paragraph or, by user-select: all, an element.
    // Null for the place alone.
    private (TextPoint Start, TextPoint End)? Around(TextPlace place, TextPoint at)
    {
        if (!place.IsText)
            return null;
        (TextPoint Start, TextPoint End)? unit = _clicks switch
        {
            <= 1 => null,
            2 => Word(at, place.EndsLine),
            _ => Paragraph(at),
        };
        if (Whole(at) is not { } whole)
            return unit;
        return unit is var (start, end)
            ? (Compare(start, whole.Start) < 0 ? start : whole.Start, Compare(end, whole.End) > 0 ? end : whole.End)
            : whole;
    }

    // The outermost element that user-select: all makes one with a place (CSS UI 4 §6.1).
    private (TextPoint Start, TextPoint End)? Whole(TextPoint at)
    {
        HtmlElement? whole = null;
        for (HtmlElement? e = FlatTree.Parent(at.Node); e is not null; e = FlatTree.Parent(e))
        {
            string? value = styles.StyleOf(e)?.GetPropertyValue("user-select");
            if (value == "all")
                whole = e;
            else if (value != "auto")
                break;
        }
        return whole is null ? null : Within(whole);
    }

    // The word, white space or other character at a place of its paragraph, whatever inline elements it is in. At the end of
    // a line it is the word there; at the end of the paragraph nothing, unless the document's text ends with it.
    private (TextPoint Start, TextPoint End) Word(TextPoint at, bool endsLine)
    {
        (HtmlTextNode? Node, int Index)? next = NextCharacter(at);
        if (!endsLine && next is { } follows)
            return follows.Node is { } node ? WordAt(node, follows.Index) : (at, at);
        if (
            next is null
            && (
                !at.Node.Text.AsSpan(at.Offset).IsWhiteSpace()
                || FirstText(Past(at.Node, null), null, false, IsWritten) is not null
            )
        )
            return (at, at);
        for (HtmlNode? node = at.Node; node is HtmlTextNode text; node = Beside(node, back: true))
        {
            ReadOnlySpan<char> before = ReferenceEquals(text, at.Node) ? text.Text.AsSpan(0, at.Offset) : text.Text;
            int from = LineStart(text, before.Length);
            int last = from + before[from..].TrimEnd().Length - 1;
            if (last >= from)
                return WordAt(text, last);
            if (from > 0)
                break;
        }
        return (at, at);
    }

    // The character after a place in its paragraph; without a node where an image comes next; null at the paragraph's end,
    // which white space that is not shown can part from the place.
    private (HtmlTextNode? Node, int Index)? NextCharacter(TextPoint at)
    {
        (HtmlTextNode? Node, int Index)? next = null;
        int from = at.Offset;
        HtmlNode? node = at.Node;
        for (; node is HtmlTextNode text; node = Beside(node, back: false), from = 0)
        {
            bool collapses = Collapses(text);
            int end = LineEnd(text, from);
            for (int i = from; i < end; i++)
            {
                next ??= (text, i);
                if (!collapses || text.Text[i] is not (' ' or '\t' or '\n' or '\r' or '\f'))
                    return next;
            }
            if (end < text.Text.Length)
                return null;
        }
        return node is null ? null : next ?? (null, 0);
    }

    private readonly record struct Piece(HtmlTextNode Node, int From, int To)
    {
        internal int Length => To - From;
    }

    // The word at a character, with its parts in the texts beside.
    private (TextPoint Start, TextPoint End) WordAt(HtmlTextNode node, int index)
    {
        string text = node.Text;
        bool space = IsSpace(text[index]);
        int from = index;
        while (from > 0 && IsSpace(text[from - 1]) == space)
            from--;
        int to = index + 1;
        while (to < text.Length && IsSpace(text[to]) == space)
            to++;
        List<Piece> before = from == 0 ? PiecesBeside(node, space, back: true) : [];
        List<Piece> after = to == text.Length ? PiecesBeside(node, space, back: false) : [];
        if (before.Count == 0 && after.Count == 0)
        {
            (int first, int last, _) = WordScan.Around(text, index);
            return (new TextPoint(node, first), new TextPoint(node, last));
        }
        before.Reverse();
        List<Piece> pieces = [.. before, new Piece(node, from, to), .. after];
        var joined = new StringBuilder();
        foreach (Piece piece in pieces)
        {
            if (ReferenceEquals(piece.Node, node))
                index += joined.Length - from;
            joined.Append(piece.Node.Text, piece.From, piece.Length);
        }
        (int start, int end, _) = WordScan.Around(joined.ToString(), index);
        TextPoint? begins = null;
        foreach (Piece piece in pieces)
        {
            if (begins is null && start < piece.Length)
                begins = new TextPoint(piece.Node, piece.From + start);
            if (begins is { } found && end <= piece.Length)
                return (found, new TextPoint(piece.Node, piece.From + end));
            start -= piece.Length;
            end -= piece.Length;
        }
        throw new InvalidOperationException("A word ends in one of its texts.");
    }

    // The parts of the texts beside one that go on with its white space or with what is none, the nearest first.
    private List<Piece> PiecesBeside(HtmlTextNode node, bool space, bool back)
    {
        List<Piece> pieces = [];
        for (HtmlNode? next = Beside(node, back); next is HtmlTextNode other; next = Beside(next, back))
        {
            string text = other.Text;
            int length = 0;
            while (length < text.Length && IsSpace(text[back ? text.Length - 1 - length : length]) == space)
                length++;
            if (length > 0)
                pieces.Add(back ? new Piece(other, text.Length - length, text.Length) : new Piece(other, 0, length));
            if (length < text.Length)
                break;
        }
        return pieces;
    }

    // As words are divided (WordScan).
    private static bool IsSpace(char c) => c != '\u202F' && char.IsWhiteSpace(c);

    // The paragraph around a place: up to the nearest br, preserved line break or edge of a box that is no part of a line. It
    // ends where the next text begins, so that it stays whole when a script changes its own.
    private (TextPoint Start, TextPoint End) Paragraph(TextPoint at)
    {
        TextPoint start = at;
        for (HtmlNode? node = at.Node; node is not null; node = Beside(node, back: true))
        {
            if (node is not HtmlTextNode text)
                continue;
            int from = LineStart(text, ReferenceEquals(text, at.Node) ? at.Offset : text.Text.Length);
            start = new TextPoint(text, from);
            if (from > 0)
                break;
        }
        TextPoint end = at;
        for (HtmlNode? node = at.Node; node is not null; node = Beside(node, back: false))
        {
            if (node is not HtmlTextNode text)
                continue;
            int to = LineEnd(text, ReferenceEquals(text, at.Node) ? at.Offset : 0);
            end = new TextPoint(text, to);
            if (to < text.Text.Length)
                return (start, end);
        }
        return (start, FirstText(Past(end.Node, null), null, false, IsWritten) is { } next ? new TextPoint(next, 0) : end);
    }

    // Where the line that a place in a text is on starts and ends, by its preserved line breaks.
    private int LineStart(HtmlTextNode text, int at) =>
        KeepsLines(text) ? text.Text.AsSpan(0, at).LastIndexOfAny('\n', '\r') + 1 : 0;

    private int LineEnd(HtmlTextNode text, int at) =>
        KeepsLines(text) && text.Text.AsSpan(at).IndexOfAny('\n', '\r') is >= 0 and var length ? at + length : text.Text.Length;

    // The next text of a paragraph after or before a node of it, or an image or a field; null at the paragraph's end.
    private HtmlNode? Beside(HtmlNode node, bool back)
    {
        HtmlNode at = node;
        while (true)
        {
            HtmlNode? next = back ? FlatTree.PreviousSibling(at) : FlatTree.NextSibling(at);
            if (next is null)
            {
                if (FlatTree.Parent(at) is not { } holder || !IsInLine(holder))
                    return null;
                at = holder;
                continue;
            }
            while (true)
            {
                at = next;
                if (at is HtmlTextNode)
                    return at;
                if (at is not HtmlElement element || !IsLaidOut(element))
                    break;
                if (element.LocalName == "br" || !IsInLine(element))
                    return null;
                if (IsReplaced(element))
                    return element;
                next = back ? FlatTree.LastChild(element) : FlatTree.FirstChild(element);
                if (next is null)
                    break;
            }
        }
    }

    // Whether an element's content is part of the line it is in; the items of an inline flex container are not.
    private bool IsInLine(HtmlElement element) =>
        styles.StyleOf(element) is { } style && style.GetPropertyValue("display") != "none" && IsInline(style);

    private bool KeepsLines(HtmlTextNode node) =>
        FlatTree.Parent(node) is { } parent && styles.StyleOf(parent)?.KeepsNewlines() == true;

    // The first and last selectable text positions inside an element.
    private (TextPoint Start, TextPoint End)? Within(HtmlElement element) =>
        FirstText(element, element, false, IsSelected) is { } first && FirstText(element, element, true, IsSelected) is { } last
            ? (new TextPoint(first, 0), new TextPoint(last, last.Text.Length))
            : null;

    private bool IsSelected(HtmlTextNode text) => text.Text.Length > 0 && IsSelectable(text);

    private static bool IsWritten(HtmlTextNode text) => !string.IsNullOrWhiteSpace(text.Text);

    // The first of the texts shown from a node on that counts, in document order or back from it, in a root or to the
    // document's end.
    private HtmlTextNode? FirstText(HtmlNode? node, HtmlNode? root, bool back, Func<HtmlTextNode, bool> counts)
    {
        while (node is not null)
        {
            HtmlNode? inner = null;
            if (node is HtmlTextNode text)
            {
                if (counts(text) && IsVisible(text) && !Hidden(text))
                    return text;
            }
            else if (node is HtmlElement element && IsLaidOut(element) && !IsReplaced(element))
                inner = back ? FlatTree.LastChild(element) : FlatTree.FirstChild(element);
            node = inner ?? Past(node, root, back);
        }
        return null;
    }

    // The next node in document order, or back, that is not inside a node.
    private static HtmlNode? Past(HtmlNode node, HtmlNode? root, bool back = false)
    {
        for (HtmlNode? at = node; at is not null && !ReferenceEquals(at, root); at = FlatTree.Parent(at))
            if ((back ? FlatTree.PreviousSibling(at) : FlatTree.NextSibling(at)) is { } beside)
                return beside;
        return null;
    }

    private bool IsLaidOut(HtmlElement element) =>
        styles.StyleOf(element) is { } style && style.GetPropertyValue("display") != "none" && !Hidden(element);

    private bool IsReplaced(HtmlElement element) => ReplacedLayout.KindOf(element, scripting) != ReplacedKind.None;

    // The selection as plain text: rendered white space, a line break between blocks and at br.
    // For a script without what stands in shadow trees, which may be closed to it.
    internal string Text(bool forScript = false)
    {
        if (Range() is not ({ } start, { } end) || start == end)
            return "";
        var text = new StringBuilder();
        Walk(document, start, end, new Collector(text, FollowsText(start)) { IsForScript = forScript }, depth: 0);
        return text.ToString().TrimEnd('\n');
    }

    // Whether something else than white space is right before a place in its line, so that white space there shows.
    private bool FollowsText(TextPoint at)
    {
        HtmlNode? node = at.Node;
        for (; node is HtmlTextNode text; node = Beside(node, back: true))
        {
            int to = ReferenceEquals(text, at.Node) ? at.Offset : text.Text.Length;
            int from = LineStart(text, to);
            if (to > from)
                return !char.IsWhiteSpace(text.Text[to - 1]);
            if (from > 0)
                return false;
        }
        return node is not null;
    }

    // By document order, not by meeting the end points: either may be in text that is not shown now.
    private void Walk(HtmlNode parent, TextPoint start, TextPoint end, Collector state, int depth)
    {
        // Nothing deeper is laid out.
        if (depth > WebLimits.MaxTreeDepth)
            return;
        Dictionary<HtmlTextNode, int> order = Order();
        for (HtmlNode? node = FlatTree.FirstChild(parent); node is not null; node = FlatTree.NextSibling(node))
        {
            switch (node)
            {
                case HtmlTextNode text:
                    if (!order.TryGetValue(text, out int at))
                        break;
                    if (at > order[end.Node])
                    {
                        state.Done = true;
                        return;
                    }
                    int from = ReferenceEquals(text, start.Node) ? start.Offset : 0;
                    int to = ReferenceEquals(text, end.Node) ? end.Offset : text.Text.Length;
                    if (
                        at >= order[start.Node]
                        && to > from
                        && !(state.IsForScript && IsInShadowTree(text))
                        && IsSelectable(text)
                        && IsVisible(text)
                        && !Hidden(text)
                    )
                        state.Add(text.Text.AsSpan(from, to - from), Collapses(text));
                    if (ReferenceEquals(text, end.Node))
                    {
                        state.Done = true;
                        return;
                    }
                    break;
                case HtmlElement element:
                    if (!IsLaidOut(element) || IsReplaced(element) || styles.StyleOf(element) is not { } style)
                        break;
                    bool block = !IsInline(style);
                    if (block || element.LocalName == "br")
                        state.Break();
                    Walk(element, start, end, state, depth + 1);
                    if (state.Done)
                        return;
                    if (block)
                        state.Break();
                    break;
            }
        }
    }

    internal static bool IsInShadowTree(HtmlNode node) =>
        node.OwnerDocument is { HasShadowTrees: true } && DomBindings.RootOf(node) is HtmlShadowRoot;

    // A closed details element shows its first summary alone.
    private static bool Hidden(HtmlNode node) =>
        node.ParentNode is HtmlElement { LocalName: "details" } details
        && !details.HasAttribute("open")
        && !(
            node is HtmlElement { LocalName: "summary" } && details.Children.FirstOrDefault(c => c.LocalName == "summary") == node
        );

    private bool IsVisible(HtmlTextNode text) =>
        FlatTree.Parent(text) is not { } parent || styles.StyleOf(parent)?.IsVisible() == true;

    private bool Collapses(HtmlTextNode node) =>
        FlatTree.Parent(node) is not { } parent || styles.StyleOf(parent)?.CollapsesSpaces() != false;

    private static bool IsInline(ComputedStyle style) =>
        style.GetPropertyValue("display") is var display
        && (display.StartsWith("inline", StringComparison.Ordinal) || display is "contents" or "ruby" or "ruby-text" or "none");

    // user-select is not inherited, but auto under none is none (CSS UI 4 §6.1): the nearest value that is not auto
    // decides.
    internal bool IsSelectable(HtmlNode node)
    {
        for (
            HtmlElement? element = node as HtmlElement ?? FlatTree.Parent(node);
            element is not null;
            element = FlatTree.Parent(element)
        )
        {
            switch (styles.StyleOf(element)?.GetPropertyValue("user-select"))
            {
                case null:
                    return false;
                case "none":
                    return false;
                case "text" or "all" or "contain":
                    return true;
            }
        }
        return true;
    }

    private int Compare(TextPoint a, TextPoint b)
    {
        Dictionary<HtmlTextNode, int> order = Order();
        int byNode = order.GetValueOrDefault(a.Node, -1).CompareTo(order.GetValueOrDefault(b.Node, -1));
        return byNode != 0 ? byNode : a.Offset.CompareTo(b.Offset);
    }

    internal Dictionary<HtmlTextNode, int> Order()
    {
        if (_order is not null)
            return _order;
        _order = new Dictionary<HtmlTextNode, int>(ReferenceEqualityComparer.Instance);
        _lastText = null;
        foreach (HtmlTextNode node in TextNodes(document))
        {
            _order[node] = _order.Count;
            _lastText = node;
        }
        return _order;
    }

    private static IEnumerable<HtmlTextNode> TextNodes(HtmlDocument document) =>
        document.DocumentElement is { } root ? FlatTree.Descendants(root).OfType<HtmlTextNode>() : [];

    // The frame with the selection drawn: a highlight under each selected part of a run, and that part in the
    // ::selection colour when it sets one.
    internal DisplayList Paint(DisplayList frame, DisplayColor defaultColour)
    {
        if (Range() is not ({ } start, { } end) || start == end)
            return frame;
        Dictionary<HtmlTextNode, int> order = Order();
        int first = order[start.Node];
        int last = order[end.Node];
        return frame.Rewrite(item =>
        {
            if (
                item is not TextRunItem { Node: { } node, Offsets: { } offsets, Element: { } element } run
                || !order.TryGetValue(node, out int at)
                || at < first
                || at > last
                || !IsSelectable(node)
            )
                return null;
            int low = at == first ? start.Offset : 0;
            int high = at == last ? end.Offset : int.MaxValue;
            int a = 0;
            while (a < offsets.Length && offsets[a] < low)
                a++;
            int b = a;
            while (b < offsets.Length && offsets[b] < high)
                b++;
            if (a == b)
                return null;
            ComputedStyle selection = styles.GetComputedStyle(element, "::selection");
            DisplayColor background = selection.Color(PaintStyles.BackgroundColor);
            if (background.IsTransparent)
                background = defaultColour;
            // Without a colour of its own, selected text keeps what a highlight gave it.
            DisplayColor colour =
                styles.StyleOf(element) is { } own && own.Color == selection.Color ? run.Color : DisplayColor.Of(selection.Color);
            return TextHighlight.Draw(run, element, [new HighlightPart(a, b, background, colour)]);
        });
    }

    // Text collapsed as it renders: runs of white space are one space, none at the start of a line or after another.
    private sealed class Collector(StringBuilder text, bool followsText)
    {
        internal bool Done { get; set; }

        internal bool IsForScript { get; init; }

        internal void Add(ReadOnlySpan<char> part, bool collapse)
        {
            foreach (char c in part)
            {
                if (collapse && c is ' ' or '\t' or '\n' or '\r' or '\f')
                {
                    if (text.Length > 0 ? text[^1] is not (' ' or '\n') : followsText)
                        text.Append(' ');
                    continue;
                }
                text.Append(c);
            }
        }

        internal void Break()
        {
            while (text.Length > 0 && text[^1] == ' ')
                text.Length--;
            if (text.Length > 0 && text[^1] != '\n')
                text.Append('\n');
        }
    }
}

/// <summary>The part of a text that others took the place of: where it began, how long it was and how long they are.</summary>
internal readonly record struct TextEdit(int From, int Removed, int Added);
