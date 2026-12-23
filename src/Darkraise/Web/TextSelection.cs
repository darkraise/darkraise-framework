using System.Text;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web;

/// <summary>A position in the document's text: before the character at an offset of a text node's data.</summary>
internal readonly record struct TextPoint(HtmlTextNode Node, int Offset);

/// <summary>
/// The page's text selection (D11, UX-5): an anchor and a focus over DOM text positions, so it survives restyles and
/// new layouts. Points come from the painted text runs; the copied text is read from the DOM in document order, white
/// space collapsed as it is rendered, with a line break between blocks; text under <c>user-select: none</c> is skipped.
/// </summary>
internal sealed class TextSelection(HtmlDocument document, StyleEngine styles)
{
    private Dictionary<HtmlTextNode, int>? _order;

    internal TextPoint? Anchor { get; private set; }

    internal TextPoint? Focus { get; private set; }

    internal bool IsEmpty => Range() is not { } range || range.Start == range.End;

    internal void Set(TextPoint? anchor, TextPoint? focus)
    {
        Anchor = anchor;
        Focus = focus;
    }

    internal void Clear() => Set(null, null);

    // The document changed shape: text nodes were added or removed.
    internal void Invalidate() => _order = null;

    internal (TextPoint Start, TextPoint End)? Range()
    {
        if (Anchor is not { } anchor || Focus is not { } focus)
            return null;
        if (!Order().ContainsKey(anchor.Node) || !Order().ContainsKey(focus.Node))
            return null;
        return Compare(anchor, focus) <= 0 ? (anchor, focus) : (focus, anchor);
    }

    // The nearest selectable text position to a point of the frame: the run under it, else the nearest on its line,
    // else the nearest line.
    internal TextPoint? PointAt(DisplayList frame, float x, float y)
    {
        TextRunItem? best = null;
        (float Dy, float Dx) bestDistance = (float.MaxValue, float.MaxValue);
        foreach (DisplayItem item in frame.Items)
        {
            if (item is not TextRunItem { Node: { } node, Offsets: { Length: > 0 } } run || !IsSelectable(node))
                continue;
            float right = run.X + run.Width;
            float dy =
                y < run.LineTop ? run.LineTop - y
                : y >= run.LineBottom ? y - run.LineBottom
                : 0;
            float dx =
                x < run.X ? run.X - x
                : x > right ? x - right
                : 0;
            if (dy < bestDistance.Dy || (dy == bestDistance.Dy && dx < bestDistance.Dx))
            {
                best = run;
                bestDistance = (dy, dx);
            }
        }
        if (best is null)
            return null;
        int[] offsets = best.Offsets!;
        int unit = UnitAt(best, x);
        if (unit < offsets.Length)
            return new TextPoint(best.Node!, offsets[unit]);
        // The run's last unit may show several of the text's: a letter that lost its accent in capitals.
        string text = best.Node!.Text;
        int last = offsets[^1];
        return new TextPoint(best.Node!, last < text.Length ? last + Characters.LengthAt(text, last) : text.Length);
    }

    // Where in a run the character starts whose near edge is the nearest one to a point, or the run's length for its end.
    internal static int UnitAt(TextRunItem run, float x)
    {
        float left = run.X;
        foreach ((int start, float? width) in Widths(run))
        {
            if (width is not { } share)
                continue;
            if (x < left + share / 2)
                return start;
            left += share;
        }
        return run.Text.Length;
    }

    // Where in a run a character begins, or for the run's length where the last one ends.
    private static float EdgeOf(TextRunItem run, int unit)
    {
        float left = run.X;
        foreach ((int start, float? width) in Widths(run))
        {
            if (start >= unit)
                break;
            left += width ?? 0;
        }
        return left;
    }

    // Where each character of a run starts in its text and its part of the run's width, null for one without a glyph. Letters
    // drawn in one glyph, whose whole width is the last one's, share it evenly.
    private static IEnumerable<(int Start, float? Width)> Widths(TextRunItem run)
    {
        string text = run.Text;
        for (int start = 0; start < text.Length; )
        {
            int end = start;
            int letters = 0;
            float width = 0;
            do
            {
                if (Characters.IsDrawn(text[end]))
                    letters++;
                for (int next = end + Characters.LengthAt(text, end); end < next; end++)
                    width += run.Advances[end];
            } while (width == 0 && letters > 0 && end < text.Length);

            float share = width / Math.Max(1, letters);
            for (; start < end; start += Characters.LengthAt(text, start))
                yield return (start, letters > 0 && !Characters.IsDrawn(text[start]) ? null : share);
        }
    }

