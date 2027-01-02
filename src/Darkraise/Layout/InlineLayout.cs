using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;

namespace Darkraise.Layout;

/// <summary>
/// Inline layout (CSS 2.1 §9.4.2, §10.8; CSS Text 3 §4-7): breaks a block container's inline content into lines,
/// places text, inline boxes and atomic inlines on them, aligns them vertically and horizontally.
/// </summary>
internal static partial class InlineLayout
{
    internal const float Epsilon = 1f / 128;
    private const float TextRounding = 1f / 64;

    // What a line may be wider than its room, as in Chrome, and the error of a sum of floats.
    private const float Slack = TextRounding + 1f / 1024;

    // To whole units of 1/64 px, whatever a sum of advances is off by.
    internal static float RoundedUp(float width) => MathF.Ceiling(width / TextRounding - 1f / 64) * TextRounding;

    internal static InlineContent ContentOf(LayoutBox container, LayoutContext context)
    {
        if (container.Inline is null || container.InlinePass < context.Since)
        {
            container.Inline = InlineContent.Build(container, context);
            container.InlinePass = context.Pass;
        }
        return container.Inline;
    }

    // Lays out the container's lines in a content box this wide, and this high when definite; returns the content height.
    // A block inside an inline collapses its margins as a block-level child does: with the blocks beside it, and out of
    // the container (into top where it may, and pending, what is left at the end).
    internal static float Layout(
        LayoutBox container,
        float width,
        float? height,
        bool canCollapseTop,
        ref MarginSet top,
        out bool allThrough,
        out MarginSet pending,
        FloatSpace.Level? level,
        LayoutContext context
    )
    {
        var formatter = new Formatter(container, ContentOf(container, context), width, height, context) { Level = level };
        formatter.LayoutItems();
        if (level is not null)
            return formatter.LayoutLinesBesideFloats(level, out allThrough, out pending);
        return formatter.LayoutLines(canCollapseTop, ref top, out allThrough, out pending);
    }

    // The recursion into atomic inlines and blocks in inlines, apart from the sums, so that a deep tree's levels hold only
    // this frame.
    internal static (float Min, float Max) Intrinsic(LayoutBox container, LayoutContext context)
    {
        InlineContent content = ContentOf(container, context);
        List<(float Min, float Max)>? objects = null;
        for (int i = 0; i < content.Items.Count; i++)
            if (content.Items[i].Kind is InlineItemKind.Atomic or InlineItemKind.BlockInInline or InlineItemKind.Float)
                (objects ??= []).Add(BlockLayout.Intrinsic(content.Items[i].Box, context));
        return IntrinsicOf(container, content, objects, context);
    }