    // Out of the middle of a surrogate pair.
    internal static int CharacterStart(string text, int offset) =>
        offset > 0 && offset < text.Length && char.IsLowSurrogate(text[offset]) && char.IsHighSurrogate(text[offset - 1])
            ? offset - 1
            : offset;

    // The word around a position, a run of white space, or one other character.
    internal static (TextPoint Start, TextPoint End) Word(TextPoint point)
    {
        string text = point.Node.Text;
        if (text.Length == 0)
            return (point, point);
        int at = Math.Clamp(point.Offset, 0, text.Length);
        (int start, int end, bool isWord) = WordScan.Around(text, Math.Min(at, text.Length - 1));
        // Right behind a word, the word.
        if (!isWord && start == at && at > 0 && WordScan.Around(text, at - 1) is (var from, var to, true))
            (start, end) = (from, to);
        return (point with { Offset = start }, point with { Offset = end });
    }

    // The text of the nearest block around a position.
    internal (TextPoint Start, TextPoint End)? Block(TextPoint point)
    {
        HtmlElement? block = point.Node.ParentNode as HtmlElement;
        while (block is not null && styles.StyleOf(block) is { } style && IsInline(style))
            block = block.ParentNode as HtmlElement;
        return block is null ? null : Within(block);
    }

    // The first and last selectable text positions inside an element.
    internal (TextPoint Start, TextPoint End)? Within(HtmlElement element)
    {
        HtmlTextNode? first = null;
        HtmlTextNode? last = null;
        foreach (HtmlTextNode node in TextNodes(element))
        {
            if (node.Text.Length == 0 || !IsSelectable(node) || !IsShown(node))
                continue;
            first ??= node;
            last = node;
        }
        return first is null ? null : (new TextPoint(first, 0), new TextPoint(last!, last!.Text.Length));
    }

    // The selection as plain text: rendered white space, a line break between blocks and at br.
    internal string Text()
    {
        if (Range() is not ({ } start, { } end) || start == end)
            return "";
        var text = new StringBuilder();
        Walk(document, start, end, new Collector(text), depth: 0);
        return text.ToString().TrimEnd('\n');
    }