    // The widths without wraps and with every one, given those of the atomic inlines and blocks in order. As in Chrome, a
    // text that starts a line is there as wide as its widest word, and the boxes that end behind it stand behind that word.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (float Min, float Max) IntrinsicOf(
        LayoutBox container,
        InlineContent content,
        List<(float Min, float Max)>? objects,
        LayoutContext context
    )
    {
        var events = content.Events;
        context.Step(events.Length);
        ComputedStyle style = container.Style;
        float indent = Indent(style, null, isFirst: !container.FollowsBlock);
        float indentAfterBreak = Indent(style, null, isFirst: false, isAfterBreak: true);
        float indentWithin = Indent(style, null, isFirst: false);
        bool isFirst = true;
        int nextObject = 0;
        float min = 0;
        float max = 0;
        float line = indent;
        float piece = indent;
        float lineRounding = 0;
        float pieceRounding = 0;
        // The hanging white space at the end of the piece, which a break after it leaves out.
        float pieceTrailing = 0;
        bool lineStart = true;
        bool pieceStart = true;
        int textItem = -1;
        int styledItem = -1;
        bool anywhere = false;
        // Whether a text is there whose width is rounded up: in Chrome that of letters which stand upright is not.
        bool lineText = false;
        bool pieceText = false;
        // The text's widest word and the edges behind the text's start; whether the piece began in this text, at 0.
        float widest = 0;
        float textEdges = 0;
        bool isTextFirst = false;
        bool closed = false;
        var floats = new FloatWidths();
        byte[]? levels = content.Levels;
        int textLevel = 0;
        // Where levels differ, Chrome's widths count each part of a text, the first one and the hyphen too, but not one that is cut
        // off on its left: that is a difference of two places in the run, and no sum from its edge. The rounding is the one before
        // the hanging white space; the other two say where the piece's last character stands, and whether its first part is cut so.
        bool isMixed = levels is not null && content.HasLevelsApart(levels);
        float solidRounding = 0;
        int solidEnd = -1;
        bool isCut = false;
        for (int ev = 0; ev < events.Length; ev++)
        {
            (int itemIndex, int c) = events[ev];
            InlineItem item = content.Items[itemIndex];
            float edges;
            closed &= item.Kind == InlineItemKind.Close;
            if (item.Kind == InlineItemKind.OutOfFlow)
            {
                widest = 0;
                continue;
            }
            if (item.Kind == InlineItemKind.Float)
            {
                widest = 0;
                (float floatMin, float floatMax) = objects![nextObject++];
                Raise(ref min, floatMin);
                floats.Add(item.Box, floatMax);
                continue;
            }
            if (c < 0)
            {
                edges = EdgeOf(item);
                line += edges;
                piece += edges;
                textEdges += edges;
                if (item.Kind == InlineItemKind.Close && !closed && content.ClosesBeforeSpace(itemIndex))
                {
                    closed = true;
                    edges = EdgesBehind(content, ev, content.LineEnd(ev, spills: true));
                    Raise(ref min, piece + pieceRounding - pieceTrailing + PartsOf() + edges);
                    piece = indentWithin - edges;
                    pieceTrailing = pieceRounding = widest = 0;
                    pieceText = false;
                    solidEnd = -1;
                    pieceStart = true;
                    isTextFirst = piece == 0;
                }
                continue;
            }
            CharFlags flags = content.Flags[c];
            LineBreakKind kind = content.Breaks[c];
            bool isGone = content.IsGone(c);
            if (isGone && kind != LineBreakKind.Mandatory || flags == CharFlags.CollapsibleSpace && lineStart)
                continue;
            // FindEnd takes up to 1/64 px for each text fragment after a line's first, and the widths made of these sums are
            // truncated to layout units: rounded up here, a box at its max-content width keeps its line.
            float added = 0;
            if (
                levels is not null
                && item.Kind == InlineItemKind.Text
                && levels[c] != textLevel
                && (flags == CharFlags.Tab || content.Advance[c] > 0)
            )
            {
                // So is each part of one level of a text; the first part of a text is counted below.
                textLevel = levels[c];
                if (itemIndex == textItem)
                {
                    lineRounding += lineText ? TextRounding : 0;
                    pieceRounding += pieceText ? TextRounding : 0;
                    lineText = pieceText = !content.IsUpright(c);
                    widest = textEdges = 0;
                    isTextFirst = piece == 0;
                }
            }
            if (item.Kind == InlineItemKind.Text && itemIndex != textItem)
            {
                textItem = itemIndex;
                if (lineText)
                    lineRounding += TextRounding;
                // In a line of several levels PartsOf takes off what hanging white space added.
                added = pieceText && !isMixed ? TextRounding : 0;
                pieceRounding += pieceText ? TextRounding : 0;
                lineText = pieceText = !content.IsUpright(c);
                widest = textEdges = 0;
                isTextFirst = piece == 0;
            }
            else if (item.Kind is InlineItemKind.Atomic or InlineItemKind.BlockInInline)
                widest = 0;
            if (itemIndex != styledItem)
            {
                styledItem = itemIndex;
                anywhere = BreaksAnywhere(item.Style);
            }
            if (flags == CharFlags.CollapsibleSpace && pieceStart && kind != LineBreakKind.Mandatory)
            {
                line += content.Advance[c];
                pieceText = false;
                continue;
            }
            float maxAdvance;
            float minAdvance;
            if (item.Kind is InlineItemKind.Atomic or InlineItemKind.BlockInInline)
            {
                (minAdvance, maxAdvance) = objects![nextObject++];
                // The edges in front of a block inside an inline have a line of their own, so that no block stands on the first
                // one.
                if (item.Kind == InlineItemKind.BlockInInline)
                {
                    Raise(ref max, line + lineRounding + FirstOf(lineText) + floats.Take());
                    Raise(ref min, piece + pieceRounding - pieceTrailing + PartsOf());
                    line = piece = isFirst ? indentWithin : indentAfterBreak;
                    lineRounding = pieceRounding = pieceTrailing = 0;
                    solidEnd = -1;
                }
            }
            else if (flags == CharFlags.Tab)
            {
                TabStops stops = StopsOf(style, item.Style, context);
                (minAdvance, maxAdvance) = (ToTabStop(stops, piece), ToTabStop(stops, line));
            }
            else
                minAdvance = maxAdvance = isGone ? 0 : content.Advance[c];
            bool hangs = flags != CharFlags.IdeographicSpace && Hangs(flags, item.Style);
            line += maxAdvance;
            piece += minAdvance;
            // Preserved white space counts at the end of a line that nothing but a forced break ends.
            if (flags != CharFlags.ForcedBreak)
                pieceTrailing = hangs ? pieceTrailing + minAdvance + added : 0;
            bool isVisibleBefore = !lineStart;
            lineStart = pieceStart = false;
            // A text that goes on behind a break is a fragment of the new piece as well.
            if (item.Kind == InlineItemKind.Text)
            {
                if (!content.IsUpright(c))
                    lineText = pieceText = true;
                if (isMixed && !hangs && minAdvance > 0)
                {
                    if (solidEnd < 0)
                        isCut = isVisibleBefore && c > item.Start && (levels![c] & 1) == 0 && levels[c - 1] == levels[c];
                    (solidEnd, solidRounding) = (c, pieceRounding);
                }
            }
            // The edges a break leaves on its line are taken off the next one, which gets them as their events come.
            if (kind == LineBreakKind.Mandatory)
            {
                // That of a block is as wide without them.
                edges = item.Kind == InlineItemKind.BlockInInline ? 0 : EdgesBehind(content, ev, content.ForcedEnd(ev));
                Raise(ref max, line + lineRounding + FirstOf(lineText) + edges + floats.Take());
                Raise(
                    ref min,
                    Math.Max(piece + pieceRounding - pieceTrailing + PartsOf(), widest > 0 ? widest + textEdges : 0) + edges
                );
                line = piece = indentAfterBreak - edges;
                pieceTrailing = lineRounding = pieceRounding = widest = 0;
                lineStart = pieceStart = true;
                isFirst = false;
                lineText = pieceText = false;
                textItem = solidEnd = -1;
                continue;
            }
            bool breaks = kind == LineBreakKind.Allowed;
            bool within =
                anywhere || item.Kind == InlineItemKind.Text && c + 1 == item.End && BreaksAnywhere(content.StyleBehind(c));
            if (!breaks && !(within && !hangs && MayBreakWithin(content, c)) && !(content.IsLast(c) && Wraps(item.Style)))
                continue;
            bool isHyphenated = breaks && flags == CharFlags.SoftHyphen;
            float word = piece + pieceRounding - pieceTrailing + PartsOf(isHyphenated);
            if (isHyphenated)
                word += HyphenOf(container, item.Style, context);
            edges = 0;
            if (c + 1 < item.End && !content.IsGone(c + 1))
            {
                if (isTextFirst)
                    widest = Math.Max(widest, word);
            }
            else
            {
                if (item.Kind == InlineItemKind.Text)
                    word = Math.Max(word, widest);
                edges = EdgesBehind(content, ev, content.LineEnd(ev, spills: true));
                widest = 0;
            }
            Raise(ref min, word + edges);
            piece = indentWithin - edges;
            pieceTrailing = pieceRounding = 0;
            pieceText = false;
            solidEnd = -1;
            pieceStart = true;
            isTextFirst = piece == 0;
        }
        Raise(ref max, line + lineRounding + FirstOf(lineText) + floats.Sum);
        Raise(ref min, piece + pieceRounding - pieceTrailing + PartsOf());
        return (min, Math.Max(min, max));

        float FirstOf(bool hasText) => isMixed && hasText ? TextRounding : 0;

        // What the parts of the piece add beyond its rounding.
        float PartsOf(bool isHyphenated = false)
        {
            if (!isMixed || solidEnd < 0)
                return 0;
            float parts = solidRounding - pieceRounding;
            if (isHyphenated)
                return parts + 2 * TextRounding;
            bool isCutAtEnd =
                (levels![solidEnd] & 1) != 0
                && solidEnd + 1 < content.Items[content.ItemOf[solidEnd]].End
                && !content.IsGone(solidEnd + 1)
                && levels[solidEnd + 1] == levels[solidEnd];
            parts += TextRounding;
            parts -= isCut ? TextRounding : 0;
            return isCutAtEnd ? parts - TextRounding : parts;
        }
    }

    private static float HyphenOf(LayoutBox container, ComputedStyle style, LayoutContext context) =>
        context.AdvanceOf(context.FontOf(style), "\u2010", InlineOrientations.IsUpright(container, style));

    // Whether overflow-wrap: anywhere may end a line behind a character: not where the space behind it does.
    private static bool MayBreakWithin(InlineContent content, int c) =>
        c + 1 == content.Flags.Length
        || content.Flags[c + 1] != CharFlags.Joined
            && (content.Flags[c + 1] != CharFlags.CollapsibleSpace || content.Breaks[c + 1] != LineBreakKind.Allowed);

    // To a width up to the next layout unit, a float sum's last bits of error left out.
    private static void Raise(ref float most, float width) =>
        most = Math.Max(most, (float)(Math.Ceiling(width * 64.0 - 1e-3) / 64));

    internal static bool Hangs(CharFlags flags, ComputedStyle style) =>
        flags is CharFlags.CollapsibleSpace or CharFlags.IdeographicSpace
        || flags is CharFlags.PreservedSpace or CharFlags.Tab
            && style.WrapsText()
            && style.Keyword(BoxStyles.WhiteSpaceCollapse) == "preserve";

    // word-break: break-word is overflow-wrap: anywhere by an older name.
    private static bool BreaksAnywhere(ComputedStyle style) =>
        (style.Keyword(BoxStyles.OverflowWrap) == "anywhere" || style.Keyword(BoxStyles.WordBreak) == "break-word")
        && Wraps(style);

    private static bool BreaksWhenNeeded(ComputedStyle style) =>
        BreaksAnywhere(style) || style.Keyword(BoxStyles.OverflowWrap) == "break-word" && Wraps(style);

    internal static bool Wraps(ComputedStyle style) => style.WrapsText();

    // How far text-indent moves a line: the first one of its element, with each-line one after a forced break as well, and with
    // hanging the others instead. A percentage without a basis is 0.
    internal static float Indent(ComputedStyle style, float? basis, bool isFirst = true, bool isAfterBreak = false)
    {
        CssValue value = style.Get(BoxStyles.TextIndent);
        bool isIndented = isFirst;
        if (value is CssValueList { Items: [CssNumeric length, ..] } list)
        {
            isIndented |= isAfterBreak && Has("each-line");
            isIndented ^= Has("hanging");
            value = length;

            bool Has(string keyword) => list.Items.Any(item => item is CssKeyword { Name: var name } && name == keyword);
        }
        return isIndented && value is CssNumeric numeric ? style.Snap(numeric.Resolve(style.Lengths, basis ?? 0)) : 0;
    }

    // Where the first line of a block starts while it holds nothing.
    internal static float EmptyLineStart(ComputedStyle style, float width)
    {
        float indent = Indent(style, width);
        string align = style.Keyword(BoxStyles.TextAlign);
        if (style.Flow.IsRightToLeft)
            return align switch
            {
                "center" or "-webkit-center" => width - indent - style.Snap(width / 2),
                "left" or "end" or "-webkit-left" => -indent,
                _ => width - indent,
            };
        return align switch
        {
            "center" or "-webkit-center" => indent + style.Snap(width / 2),
            "right" or "end" or "-webkit-right" => indent + width,
            _ => indent,
        };
    }

    // An inline box starts at its right where its own lines do (CSS 2.1 §8.6). Neither goes into the frame of LayoutItems, which
    // nests as boxes do.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float StartEdge(ComputedStyle style, float? basis) =>
        style.Flow.IsRightToLeft ? RightEdge(style, basis) : LeftEdge(style, basis);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float EndEdge(ComputedStyle style, float? basis) =>
        style.Flow.IsRightToLeft ? LeftEdge(style, basis) : RightEdge(style, basis);

    private static float LeftEdge(ComputedStyle style, float? basis) =>
        (style.Margin(3, basis) ?? 0) + style.BorderWidths().Left + style.PaddingEdges(basis).Left;

    private static float RightEdge(ComputedStyle style, float? basis) =>
        (style.Margin(1, basis) ?? 0) + style.BorderWidths().Right + style.PaddingEdges(basis).Right;

    internal static float EdgeOf(InlineItem item) =>
        item.Kind switch
        {
            InlineItemKind.Open => StartEdge(item.Style, null),
            InlineItemKind.Close => EndEdge(item.Style, null),
            _ => 0,
        };

    // The edges of the inline boxes that start and end behind an event up to another.
    private static float EdgesBehind(InlineContent content, int ev, int end)
    {
        float edges = 0;
        while (++ev <= end)
            edges += EdgeOf(content.Items[content.Events[ev].Item]);
        return edges;
    }

    // The distance between two tab stops, and how near the one a tab leads to may be.
    private readonly record struct TabStops(float Distance, float Nearest);

    // As many of the block's spaces apart as the text's own tab-size says, and at least half a space away.
    private static TabStops StopsOf(ComputedStyle block, ComputedStyle text, LayoutContext context)
    {
        float space = context.SpaceAdvance(context.FontOf(block));
        float distance = text.Get(BoxStyles.TabSize) switch
        {
            CssNumericLiteral { Unit: CssUnit.None } count => (float)count.Value
                * (space + TextSpacing.Of(block).After(' ', takesLetter: true)),
            CssNumeric length => text.Snap(length.Resolve(text.Lengths, 0)),
            _ => 8 * space,
        };
        return new TabStops(distance, space / 2);
    }

    // How wide a tab at a place in a box is.
    private static float ToTabStop(TabStops stops, float x)
    {
        if (stops.Distance <= 0)
            return 0;
        float next = (MathF.Floor((x + Epsilon) / stops.Distance) + 1) * stops.Distance - x;
        return next < stops.Nearest - Epsilon ? next + stops.Distance : next;
    }

    // An inline box or atomic inline on one line, with what vertical alignment needs.
    private struct Entry
    {
        internal int Item;
        internal LayoutBox Box;
        internal ComputedStyle Style;
        internal int Parent;
        internal bool Atomic;

        // Quirks mode: nothing of the box is on the line that gives it a height there.
        internal bool IsBare;
        internal float StartX;
        internal float EndX;
        internal float Above;
        internal float Below;

        // Those of the box with what is in it, but for what stands at the top or bottom of the line.
        internal float WholeAbove;
        internal float WholeBelow;
        internal float Off;
        internal int Group;
        internal FontInfo Font;

        // Whether it has text of another orientation than the line's.
        internal bool HasOwnBaseline;
    }

    private sealed partial class Formatter(
        LayoutBox container,
        InlineContent content,
        float width,
        float? height,
        LayoutContext context
    )
    {
        private readonly float[] _advance = (float[])content.RawAdvance.Clone();

        // Each character's advance as placed (tabs, letter and word spacing, justification), for painting.
        private readonly float[] _placed = new float[content.Text.Length];
        private readonly float[] _startEdge = new float[content.Items.Count];
        private readonly float[] _endEdge = new float[content.Items.Count];

        // The inline boxes open at the current event, outermost first: their items, and their entries on this line.
        private readonly List<int> _open = [];
        private bool _hasClones;
        private readonly List<int> _openEntries = [];
        private readonly List<Entry> _entries = [];
        private readonly bool _isCentral = InlineOrientations.HasCentralBaseline(container);
        private readonly FontInfo _rootFont = InlineOrientations.HasCentralBaseline(container)
            ? context.FontOf(container.Style).Central
            : context.FontOf(container.Style);

        // Whether the last line found overflows or ends within a word that is too long for it.
        private bool _isOverlong;

        // Whether that line is wider than its room.
        private bool _overflows;

        // The container among the floats of its formatting context; null where that has none.
        internal FloatSpace.Level? Level { get; init; }

        // What floats take of the width of the line being placed: on its left, and altogether.
        private float _lineLeft;
        private float _lineCut;

        private float LineWidth => width - _lineCut;

        // The margins of the blocks inside inlines, by item; null without one.
        private Dictionary<int, CollapsedMargins>? _blockMargins;

        // The items' own layout: atomic inlines and blocks in inlines recurse into BlockLayout. Apart from the lines, so
        // that a deep tree's levels hold only this frame while the recursion runs.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void LayoutItems()
        {
            for (int i = 0; i < content.Items.Count; i++)
            {
                LayoutBox? box = BoxToLayOut(i, out InlineItemKind kind);
                if (box is null)
                    continue;
                if (kind == InlineItemKind.Atomic)
                    BlockLayout.LayoutAtomic(box, width, height, context);
                else
                {
                    CollapsedMargins margins = BlockLayout.Layout(
                        box,
                        width,
                        height,
                        context,
                        shrinkToFit: kind == InlineItemKind.Float
                    );
                    if (kind == InlineItemKind.BlockInInline)
                        (_blockMargins ??= [])[i] = margins;
                }
                Advance(i);
            }
            SpreadPairs();
        }

        // The box of an item that is laid out here; what the others need is done.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private LayoutBox? BoxToLayOut(int index, out InlineItemKind kind)
        {
            InlineItem item = content.Items[index];
            kind = item.Kind;
            switch (kind)
            {
                case InlineItemKind.Open:
                    item.Box.Fragments = [];
                    item.Box.FragmentSides = content.Levels is null ? null : [];
                    item.Box.IsWiderThanText = false;
                    _startEdge[index] = StartEdge(item.Style, width);
                    _hasClones |= item.Style.ClonesDecorations();
                    return null;
                case InlineItemKind.Close:
                    _endEdge[index] = EndEdge(item.Style, width);
                    return null;
                case InlineItemKind.Text:
                case InlineItemKind.ForcedBreak:
                    item.Box.Fragments = [];
                    return null;
                case InlineItemKind.BlockInInline when Level is not null:
                    _blockMargins ??= [];
                    _advance[item.Start] = width;
                    return null;
                case InlineItemKind.Atomic:
                case InlineItemKind.Float:
                case InlineItemKind.BlockInInline:
                    return item.Box;
                default:
                    return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Advance(int index)
        {
            InlineItem item = content.Items[index];
            if (item.Kind == InlineItemKind.Atomic)
                _advance[item.Start] = item.Box.Width + item.Box.Margin.Horizontal;
            else if (item.Kind == InlineItemKind.BlockInInline)
                _advance[item.Start] = width;
        }

        // The border and padding that box-decoration-break: clone gives an inline box on every line; none for another box.
        private (float Start, float End) Cloned(ComputedStyle style)
        {
            if (!_hasClones || !style.ClonesDecorations())
                return default;
            BoxEdges border = style.BorderWidths();
            BoxEdges padding = style.PaddingEdges(width);
            (float left, float right) = (border.Left + padding.Left, border.Right + padding.Right);
            return style.Flow.IsRightToLeft ? (right, left) : (left, right);
        }

        // The same of the boxes that the line before left open.
        private (float Start, float End) ClonedOfOpen()
        {
            (float Start, float End) sum = default;
            if (_hasClones)
                foreach (int open in _open)
                {
                    (float start, float end) = Cloned(content.Items[open].Style);
                    sum = (sum.Start + start, sum.End + end);
                }
            return sum;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal float LayoutLines(bool canCollapseTop, ref MarginSet top, out bool allThrough, out MarginSet pending)
        {
            var events = content.Events;
            ComputedStyle style = container.Style;
            float indent = Indent(style, width, isFirst: !container.FollowsBlock);
            float indentAfterBreak = Indent(style, width, isFirst: false, isAfterBreak: true);
            float indentWithin = Indent(style, width, isFirst: false);
            int clamp = style.IsLineClamped(out int clampLines) ? clampLines : 0;
            var lines = new List<LineBox>();
            context.Step(events.Length);
            context.Budget.TakeLines(-container.LineBytes);
            container.LineBytes = 0;
            float y = 0;
            float? clampHeight = null;
            // While set, the margins met still leave the container through its top.
            bool leavesTop = canCollapseTop;
            allThrough = true;
            pending = default(MarginSet).AtStartOf(container);
            int ev = 0;
            Dictionary<int, float>? pretty =
                clamp == 0 && style.Keyword(BoxStyles.TextWrapStyle) == "pretty"
                    ? PrettyRooms(indent, indentAfterBreak, indentWithin)
                    : null;
            float balanced =
                clamp == 0 && style.Keyword(BoxStyles.TextWrapStyle) == "balance" ? BalancedWidth(indent, indentWithin) : width;
            while (ev < events.Length)
            {
                int end = FindEnd(
                    ev,
                    pretty is not null && pretty.TryGetValue(ev, out float room) ? room : balanced - indent,
                    indent
                );
                bool forced = EndsWithForcedBreak(end);
                CollapsedMargins? block = BlockMargins(ev, end);
                MarginSet before = pending;
                if (block is { } blockTop)
                    before.Add(blockTop.Top);
                float at = leavesTop ? y : y + before.Value;
                LineBox line = Place(ev, end, indent, isLast: end == events.Length - 1, forced, at, out bool blank);
                lines.Add(line);
                CountLine(line);
                if (block is { Through: true } through)
                {
                    pending = before;
                    pending.Add(through.Bottom);
                }
                else if (!blank)
                {
                    if (leavesTop)
                        top.Add(before);
                    leavesTop = false;
                    pending = block?.Bottom ?? default;
                    y = at + line.Height;
                    allThrough &=
                        block is null && line.Height == 0 && !line.Fragments.Exists(f => f.Kind == LineFragmentKind.Atomic);
                    // A scroller reaches the margin of its last block, as it does among block-level children.
                    line.Height += Math.Max(0, pending.Value);
                }
                ev = end + 1;
                if (clamp > 0 && lines.Count == clamp && ev < events.Length && clampHeight is null)
                {
                    clampHeight = y;
                    SetEllipsis(line, RoomStart(line, indent));
                }
                indent = forced || block is not null ? indentAfterBreak : indentWithin;
                if (forced || block is not null)
                    balanced = width;
            }
            container.Lines = lines;
            container.PlacedAdvances = _placed;
            if (style.Keyword(BoxStyles.TextOverflow) == "ellipsis" && style.IsScrollContainer())
                foreach (LineBox line in lines)
                    if (
                        line.EllipsisAt < 0
                        && (
                            line.IsRightToLeft
                                ? container.ContentLeft - line.Left > Epsilon
                                : line.Left - container.ContentLeft + line.ContentWidth > width + Epsilon
                        )
                    )
                        SetEllipsis(line, container.ContentLeft);
            if (leavesTop)
            {
                top.Add(pending);
                pending = default;
            }
            if (clampHeight is not null)
                pending = default;
            return clampHeight ?? Math.Max(0, y);
        }

        // The narrowest width that takes no more lines than the full one, as Chrome balances lines: up to the first forced
        // break or block, over at most this many lines, and none that overflows or breaks within a word. Each try stops at
        // the line past them, so a paragraph costs a fixed number of passes over a few lines.
        private float BalancedWidth(float firstIndent, float indentWithin)
        {
            const int MostLines = 6;
            const float Precision = 3;
            if (CountLines(width, MostLines) is not { } count || count < 2)
                return width;
            float least = width / count;
            float most = width;
            while (least + Precision < most)
            {
                float middle = (least + most) / 2;
                if (CountLines(middle, count) is null)
                    least = middle;
                else
                    most = middle;
            }
            return most;

            // Null for more lines than the most, or for one Chrome does not balance.
            int? CountLines(float room, int limit)
            {
                float indent = firstIndent;
                int ev = 0;
                for (int lines = 1; lines <= limit; lines++)
                {
                    int end = FindEnd(ev, room - indent, indent);
                    context.Step(end + 1 - ev);
                    if (_isOverlong)
                        return null;
                    if (end + 1 >= content.Events.Length || EndsWithForcedBreak(end) || BlockMargins(ev, end) is not null)
                        return lines;
                    ev = end + 1;
                    indent = indentWithin;
                }
                return null;
            }
        }

        // What the last lines of each paragraph are given, by where each starts, so that its last one is not a single short word
        // (text-wrap: pretty). As Chrome has it: the last four of at least three lines are broken again so that the squares of
        // what the others leave empty add up to the least. Null where the lines stay.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private Dictionary<int, float>? PrettyRooms(float firstIndent, float indentAfterBreak, float indentWithin)
        {
            int length = content.Events.Length;
            Dictionary<int, float>? rooms = null;
            var starts = new List<int>();
            float indent = firstIndent;
            for (int ev = 0; ev < length; )
            {
                int end = FindEnd(ev, width - indent, indent);
                context.Step(end + 1 - ev);
                bool isBlock = BlockMargins(ev, end) is not null;
                // A word that is too long starts anew what may be broken again.
                if (_isOverlong || isBlock)
                    starts.Clear();
                else
                    starts.Add(ev);
                bool isForced = isBlock || EndsWithForcedBreak(end);
                if (isForced || end + 1 >= length)
                {
                    if (!isBlock && starts.Count >= 3)
                        rooms = BreakAgain(starts, end, starts[0] == 0 ? firstIndent : indentWithin, indentWithin, rooms);
                    starts.Clear();
                }
                indent = isForced ? indentAfterBreak : indentWithin;
                ev = end + 1;
            }
            return rooms;
        }

        private Dictionary<int, float>? BreakAgain(
            List<int> starts,
            int finish,
            float firstIndent,
            float indentWithin,
            Dictionary<int, float>? rooms
        )
        {
            const int MostLines = 4;
            const int MostEvents = 2000;
            List<(int End, float Used)> ends = EndsFrom(starts[^1]);
            if (ends is not [var word] || word.End != finish || word.Used >= width / 3)
                return rooms;
            int lines = Math.Min(MostLines, starts.Count);
            int first = starts[^lines];
            if (finish - first > MostEvents)
                return rooms;

            // The places a line may start at, each with the best lines before it.
            var best = new Dictionary<int, (double Cost, int Lines, int From, float Used)> { [first] = (0, 0, -1, 0) };
            var open = new SortedSet<int> { first };
            while (open.Count > 0)
            {
                int start = open.Min;
                open.Remove(start);
                (double cost, int count, _, _) = best[start];
                ends = EndsFrom(start);
                foreach ((int end, float used) in ends)
                {
                    bool isLast = end >= finish;
                    if (isLast && ends.Count == 1)
                        continue;
                    double left = isLast ? 0 : Math.Max(0, width - IndentAt(start) - used);
                    double sum = cost + left * left;
                    if (best.TryGetValue(end + 1, out var known) && known.Cost < sum)
                        continue;
                    best[end + 1] = (sum, count + 1, start, used);
                    if (!isLast)
                        open.Add(end + 1);
                }
            }
            if (!best.TryGetValue(finish + 1, out var last) || last.Lines > lines)
                return rooms;
            rooms ??= [];
            for (; last.From >= 0; last = best[last.From])
                rooms[last.From] = last.Used;
            return rooms;

            float IndentAt(int start) => start == starts[0] ? firstIndent : indentWithin;

            List<(int End, float Used)> EndsFrom(int start)
            {
                _ends = [];
                float indent = IndentAt(start);
                int end = FindEnd(start, width - indent, indent);
                List<(int End, float Used)> found = _isOverlong ? [] : _ends;
                _ends = null;
                context.Step(end + 1 - start);
                return found;
            }
        }

        // The places between words where the line being measured may end, and how much of it each takes; null unless asked for.
        private List<(int End, float Used)>? _ends;

        // What a line keeps: itself, its fragments, and one of each inline box and text on it.
        private void CountLine(LineBox line)
        {
            int parts = _entries.Count + line.Fragments.Count + _splits;
            context.Step(parts);
            long bytes = LayoutLimits.BytesPerLine + (long)parts * LayoutLimits.BytesPerFragment;
            context.Budget.TakeLines(bytes);
            container.LineBytes += bytes;
        }

        // The margins of the block inside an inline a line holds; null for a line of text.
        private CollapsedMargins? BlockMargins(int start, int end)
        {
            if (_blockMargins is null)
                return null;
            for (int e = end; e >= start; e--)
                if (content.Events[e].Char >= 0)
                    return _blockMargins.TryGetValue(content.Events[e].Item, out CollapsedMargins margins) ? margins : null;
            return null;
        }

        private bool HasText(int from, int to)
        {
            for (int ev = from; ev <= to; ev++)
                if (content.Events[ev].Char is >= 0 and var c && !content.IsGone(c) && content.Flags[c] != CharFlags.ForcedBreak)
                    return true;
            return false;
        }

        private bool EndsWithForcedBreak(int end)
        {
            for (int e = end; e >= 0; e--)
            {
                (_, int c) = content.Events[e];
                if (c >= 0)
                    return content.Breaks[c] == LineBreakKind.Mandatory && content.Flags[c] == CharFlags.ForcedBreak;
            }
            return false;
        }

        private ComputedStyle StyleAt(int c) => content.Items[content.ItemOf[c]].Style;

        private float TabAdvance(int c, float x) => ToTabStop(StopsOf(container.Style, StyleAt(c), context), x);

        // A place where a line may end when what follows does not fit: the last one that fits, else the first.
        private struct Opportunity()
        {
            internal int Event { get; private set; } = -1;
            internal bool Fits { get; private set; }
            internal bool Spills { get; private set; }

            internal void Offer(int ev, bool fits, bool spills)
            {
                if (fits || Event < 0)
                    (Event, Fits, Spills) = (ev, fits, spills);
            }
        }

        // The last event of the line that starts at an event, as Chrome ends it: at the last break between words that fits,
        // else at one within a word where overflow-wrap allows it, else at the first there is. What fits counts the edges of
        // the boxes that end behind the break, and a box that opens there leaves the line; whether a line is too long is
        // asked only where a character, an atomic inline or a forced break follows, and at the end.
        private int FindEnd(int start, float available, float indent)
        {
            _isOverlong = _overflows = false;
            _walkedTo = start;
            (_used, _room) = (float.PositiveInfinity, available + indent + Slack);
            var events = content.Events;
            if (EdgesBeforeBlock(start) is { } edges)
            {
                _used = indent;
                for (int ev = start; ev <= edges; ev++)
                    _used += _startEdge[events[ev].Item] + _endEdge[events[ev].Item];
                return edges;
            }
            if (context.Budget.AreLinesCut)
                return FindBlock(start);
            (float clonedStart, float clonedEnd) = ClonedOfOpen();
            float limit = available - clonedEnd + Slack;
            float w = clonedStart;
            // What of it takes room where the line ends here: not the white space that hangs there.
            float taken = w;
            bool solid = false;
            bool overflowing = false;
            // Chrome rounds each text fragment's width up to a layout unit: what those before the last one take for it, and the
            // width of the last one. That of letters that stand upright, and of any beside annotations, goes up only where it is no
            // whole number of units.
            float rounding = 0;
            double text = 0;
            bool canBeWhole = content.Upright is not null || content.Pairs is not null;
            bool isWhole = canBeWhole;
            int textItem = -1;
            int styledItem = -1;
            bool breaksWhenNeeded = false;
            // Whether the line held anything before the character being added.
            bool afterContent = false;
            byte[]? levels = content.Levels;
            int textLevel = 0;
            // Whether the line cannot end behind the last character for the edges there, as EndsBehindFragment says.
            bool isCutBehind = false;
            var between = new Opportunity();
            var within = new Opportunity();
            // The event of a break that the boxes ending behind it may still move, and the hyphen it takes.
            int waiting = -1;
            float hyphen = 0;
            bool isBetween = false;
            bool isWithin = false;
            bool spills = false;

            void Offer(int at, float used, float most)
            {
                bool fits = used <= most;
                if (isBetween && fits)
                    _ends?.Add((content.LineEnd(at, spills), used));
                if (isBetween)
                    between.Offer(at, fits, spills);
                if (isWithin)
                    within.Offer(at, fits, spills);
            }

            // All there is up to a forced break or the end is one place, though its last character offered itself before the boxes
            // that end behind it.
            void OfferAll(int end)
            {
                if (_ends is not { } ends)
                    return;
                if (ends.Count > 0 && !HasText(ends[^1].End + 1, end))
                    ends.RemoveAt(ends.Count - 1);
                ends.Add((end, taken));
            }

            for (int ev = start; ev < events.Length; ev++)
            {
                _walkedTo = ev;
                (int itemIndex, int c) = events[ev];
                InlineItem item = content.Items[itemIndex];
                if (item.Kind == InlineItemKind.Close)
                {
                    w += _endEdge[itemIndex];
                    taken += _endEdge[itemIndex];
                    limit += Cloned(item.Style).End;
                    if (!isBetween && solid && content.ClosesBeforeSpace(itemIndex))
                    {
                        isBetween = true;
                        waiting = ev;
                        hyphen = 0;
                    }
                    continue;
                }
                bool isMandatory = c >= 0 && content.Breaks[c] == LineBreakKind.Mandatory;
                if (c >= 0 && !isMandatory && content.IsGone(c))
                    continue;
                if (waiting >= 0)
                {
                    if (overflowing)
                        return content.LineEnd(waiting, spills: true);
                    Offer(waiting, taken + hyphen, limit);
                    waiting = -1;
                }
                if (item.Kind == InlineItemKind.Open)
                {
                    isBetween = isWithin = false;
                    w += _startEdge[itemIndex];
                    taken += _startEdge[itemIndex];
                    limit -= Cloned(item.Style).End;
                    continue;
                }
                if (item.Kind == InlineItemKind.Float && ev > _floatsUpTo)
                    limit -= PlaceInLine(ev, item, indent + w, limit + indent);
                if (item.Kind is InlineItemKind.OutOfFlow or InlineItemKind.Float)
                {
                    // The line may end behind it too, which keeps it there.
                    if (isBetween || isWithin)
                    {
                        waiting = ev;
                        hyphen = 0;
                        taken = w + rounding + RoundingOf(text, isWhole);
                    }
                    continue;
                }
                CharFlags flags = content.Flags[c];
                if (flags == CharFlags.CollapsibleSpace && !solid)
                    continue;
                if (itemIndex != styledItem)
                {
                    styledItem = itemIndex;
                    breaksWhenNeeded = item.Kind == InlineItemKind.Text && BreaksWhenNeeded(item.Style);
                }
                if (flags != CharFlags.Joined)
                    afterContent = solid;
                float advance = flags == CharFlags.Tab ? TabAdvance(c, indent + w) : _advance[c] + LeadOf(c);
                // An annotation lies over no text where the line starts or ends at its base.
                float over = 0;
                if (_raw is not null)
                {
                    advance += solid ? 0 : _overBefore[c];
                    over = _overBehind[c];
                }
                // A text without an advance, as of a wbr, adds nothing; each part of one level of a text is a fragment.
                if (
                    item.Kind == InlineItemKind.Text
                    && (itemIndex != textItem || levels is not null && levels[c] != textLevel)
                    && advance > 0
                )
                {
                    textItem = itemIndex;
                    textLevel = levels?[c] ?? 0;
                    rounding += RoundingOf(text, isWhole);
                    text = 0;
                    isWhole = canBeWhole;
                }
                if (content.Upright is not null && item.Kind == InlineItemKind.Text && advance > 0 && !content.IsUpright(c))
                    isWhole = false;
                bool hangs = Hangs(flags, item.Style);
                bool takesRoom = !hangs && flags != CharFlags.ForcedBreak && advance > 0;
                if (
                    !overflowing
                    && afterContent
                    && (
                        takesRoom
                            ? w
                                + advance
                                + rounding
                                + RoundingOf(item.Kind == InlineItemKind.Text ? text + advance : text, isWhole)
                                + over
                            : taken
                    ) > limit
                )
                {
                    if (LastEvent(between, within) is >= 0 and int end)
                    {
                        _isOverlong = !between.Fits;
                        return end;
                    }
                    // Without a break, the space at the start of a box still moves it to the next line.
                    if (
                        flags == CharFlags.CollapsibleSpace
                        && content.Breaks[c] == LineBreakKind.Allowed
                        && c + 1 < item.End
                        && content.Items[events[ev - 1].Item].Kind == InlineItemKind.Open
                    )
                        return BeforeOpens(ev - 1);
                    overflowing = _isOverlong = _overflows = true;
                }
                w += advance;
                if (item.Kind == InlineItemKind.Text)
                    text += advance;
                if (!hangs)
                    taken = w + rounding + RoundingOf(text, isWhole) + over;
                solid |= flags != CharFlags.CollapsibleSpace;
                if (isMandatory)
                {
                    if (isCutBehind && LastEvent(between, within) is >= 0 and int before)
                        return before;
                    (_used, _room) = (indent + w, limit + indent);
                    int forced = ForcedEnd(
                        ev,
                        // A text that is too long already keeps them (Chrome).
                        Wraps(item.Style) && (item.Kind == InlineItemKind.Atomic || taken <= limit)
                            ? limit - taken
                            : float.PositiveInfinity
                    );
                    if (taken <= limit)
                        OfferAll(forced);
                    return forced;
                }
                isCutBehind =
                    levels is not null
                    && hangs
                    && !overflowing
                    && EndsBehindFragment(ev, c, limit - w - rounding - RoundingOf(text, isWhole));
                isBetween = content.Breaks[c] == LineBreakKind.Allowed || content.IsLast(c) && Wraps(item.Style);
                isWithin =
                    (
                        breaksWhenNeeded
                        || item.Kind == InlineItemKind.Text && c + 1 == item.End && BreaksWhenNeeded(content.StyleBehind(c))
                    )
                    && !hangs
                    && (c + 1 == content.Flags.Length || content.Flags[c + 1] is not (CharFlags.Joined or CharFlags.SoftHyphen));
                spills = w + rounding + RoundingOf(text, isWhole) > limit;
                if (!isBetween && !isWithin)
                    continue;
                // A collapsible space that does not wrap takes its room where a line ends behind it.
                bool isUnwrappedSpace = flags == CharFlags.CollapsibleSpace && !Wraps(item.Style);
                if (hangs && !overflowing && !isUnwrappedSpace)
                    Offer(ev, taken, isCutBehind ? float.NegativeInfinity : limit);
                else
                {
                    if (isUnwrappedSpace)
                        taken = w + rounding + RoundingOf(text, isWhole);
                    waiting = ev;
                    hyphen = flags == CharFlags.SoftHyphen ? Hyphen(c) : 0;
                }
            }
            if (waiting >= 0)
            {
                if (overflowing)
                    return content.LineEnd(waiting, spills: true);
                Offer(waiting, taken + hyphen, limit);
            }
            if (!overflowing && !isCutBehind && taken <= limit)
                OfferAll(events.Length - 1);
            return !overflowing && solid && (taken > limit || isCutBehind) && LastEvent(between, within) is >= 0 and int last
                ? last
                : events.Length - 1;
        }

        // One that is a whole number of units goes up as well, unless it stays as it is: in Chrome the sum of its advances is a
        // little more.
        private static float RoundingOf(double text, bool isWhole) =>
            text <= 0 ? 0
            : isWhole ? RoundedUp((float)text) - (float)text
            : (float)((Math.Floor(text * 64) + 1) / 64 - text);

        // Whether boxes end behind a space that is a fragment of its own, being at another level than its word, in room that is
        // enough for the space and not for their edges. Chrome then ends the line at the break before the word, or takes the word
        // below the floats.
        private bool EndsBehindFragment(int ev, int c, float room)
        {
            byte[] levels = content.Levels!;
            if (room < 0 || c == content.Items[content.ItemOf[c]].Start || levels[c] == levels[c - 1])
                return false;
            int end = content.OverCloses(ev);
            while (ev < end)
                room -= _endEdge[content.Events[++ev].Item];
            return room < 0;
        }

        // The last event of a line that ends at one of two breaks, the one between words before the one within; -1 for none.
        private int LastEvent(Opportunity between, Opportunity within)
        {
            bool isBetween =
                between.Fits || !within.Fits && between.Event >= 0 && (within.Event < 0 || between.Event <= within.Event);
            Opportunity chosen = isBetween ? between : within;
            _overflows = !chosen.Fits;
            return chosen.Event < 0 ? -1 : content.LineEnd(chosen.Event, chosen.Spills);
        }

        // The last event of a line that breaks nowhere but around a block inside an inline, which stands on its own.
        private int FindBlock(int start)
        {
            var events = content.Events;
            for (int ev = start; ev < events.Length; ev++)
                if (events[ev].Char is >= 0 and int c && (IsBlock(c) || c + 1 < content.Text.Length && IsBlock(c + 1)))
                    return ForcedEnd(ev, float.PositiveInfinity);
            return events.Length - 1;
        }

        // The last event before a block inside an inline where nothing but the edges of inline boxes stands in front of it on
        // the line, which they then have to themselves; null for any other line, and for edges of no width.
        private int? EdgesBeforeBlock(int start)
        {
            if (_blockMargins is null)
                return null;
            bool hasEdge = false;
            for (int ev = start; ev < content.Events.Length; ev++)
            {
                (int item, int c) = content.Events[ev];
                if (c >= 0)
                    return hasEdge && IsBlock(c) ? ev - 1 : null;
                hasEdge |= _startEdge[item] != 0 || _endEdge[item] != 0;
            }
            return null;
        }

        // The last event of a line that ends behind a character whatever follows. A block inside an inline stands alone: the
        // inline boxes that start before it do so on the line before, and those that end behind it on the one after, where that
        // shows anything. Boxes whose edges the line has no room for start behind it.
        private int ForcedEnd(int ev, float room)
        {
            var events = content.Events;
            int c = events[ev].Char;
            int closes = content.OverCloses(ev);
            if (IsBlock(c))
            {
                int next = closes + 1;
                while (next < events.Length && events[next].Char < 0)
                    next++;
                bool isFollowed =
                    next < events.Length && events[next].Char is var other && !IsBlock(other) && !content.IsGone(other);
                for (int close = ev + 1; close <= closes; close++)
                    isFollowed |= _endEdge[events[close].Item] != 0;
                return isFollowed ? ev : closes;
            }
            int end = content.ForcedEnd(ev);
            if (end == closes)
                return end;
            for (int edge = ev + 1; edge <= end; edge++)
                room -= edge <= closes ? _endEdge[events[edge].Item] : _startEdge[events[edge].Item];
            return room < 0 ? closes : end;
        }

        private bool IsBlock(int c) => content.IsBlock(c);

        // The last event before the inline boxes that open between an event and the text before it: a line that ends there
        // leaves their borders and padding to the next one. The line has text before them.
        private int BeforeOpens(int ev)
        {
            int end = ev;
            for (; content.Events[ev].Char < 0; ev--)
            {
                InlineItemKind kind = content.Items[content.Events[ev].Item].Kind;
                if (kind == InlineItemKind.Close)
                    break;
                if (kind == InlineItemKind.Open)
                    end = ev - 1;
            }
            return end;
        }

        private float Hyphen(int c) => HyphenOf(container, StyleAt(c), context);

        // The font of something on the line, with the baseline that the whole line goes by.
        private FontInfo FontOf(ComputedStyle style) => _isCentral ? context.FontOf(style).Central : context.FontOf(style);

        // Places a line's content at a distance from the content box's top; blank when it holds none, or white space alone.
        private LineBox PlaceContent(int start, int end, float indent, bool isLast, bool forced, float y, out bool blank)
        {
            var events = content.Events;
            // Collapsible spaces at the line's start and end go away; preserved ones at its end hang.
            int firstSolid = int.MaxValue;
            int lastContent = -1;
            int lastChar = -1;
            bool hasContent = false;
            for (int ev = start; ev <= end; ev++)
            {
                (int itemIndex, int c) = events[ev];
                InlineItem item = content.Items[itemIndex];
                if (c < 0)
                {
                    if (_startEdge[itemIndex] != 0 || _endEdge[itemIndex] != 0)
                        hasContent = true;
                    continue;
                }
                lastChar = c;
                CharFlags flags = content.Flags[c];
                if (flags == CharFlags.CollapsibleSpace)
                    continue;
                firstSolid = Math.Min(firstSolid, c);
                hasContent = true;
                if (flags != CharFlags.ForcedBreak && !Hangs(flags, item.Style))
                    lastContent = c;
            }
            bool hyphenate = lastChar >= 0 && content.Flags[lastChar] == CharFlags.SoftHyphen && end < events.Length - 1;

            bool Removed(int c) => content.Flags[c] == CharFlags.CollapsibleSpace && (c < firstSolid || c > lastContent);
            bool Hanging(int c) => c > lastContent && Hangs(content.Flags[c], StyleAt(c));

            FitPairs(firstSolid, lastContent);

            // The natural width.
            (float clonedStart, float clonedEnd) = ClonedOfOpen();
            float x = indent + clonedStart;
            float contentRight = x;
            bool hung = false;
            bool hungPreserved = false;
            for (int ev = start; ev <= end; ev++)
            {
                (int itemIndex, int c) = events[ev];
                if (c < 0)
                {
                    InlineItem edge = content.Items[itemIndex];
                    bool opens = edge.Kind == InlineItemKind.Open;
                    x += opens ? _startEdge[itemIndex] : _endEdge[itemIndex];
                    clonedEnd += opens ? Cloned(edge.Style).End : -Cloned(edge.Style).End;
                    if (!hung)
                        contentRight = x;
                    continue;
                }
                if (Removed(c))
                    continue;
                x += content.Flags[c] == CharFlags.Tab ? TabAdvance(c, x) : _advance[c] + LeadOf(c);
                if (Hanging(c))
                {
                    hung = true;
                    hungPreserved |= content.Flags[c] != CharFlags.IdeographicSpace;
                }
                else if (content.Flags[c] != CharFlags.ForcedBreak)
                    contentRight = x;
            }
            if (hyphenate)
                contentRight += Hyphen(lastChar);
            contentRight += clonedEnd;
            // Where no wrap ends the line, preserved white space hangs only as far as the line has no room for it.
            if (hungPreserved && (isLast || forced))
                contentRight = Math.Max(contentRight, Math.Min(x, LineWidth));

            float free = LineWidth - contentRight;
            float offset = 0;
            float expansion = 0;
            string align = container.Style.Keyword(BoxStyles.TextAlign);
            int opportunities =
                free > 0 && (container.IsAnnotation || align == "justify" && !isLast && !forced)
                    ? FindRooms(firstSolid, lastContent)
                    : 0;
            bool isSpread = container.IsAnnotation && free > 0 && lastContent >= 0;
            float before = 0;
            float behind = 0;
            if (isSpread)
                (before, expansion, behind) = RubyPair.Share(container.Style, free, opportunities, _rootFont.Size);
            else if (opportunities > 0)
                expansion = free / opportunities;
            _hasLead = _raw is not null;
            _spread = new LineSpread(firstSolid, lastContent, LastBase(firstSolid, lastContent), expansion, before, behind);
            float contentWidth = contentRight - indent + expansion * opportunities + before + behind;
            _splits = 0;
            if (content.Levels is not null)
            {
                bool isRightToLeft = content.IsRightToLeftAt(start);
                var ordered = new OrderedLine
                {
                    Start = start,
                    End = end,
                    IsRightToLeft = isRightToLeft,
                    Indent = indent,
                    Left = isSpread
                        ? indent
                        : LeftOf(
                            container.Style,
                            isRightToLeft,
                            expansion > 0,
                            // Where floats leave a line no room, it ends at the right one's edge or the left one's, if that is farther.
                            isRightToLeft && LineWidth < 0
                                ? -contentRight
                                : free,
                            indent
                        ),
                    Width = contentWidth,
                    Hanging = hung ? x + (hyphenate ? Hyphen(lastChar) : 0) + clonedEnd - contentRight : 0,
                    Expansion = expansion,
                    FirstSolid = firstSolid,
                    LastContent = lastContent,
                    Hyphenated = hyphenate ? lastChar : -1,
                };
                return PlaceOrdered(ordered, y, hasContent, out blank);
            }
            if (!isSpread && expansion == 0)
                offset = align switch
                {
                    "center" or "-webkit-center" => Math.Max(0, container.Style.Snap(free / 2)),
                    "right" or "end" or "-webkit-right" => Math.Max(0, free),
                    _ => 0,
                };

            var line = new LineBox
            {
                Left = container.ContentLeft + _lineLeft + indent + offset,
                ContentWidth = contentWidth,
                Expansion = expansion,
                StartEvent = start,
                EndEvent = end,
            };

            // Placement: the inline boxes still open from the last line continue on this one.
            _entries.Clear();
            _entries.Add(
                new Entry
                {
                    Item = -1,
                    Box = container,
                    Style = container.Style,
                    Parent = -1,
                    Group = -1,
                    Font = _rootFont,
                }
            );
            _openEntries.Clear();
            x = indent + offset;
            foreach (int open in _open)
            {
                _entries.Add(NewEntry(open, content.Items[open], _entries.Count - 1, x));
                _openEntries.Add(_entries.Count - 1);
                x += Cloned(content.Items[open].Style).Start;
            }
            var texts = new List<(int Item, int Start, int End, float X, float Width, int Entry)>();
            var objects = new List<(int Entry, int Char, float X)>();
            var outOfFlow = new List<(LayoutBox Box, float X, bool AtStart, bool IsRight)>();
            LayoutBox? blockInInline = null;
            int blockEntry = 0;
            int textItem = -1;
            int textStart = 0;
            float textX = 0;
            int textEntry = 0;
            int lastBase = -1;

            void Flush(int upTo)
            {
                if (textItem >= 0 && upTo > textStart)
                    texts.Add((textItem, textStart, upTo, textX, x - textX, textEntry));
                textItem = -1;
            }

            for (int ev = start; ev <= end; ev++)
            {
                (int itemIndex, int c) = events[ev];
                InlineItem item = content.Items[itemIndex];
                int current = _openEntries.Count > 0 ? _openEntries[^1] : 0;
                if (item.Kind == InlineItemKind.Float)
                    continue;
                if (item.Kind == InlineItemKind.OutOfFlow)
                {
                    outOfFlow.Add((item.Box, x, AtStart: textItem < 0 && texts.Count == 0 && objects.Count == 0, IsRight: false));
                    continue;
                }
                if (c < 0)
                {
                    Flush(item.Start);
                    if (item.Kind == InlineItemKind.Open)
                    {
                        float marginLeft = item.Style.Margin(3, width) ?? 0;
                        x += marginLeft;
                        Entry entry = NewEntry(itemIndex, item, current, x - OverBefore(itemIndex, item.Start));
                        _openEntries.Add(_entries.Count);
                        _entries.Add(entry);
                        _open.Add(itemIndex);
                        x += _startEdge[itemIndex] - marginLeft;
                    }
                    else
                    {
                        float marginRight = item.Style.Margin(1, width) ?? 0;
                        x += _endEdge[itemIndex] - marginRight;
                        At(current).EndX = x + OverBehind(itemIndex, item.Start);
                        x += marginRight;
                        _open.RemoveAt(_open.Count - 1);
                        _openEntries.RemoveAt(_openEntries.Count - 1);
                    }
                    continue;
                }
                if (Removed(c))
                {
                    Flush(c);
                    continue;
                }
                float advance = content.Flags[c] == CharFlags.Tab ? TabAdvance(c, x - offset) : _advance[c];
                // The room in front of a character: behind the text it goes on, else before its own.
                float lead = LeadOf(c);
                SpreadOut(c, ref lead, ref advance);
                if (lead != 0)
                {
                    if (textItem == itemIndex)
                        _placed[lastBase] += lead;
                    x += lead;
                }
                if (content.Flags[c] != CharFlags.Joined)
                    lastBase = c;
                switch (item.Kind)
                {
                    case InlineItemKind.Text:
                        if (textItem != itemIndex)
                        {
                            Flush(c);
                            (textItem, textStart, textX, textEntry) = (itemIndex, c, x, current);
                        }
                        _placed[c] = advance;
                        x += advance;
                        break;
                    case InlineItemKind.Atomic:
                        Flush(c);
                        objects.Add((_entries.Count, c, x));
                        _entries.Add(AtomicEntry(itemIndex, item, current));
                        x += advance;
                        break;
                    case InlineItemKind.BlockInInline:
                        Flush(c);
                        (blockInInline, blockEntry) = (item.Box, current);
                        x += advance;
                        break;
                    case InlineItemKind.ForcedBreak:
                        Flush(c);
                        objects.Add((current, c, x));
                        break;
                }
            }
            Flush(lastChar + 1);
            float hyphenX = x;
            if (hyphenate)
                x += Hyphen(lastChar);
            for (int i = _openEntries.Count - 1; i >= 0; i--)
            {
                ref Entry entry = ref At(_openEntries[i]);
                x += Cloned(entry.Style).End;
                entry.EndX = x;
            }

            return Finish(
                line,
                y,
                new PlacedLine(texts, objects, outOfFlow, blockInInline, blockEntry, hyphenate ? lastChar : -1, hyphenX),
                hasContent,
                out blank
            );
        }

        // Where a line that is spread out gives room, by character; null until one is.
        private CharacterRooms[]? _rooms;

        private int FindRooms(int first, int last)
        {
            _rooms ??= new CharacterRooms[content.Text.Length];
            context.Step(Math.Max(0, last - first) / 16);
            return Ideographs.FindRooms(content, first, last, _rooms, _isSpread);
        }

        // What a line that is spread out adds: to each place for room among its content, in front of the first character, and behind
        // the last one that is no part of another.
        private readonly record struct LineSpread(int First, int Last, int LastBase, float Expansion, float Before, float Behind);

        private LineSpread _spread;

        // Whether a character of the line can have room in front of it.
        private bool _hasLead;

        private int LastBase(int first, int last)
        {
            while (last > first && content.Flags[last] == CharFlags.Joined)
                last--;
            return last;
        }

        private void SpreadOut(int c, ref float lead, ref float advance)
        {
            if (c < _spread.First || c > _spread.Last)
                return;
            if (_spread.Expansion > 0)
            {
                lead += _rooms![c].HasFlag(CharacterRooms.Before) ? _spread.Expansion : 0;
                advance += _rooms[c].HasFlag(CharacterRooms.Behind) ? _spread.Expansion : 0;
            }
            lead += c == _spread.First ? _spread.Before : 0;
            _hasLead |= lead != 0;
            advance += c == _spread.LastBase ? _spread.Behind : 0;
        }

        // What a line holds, each thing with its x, the inline boxes and atomic inlines being entries. Boxes: the fragments of the
        // inline boxes, where one can have several; null where each entry has the one it says.
        private sealed record PlacedLine(
            List<(int Item, int Start, int End, float X, float Width, int Entry)> Texts,
            List<(int Entry, int Char, float X)> Objects,
            List<(LayoutBox Box, float X, bool AtStart, bool IsRight)> OutOfFlow,
            LayoutBox? Block,
            int BlockEntry,
            int Hyphenated,
            float HyphenX
        )
        {
            // The embedding level of each text; null where all are 0.
            internal List<byte>? Levels { get; init; }

            // With levels: whether the characters of each text stand upright.
            internal List<bool>? Upright { get; init; }

            internal List<BoxPiece>? Boxes { get; init; }
        }

        // Aligns a line's content vertically and gives everything on it its rectangle.
        private LineBox Finish(LineBox line, float y, PlacedLine placed, bool hasContent, out bool blank)
        {
            (var texts, var objects, var outOfFlow, LayoutBox? blockInInline, int blockEntry, int lastChar, float hyphenX) =
                placed;
            bool empty = !hasContent && objects.Count == 0 && blockInInline is null;
            blank = empty;
            float lineTop = container.ContentTop + y;
            if (blockInInline is not null)
            {
                SetStaticPositions(outOfFlow, lineTop, blockInInline.Height);
                blockInInline.X = container.ContentLeft + blockInInline.Margin.Left;
                blockInInline.Y = lineTop;
                line.Block = blockInInline;
                line.Top = lineTop;
                line.Height = blockInInline.Height;
                line.Baseline = lineTop + blockInInline.Height;
                // Each box is entered behind the one it is in, so that the block's own are met from the last one on.
                for (int i = _entries.Count - 1; i > 0; i--)
                {
                    bool isAround = i == blockEntry;
                    if (isAround)
                        blockEntry = _entries[i].Parent;
                    _entries[i]
                        .Box.Fragments!.Add(
                            isAround
                                ? new LayoutRect(container.ContentLeft, lineTop, width, blockInInline.Height)
                                : new LayoutRect(container.ContentLeft + _entries[i].StartX, lineTop, 0, 0)
                        );
                }
                return line;
            }

            if (context.HasQuirkyLines && !empty)
                MarkBare(texts, objects);
            float lineHeight = 0;
            float baseline = empty ? 0 : AlignVertically(texts, out lineHeight);
            // The lines of vertical-lr follow each other from the left, with the tops of their letters at the right all the same.
            bool isMirrored = container.Flow.Mode == WritingMode.VerticalLr;
            if (_raw is not null && !empty)
                FindAnnotations(line, texts, objects, placed.Levels, isMirrored, ref baseline, ref lineHeight);
            line.Top = lineTop;
            line.Height = empty ? 0 : lineHeight;
            line.Baseline = lineTop + baseline;

            float mirror = lineTop + line.Height + lineTop;
            if (isMirrored)
                line.Baseline = mirror - line.Baseline;
            LayoutRect OnLine(LayoutRect rect) => isMirrored ? rect with { Y = mirror - rect.Y - rect.Height } : rect;

            float left = container.ContentLeft + _lineLeft;
            SetStaticPositions(outOfFlow, lineTop, line.Height);
            if (!empty)
                PlaceAnnotations(left, lineTop + baseline, isMirrored ? mirror : null);
            if (placed.Boxes is { } pieces)
                foreach (BoxPiece piece in pieces)
                {
                    AddBox(piece.Entry, piece.StartX, piece.EndX);
                    _entries[piece.Entry].Box.FragmentSides!.Add(piece.Sides);
                }
            else
                for (int i = 1; i < _entries.Count; i++)
                    if (!_entries[i].Atomic)
                        AddBox(i, _entries[i].StartX, _entries[i].EndX);

            void AddBox(int index, float startX, float endX)
            {
                Entry entry = _entries[index];
                float top = empty ? lineTop : lineTop + baseline + entry.Off - entry.Font.Ascent;
                float contentHeight = empty ? 0 : entry.Font.Ascent + entry.Font.Descent;
                BoxEdges border = entry.Style.BorderWidths();
                BoxEdges padding = entry.Style.PaddingEdges(width);
                float upper = empty ? 0 : border.Top + padding.Top;
                float lower = empty ? 0 : border.Bottom + padding.Bottom;
                entry.Box.IsWiderThanText |= _hasLead || lastChar >= 0;
                AddFragment(
                    entry.Box,
                    OnLine(new LayoutRect(left + startX, top - upper, Math.Max(0, endX - startX), contentHeight + upper + lower))
                );
            }
            for (int index = 0; index < texts.Count; index++)
            {
                (int itemIndex, int s, int e, float tx, float tw, int entryIndex) = texts[index];
                InlineItem item = content.Items[itemIndex];
                FontInfo font = FontOf(item.Style);
                Entry entry = _entries[entryIndex];
                float top = empty ? lineTop : lineTop + baseline + entry.Off - font.Ascent;
                LayoutRect rect = OnLine(new LayoutRect(left + tx, top, tw, empty ? 0 : font.Ascent + font.Descent));
                if (content.Upright is not null && GoesOnWith(index))
                    item.Box.Fragments![^1] = Across(item.Box.Fragments[^1], rect);
                else
                    AddFragment(item.Box, rect);
                line.Fragments.Add(
                    new LineFragment(LineFragmentKind.Text, item.Box, s, e, rect)
                    {
                        Level = placed.Levels?[index] ?? 0,
                        IsUpright = placed.Upright?[index] ?? false,
                    }
                );
            }

            // As in Chrome, a text has one rectangle for what is at one level, whether its letters stand upright or not.
            bool GoesOnWith(int index) =>
                index > 0
                && texts[index - 1].Item == texts[index].Item
                && texts[index - 1].End == texts[index].Start
                && placed.Levels?[index - 1] == placed.Levels?[index];

            static LayoutRect Across(LayoutRect one, LayoutRect other)
            {
                float start = Math.Min(one.X, other.X);
                return one with { X = start, Width = Math.Max(one.Right, other.Right) - start };
            }

            foreach ((int entryIndex, int c, float ox) in objects)
            {
                InlineItem item = content.Items[content.ItemOf[c]];
                if (item.Kind == InlineItemKind.Atomic)
                {
                    Entry entry = _entries[entryIndex];
                    LayoutBox box = item.Box;
                    box.X = left + ox + box.Margin.Left;
                    box.Y = lineTop + baseline + entry.Off - entry.Above + box.Margin.Top;
                    if (isMirrored)
                        box.Y = mirror - box.Y - box.Height;
                    box.RunsToLeft =
                        placed.Levels is not null && (content.Levels is { } levels ? (levels[c] & 1) != 0 : line.IsRightToLeft);
                    line.Fragments.Add(
                        new LineFragment(
                            LineFragmentKind.Atomic,
                            box,
                            c,
                            c + 1,
                            new LayoutRect(box.X, box.Y, box.Width, box.Height)
                        )
                    );
                }
                else
                {
                    FontInfo font = FontOf(item.Style);
                    Entry parent = _entries[entryIndex];
                    float top = empty ? lineTop : lineTop + baseline + parent.Off - font.Ascent;
                    AddFragment(item.Box, OnLine(new LayoutRect(left + ox, top, 0, empty ? 0 : font.Ascent + font.Descent)));
                }
            }
            if (lastChar >= 0 && texts.Count > 0)
            {
                (int itemIndex, _, _, _, _, int entryIndex) = texts[^1];
                ComputedStyle style = content.Items[itemIndex].Style;
                FontInfo font = FontOf(style);
                float top = lineTop + baseline + _entries[entryIndex].Off - font.Ascent;
                line.Fragments.Add(
                    new LineFragment(
                        LineFragmentKind.Hyphen,
                        content.Items[itemIndex].Box,
                        lastChar,
                        lastChar + 1,
                        OnLine(new LayoutRect(left + hyphenX, top, Hyphen(lastChar), font.Ascent + font.Descent))
                    )
                    {
                        Level = placed.Levels?[^1] ?? 0,
                        IsUpright = InlineOrientations.IsUpright(container, style),
                    }
                );
            }
            return line;
        }

        // An out-of-flow box that was inline-level stays where it is on the line; a block-level one goes to the start of
        // the line when it is the first thing there, else of the next line, as Chrome places them.
        private void SetStaticPositions(
            List<(LayoutBox Box, float X, bool AtStart, bool IsRight)> boxes,
            float lineTop,
            float lineHeight
        )
        {
            foreach ((LayoutBox box, float x, bool atStart, bool isRight) in boxes)
            {
                bool inline = box.Style.OriginallyInline;
                float start =
                    container.ContentLeft
                    + (
                        inline ? _lineLeft + x
                        : container.Flow.IsRightToLeft ? width
                        : 0
                    );
                Positioning.NoteStatic(
                    box,
                    start,
                    start,
                    inline || atStart ? lineTop : lineTop + lineHeight,
                    inline ? isRight : container.Flow.IsRightToLeft,
                    isAmongOthers: true
                );
            }
        }

        private Entry NewEntry(int itemIndex, InlineItem item, int parent, float startX) =>
            new()
            {
                Item = itemIndex,
                Box = item.Box,
                Style = item.Style,
                Parent = parent,
                StartX = startX,
                EndX = startX,
                Font = FontOf(item.Style),
            };

        private Entry AtomicEntry(int itemIndex, InlineItem item, int parent)
        {
            LayoutBox box = item.Box;
            float marginHeight = box.Height + box.Margin.Vertical;
            float above =
                box.Baseline is { } b && box.Flow.Mode == container.Flow.Mode ? box.Margin.Top + b
                : _isCentral ? marginHeight - MathF.Truncate(marginHeight / 2 * 64) / 64
                : marginHeight;
            return new Entry
            {
                Item = itemIndex,
                Box = box,
                Style = box.Style,
                Parent = parent,
                Atomic = true,
                Above = above,
                Below = marginHeight - above,
                Font = FontOf(box.Style),
            };
        }

        // A box without text or a line break of its own on the line, the container's among them (Quirks Mode Standard §3.3).
        private void MarkBare(
            List<(int Item, int Start, int End, float X, float Width, int Entry)> texts,
            List<(int Entry, int Char, float X)> objects
        )
        {
            for (int i = 0; i < _entries.Count; i++)
                SetBare(i, IsBare(_entries[i], isFirst: i == 0));
            foreach (var text in texts)
                SetBare(text.Entry, false);
            // The bullet in front of the first line is as good as text.
            if (objects is [(int bullet, _, _), ..] && _entries[bullet].Box.Replaced == ReplacedKind.MarkerSymbol)
                SetBare(0, false);
            // A line break counts where nothing stands before it.
            if (texts.Count == 0 && objects is [(int entry, _, _), ..] && !_entries[entry].Atomic)
                SetBare(entry, false);

            bool IsBare(Entry entry, bool isFirst) =>
                !entry.Atomic
                && (
                    isFirst
                        ? container.Marker is null
                        : entry.Style.BorderWidths() is { Horizontal: 0 } && entry.Style.PaddingEdges(width) is { Horizontal: 0 }
                );

            void SetBare(int index, bool isBare) => At(index).IsBare = isBare;
        }

        // For as long as no entry is added.
        private ref Entry At(int index) => ref CollectionsMarshal.AsSpan(_entries)[index];

        // Places every inline box and atomic inline of the line around the root's baseline (CSS 2.1 §10.8.1); returns
        // the baseline's distance from the line's top.
        private float AlignVertically(
            List<(int Item, int Start, int End, float X, float Width, int Entry)> texts,
            out float lineHeight
        )
        {
            (float rootAbove, float rootBelow) = Leading(_rootFont);
            Span<Entry> entries = CollectionsMarshal.AsSpan(_entries);
            ref Entry root = ref entries[0];
            root.Above = rootAbove;
            root.Below = rootBelow;
            if (container.Flow.IsVertical)
                FindOwnBaselines(texts);
            for (int i = 1; i < entries.Length; i++)
            {
                ref Entry entry = ref entries[i];
                if (!entry.Atomic)
                    (entry.Above, entry.Below) = Leading(entry.Font);
                if (entry.HasOwnBaseline)
                    CountOwnBaseline(ref entry);
                (entry.WholeAbove, entry.WholeBelow) = (entry.Above, entry.Below);
            }
            // As in Chrome a box is moved by its edges with all that is in it, which comes behind it here.
            for (int i = entries.Length - 1; i > 0; i--)
            {
                ref Entry entry = ref entries[i];
                ref Entry parent = ref entries[entry.Parent];
                CssValue align = entry.Style.Get(BoxStyles.VerticalAlign);
                if (align is CssKeyword { Name: "top" or "bottom" })
                    continue;
                entry.Off = Shift(align, parent, entry);
                parent.WholeAbove = Math.Max(parent.WholeAbove, entry.WholeAbove - entry.Off);
                parent.WholeBelow = Math.Max(parent.WholeBelow, entry.WholeBelow + entry.Off);
            }
            bool grouped = false;
            for (int i = 1; i < entries.Length; i++)
            {
                ref Entry entry = ref entries[i];
                ref Entry parent = ref entries[entry.Parent];
                CssValue align = entry.Style.Get(BoxStyles.VerticalAlign);
                if (align is CssKeyword { Name: "top" or "bottom" })
                {
                    grouped = true;
                    entry.Group = i;
                    entry.Off = 0;
                }
                else
                {
                    entry.Group = parent.Group;
                    entry.Off += parent.Off;
                }
            }
            float maxAbove = root.IsBare ? float.NegativeInfinity : rootAbove;
            float maxBelow = root.IsBare ? float.NegativeInfinity : rootBelow;
            foreach (ref readonly Entry entry in entries)
            {
                if (entry.Group != -1 || entry.Item < 0 || entry.IsBare)
                    continue;
                maxAbove = Math.Max(maxAbove, entry.Above - entry.Off);
                maxBelow = Math.Max(maxBelow, entry.Below + entry.Off);
            }
            if (float.IsInfinity(maxAbove))
                (maxAbove, maxBelow) = (0, 0);
            lineHeight = maxAbove + maxBelow;
            if (!grouped)
                return maxAbove;

            // By the entry that heads the group; a line can hold as many groups as entries.
            var extents = new (float Above, float Below)[_entries.Count];
            extents.AsSpan().Fill((float.NegativeInfinity, float.NegativeInfinity));
            foreach (ref readonly Entry entry in entries)
            {
                if (entry.Group < 1 || entry.IsBare)
                    continue;
                ref (float Above, float Below) extent = ref extents[entry.Group];
                extent.Above = Math.Max(extent.Above, entry.Above - entry.Off);
                extent.Below = Math.Max(extent.Below, entry.Below + entry.Off);
            }
            for (int g = 1; g < _entries.Count; g++)
            {
                if (_entries[g].Group != g)
                    continue;
                if (float.IsInfinity(extents[g].Above))
                    extents[g] = default;
                (float above, float below) = extents[g];
                if (above + below > lineHeight)
                {
                    if (IsTop(g))
                        maxBelow += above + below - lineHeight;
                    else
                        maxAbove += above + below - lineHeight;
                    lineHeight = above + below;
                }
            }
            for (int i = 1; i < _entries.Count; i++)
            {
                ref Entry entry = ref entries[i];
                if (entry.Group < 1)
                    continue;
                (float above, float below) = extents[entry.Group];
                entry.Off += IsTop(entry.Group) ? above - maxAbove : lineHeight - below - maxAbove;
            }
            return maxAbove;
        }

        // As in Chrome, a text with a normal line height counts its font by the baseline of its own orientation too.
        private void FindOwnBaselines(List<(int Item, int Start, int End, float X, float Width, int Entry)> texts)
        {
            foreach ((_, _, _, _, _, int index) in texts)
            {
                Entry entry = _entries[index];
                entry.HasOwnBaseline =
                    InlineOrientations.IsCentral(entry.Style) != _isCentral
                    && entry.Style.Get(BoxStyles.LineHeight) is CssKeyword { Name: "normal" };
                _entries[index] = entry;
            }
        }

        private void CountOwnBaseline(ref Entry entry)
        {
            FontInfo font = context.FontOf(entry.Style);
            (float above, float below) = Leading(_isCentral ? font : font.Central);
            entry.Above = Math.Max(entry.Above, above);
            entry.Below = Math.Max(entry.Below, below);
        }

        private bool IsTop(int g) => _entries[g].Style.Get(BoxStyles.VerticalAlign) is CssKeyword { Name: "top" };

        // Half the leading above the ascent, the rest below the descent.
        private (float Above, float Below) Leading(FontInfo font)
        {
            // As in Chrome, an annotation is as high as its letters whatever its line height.
            if (container.IsAnnotation)
                return (font.Ascent, font.Descent);
            float above = font.Ascent + font.HalfLeading(font.LineHeight);
            return (above, font.LineHeight - above);
        }

        // How far below its parent's baseline vertical-align puts a box's baseline. Chrome lowers and raises sub and super by a
        // device pixel more than their part of the font size.
        private float Shift(CssValue align, Entry parent, Entry entry)
        {
            return align switch
            {
                CssKeyword { Name: "sub" } => entry.Style.Snap(parent.Font.Size / 5 + 1 / parent.Font.DevicePixelRatio),
                CssKeyword { Name: "super" } => -entry.Style.Snap(parent.Font.Size / 3 + 1 / parent.Font.DevicePixelRatio),
                CssKeyword { Name: "text-top" } => -parent.Font.Ascent + entry.WholeAbove,
                // The middle of letters with an odd number of pixels is between two.
                CssKeyword { Name: "text-bottom" } when _isCentral => (parent.Font.Ascent + parent.Font.Descent) / 2
                    - entry.WholeBelow,
                CssKeyword { Name: "text-bottom" } => parent.Font.Descent - entry.WholeBelow,
                CssKeyword { Name: "middle" } => entry.Style.Snap(
                    -parent.Font.Metrics.XHeight / 2 + (entry.WholeAbove - entry.WholeBelow) / 2
                ),
                CssKeyword { Name: "-webkit-baseline-middle" } => entry.Style.Snap((entry.WholeAbove - entry.WholeBelow) / 2),
                CssNumeric numeric => -entry.Style.Snap(numeric.Resolve(entry.Style.Lengths, entry.Font.LineHeight)),
                _ => 0,
            };
        }

        // text-overflow: ellipsis, or the last line a line clamp shows, whose room starts at an x: the ellipsis follows the last
        // text or atomic inline that leaves it room, or the characters of a text that do. As in Chrome, the line's first
        // character or atomic inline stays without that room, and the ellipsis is 1/64 px wider, as every text is.
        private void SetEllipsis(LineBox line, float start)
        {
            if (content.Levels is not null)
            {
                SetOrderedEllipsis(line, start);
                return;
            }
            float limit = start + LineWidth - EllipsisAdvance - TextRounding + Epsilon;
            foreach (LineFragment fragment in line.Fragments.OrderBy(f => f.Start))
            {
                bool isFirst = line.EllipsisAt < 0;
                // Chrome counts the left margin twice.
                float size =
                    fragment.Kind == LineFragmentKind.Atomic
                        ? fragment.Box.Width + fragment.Box.Margin.Horizontal
                        : fragment.Rect.Width;
                (int end, float right) = (fragment.End, fragment.Rect.X + size);
                bool fits = right <= limit;
                if (!fits && fragment.Kind == LineFragmentKind.Text)
                    (end, right) = CharactersWithin(fragment, limit, isFirst);
                else if (!fits && !isFirst)
                {
                    // A hyphen stands on the character that asks for it.
                    line.EllipsisAt = Math.Min(line.EllipsisAt, fragment.Start);
                    return;
                }
                if (end > fragment.Start)
                    (line.EllipsisAt, line.EllipsisX) = (end, right);
                if (!fits)
                    return;
            }
            if (BreakAtEnd(line) is not { } lineBreak)
                return;
            // A br that has the room takes the ellipsis behind the boxes that end in front of it.
            float x = lineBreak.Box.Fragments![^1].X;
            if (x <= limit || line.EllipsisAt < 0)
                (line.EllipsisAt, line.EllipsisX) = (lineBreak.End, x);
        }

        private float EllipsisAdvance =>
            context.AdvanceOf(_rootFont, "\u2026", InlineOrientations.IsUpright(container, container.Style));

        // The br that ends a line; null without one.
        private InlineItem? BreakAtEnd(LineBox line)
        {
            for (int ev = line.EndEvent; ev >= line.StartEvent; ev--)
                if (content.Events[ev].Char >= 0)
                {
                    InlineItem item = content.Items[content.Events[ev].Item];
                    return item.Kind == InlineItemKind.ForcedBreak ? item : null;
                }
            return null;
        }

        // Where the characters of a text that end within a limit end, in the content and on the line: at least one character
        // of a line's first text.
        private (int End, float Right) CharactersWithin(LineFragment fragment, float limit, bool isFirst)
        {
            float x = fragment.Rect.X;
            (int end, float right) = (fragment.Start, x);
            for (int c = fragment.Start; c < fragment.End; c++)
            {
                if (content.Flags[c] != CharFlags.Joined)
                    (end, right) = (c, x);
                x += _placed[c];
                if (x > limit && !(isFirst && end == fragment.Start))
                    return (end, right);
            }
            return (fragment.End, x);
        }
    }
}