    // By document order, not by meeting the end points: either may be in text that is not shown now.
    private void Walk(HtmlNode parent, TextPoint start, TextPoint end, Collector state, int depth)
    {
        // Nothing deeper is laid out.
        if (depth > WebLimits.MaxTreeDepth)
            return;
        Dictionary<HtmlTextNode, int> order = Order();
        for (HtmlNode? node = parent.FirstChild; node is not null; node = node.NextSibling)
        {
            switch (node)
            {
                case HtmlTextNode text:
                    int at = order[text];
                    if (at > order[end.Node])
                    {
                        state.Done = true;
                        return;
                    }
                    int from = ReferenceEquals(text, start.Node) ? start.Offset : 0;
                    int to = ReferenceEquals(text, end.Node) ? end.Offset : text.Text.Length;
                    if (at >= order[start.Node] && to > from && IsSelectable(text) && IsVisible(text) && !Hidden(text))
                        state.Add(text.Text.AsSpan(from, to - from), Collapses(text));
                    if (ReferenceEquals(text, end.Node))
                    {
                        state.Done = true;
                        return;
                    }
                    break;
                case HtmlElement element:
                    if (
                        styles.StyleOf(element) is not { } style
                        || style.GetPropertyValue("display") == "none"
                        || Hidden(element)
                        || ReplacedLayout.KindOf(element, scripting: false) != ReplacedKind.None
                    )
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

    // A closed details element shows its first summary alone.
    private static bool Hidden(HtmlNode node) =>
        node.ParentNode is HtmlElement { LocalName: "details" } details
        && !details.HasAttribute("open")
        && !(
            node is HtmlElement { LocalName: "summary" } && details.Children.FirstOrDefault(c => c.LocalName == "summary") == node
        );

    private bool IsVisible(HtmlTextNode text) =>
        text.ParentNode is not HtmlElement parent || styles.StyleOf(parent)?.IsVisible() == true;

    // Whether the page draws a text node as text: what Walk copies, asked for one node.
    private bool IsShown(HtmlTextNode text)
    {
        if (!IsVisible(text))
            return false;
        HtmlNode node = text;
        while (node.ParentNode is HtmlElement parent)
        {
            if (
                Hidden(node)
                || styles.StyleOf(parent)?.GetPropertyValue("display") is null or "none"
                || ReplacedLayout.KindOf(parent, scripting: false) != ReplacedKind.None
            )
                return false;
            node = parent;
        }
        return true;
    }

    private bool Collapses(HtmlTextNode node) =>
        node.ParentNode is not HtmlElement parent
        || styles.StyleOf(parent)?.GetPropertyValue("white-space") is null or "normal" or "nowrap" or "pre-line";

    private static bool IsInline(ComputedStyle style) =>
        style.GetPropertyValue("display") is var display
        && (display.StartsWith("inline", StringComparison.Ordinal) || display is "contents" or "ruby" or "none");

    // user-select is not inherited, but auto under none is none (CSS UI 4 §6.1): the nearest value that is not auto
    // decides.
    internal bool IsSelectable(HtmlTextNode node)
    {
        for (
            HtmlElement? element = node.ParentNode as HtmlElement;
            element is not null;
            element = element.ParentNode as HtmlElement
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

    internal int Compare(TextPoint a, TextPoint b)
    {
        Dictionary<HtmlTextNode, int> order = Order();
        int byNode = order[a.Node].CompareTo(order[b.Node]);
        return byNode != 0 ? byNode : a.Offset.CompareTo(b.Offset);
    }

    internal bool Contains(HtmlTextNode node) => Order().ContainsKey(node);

    private Dictionary<HtmlTextNode, int> Order()
    {
        if (_order is not null)
            return _order;
        _order = new Dictionary<HtmlTextNode, int>(ReferenceEqualityComparer.Instance);
        foreach (HtmlTextNode node in TextNodes(document))
            _order[node] = _order.Count;
        return _order;
    }

    internal static IEnumerable<HtmlTextNode> TextNodes(HtmlNode root)
    {
        var pending = new Stack<HtmlNode>();
        for (HtmlNode? child = root.LastChild; child is not null; child = child.PreviousSibling)
            pending.Push(child);
        while (pending.TryPop(out HtmlNode? node))
        {
            if (node is HtmlTextNode text)
                yield return text;
            for (HtmlNode? child = node.LastChild; child is not null; child = child.PreviousSibling)
                pending.Push(child);
        }
    }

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
            DisplayColor colour = DisplayColor.Of(selection.Color);
            float from = EdgeOf(run, a);
            float to = EdgeOf(run, b);
            var fill = new FillItem(
                element,
                new DisplayRect(from, run.LineTop, to - from, run.LineBottom - run.LineTop),
                default,
                background
            );
            if (colour == run.Color)
                return [fill, run];
            // An edge of the highlight can cut a glyph, and letters take their shapes from those beside them: the whole run is
            // drawn on both sides of an edge and cut off there.
            const float far = 100_000;
            var parts = new List<DisplayItem> { fill };
            if (a > 0)
                AddPart(run, from - far, from);
            AddPart(run.WithColor(colour), a > 0 ? from : from - far, b < offsets.Length ? to : to + far);
            if (b < offsets.Length)
                AddPart(run, to, to + far);
            return parts;

            void AddPart(TextRunItem shown, float left, float right)
            {
                var clip = new DisplayRect(left, run.LineTop - far, right - left, 2 * far);
                parts.Add(new PushClipItem(element, clip, default));
                parts.Add(shown);
                parts.Add(PopItem.Instance);
            }
        });
    }

    // Text collapsed as it renders: runs of white space are one space, none at the start of a line or after another.
    private sealed class Collector(StringBuilder text)
    {
        internal bool Done { get; set; }

        internal void Add(ReadOnlySpan<char> part, bool collapse)
        {
            foreach (char c in part)
            {
                if (collapse && c is ' ' or '\t' or '\n' or '\r' or '\f')
                {
                    if (text.Length > 0 && text[^1] is not (' ' or '\n'))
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
