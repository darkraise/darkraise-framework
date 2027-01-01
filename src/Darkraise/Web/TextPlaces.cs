using System.Numerics;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Bindings;

namespace Darkraise.Web;

/// <summary>
/// An end of the selection, which keeps its place while scripts change the document, as the end of a DOM range does:
/// before the character at an offset of a text node or, with the offset -1, among a node's children, behind one of them
/// or first.
/// </summary>
internal readonly record struct TextAnchor(HtmlNode Node, int Offset, HtmlNode? Previous = null)
{
    internal static TextAnchor Of(TextPoint point) => new(point.Node, point.Offset);

    internal static TextAnchor Before(HtmlNode node) => new(node.ParentNode!, -1, node.PreviousSibling);

    internal static TextAnchor Behind(HtmlNode node) => new(node.ParentNode!, -1, node);

    // A node left a parent, where it stood after a sibling, or first.
    internal TextAnchor AfterRemoval(HtmlNode parent, HtmlNode? previous) =>
        DomBindings.RootOf(Node) is not HtmlDocument ? new TextAnchor(parent, -1, previous)
        : Previous is not null && !ReferenceEquals(Previous.ParentNode, Node) ? this with { Previous = previous }
        : this;
}

/// <summary>
/// Where a point of the page is in its text. IsText: a line of text is there or is the nearest one, and no image, empty
/// line or empty box. EndsLine: at the end of a line that is not its container's last, and not at the start of the next.
/// </summary>
internal readonly record struct TextPlace(TextAnchor At, bool IsText = true, bool EndsLine = false);

/// <summary>
/// Finds the place in the text for a point as Chrome does: in what the hit test gave, so that neither text under another
/// box nor the text of a column beside counts, and there on the nearest line, whose text the point's x then chooses. Above
/// the first line is its start and below the last one its end, whatever the x. Of vertical lines the nearest is the one beside
/// the point, and the point's y chooses.
/// </summary>
internal static class TextPlaces
{
    // Beyond every box.
    private const float Far = 1e7f;

    // The transforms of an element and what holds it: from the coordinates of its boxes to the viewport's.
    internal static Matrix3x2 MatrixOf(DocumentLayout layout, HtmlElement element)
    {
        Matrix3x2 matrix = Matrix3x2.Identity;
        for (HtmlElement? e = element; e is not null; e = e.ParentElement)
        {
            if (layout.BoxOf(e) is { IsTransformed: true } box)
                matrix *= MatrixOf(box);
            // The transforms around a modal dialog's element do not reach it.
            if (layout.TopLayer.Count > 0 && layout.TopLayer.Any(top => ReferenceEquals(top.Element, e)))
                break;
        }
        return matrix;
    }

    private static Matrix3x2 MatrixOf(LayoutBox box) => box.Style.TransformOf(box.PaintX, box.PaintY, box.Width, box.Height);

    // A point of the viewport in the coordinates of an element's boxes.
    internal static Vector2 ToLocal(DocumentLayout layout, HtmlElement element, float x, float y) =>
        Through(MatrixOf(layout, element), new Vector2(x, y));

    private static Vector2 Through(Matrix3x2 matrix, Vector2 point) =>
        !matrix.IsIdentity && Matrix3x2.Invert(matrix, out Matrix3x2 inverse) ? Vector2.Transform(point, inverse) : point;

    // The place for a point where the hit test gave an element; null where nothing is laid out.
    internal static TextPlace? At(DocumentLayout layout, HtmlElement hit, float x, float y) =>
        Start(layout, hit, x, y) is var (box, point) ? Over(box, hit, point) ?? Nearest(box, point) : null;

    // The place in the hit element's own text, or null where the point is on none of it.
    internal static TextPlace? Over(DocumentLayout layout, HtmlElement hit, float x, float y) =>
        Start(layout, hit, x, y) is var (box, point) ? Over(box, hit, point) : null;

    // The box to look in: an inline box's lines are those of the block that holds it.
    private static (LayoutBox Box, Vector2 Point)? Start(DocumentLayout layout, HtmlElement hit, float x, float y)
    {
        for (HtmlElement? e = hit; e is not null; e = e.ParentElement)
            if (layout.BoxOf(e) is { Kind: BoxKind.Block or BoxKind.Atomic } box)
                return (box, ToLocal(layout, e, x, y));
        return null;
    }

    private static TextPlace? Over(LayoutBox box, HtmlElement hit, Vector2 point)
    {
        TextPlace? found = null;
        var pending = new Stack<LayoutBox>();
        pending.Push(box);
        while (pending.TryPop(out LayoutBox? container))
        {
            if (!container.ChildrenInline)
            {
                foreach (LayoutBox child in container.Children)
                    if (child is { IsAnonymous: true, HidesContent: false })
                        pending.Push(child);
                continue;
            }
            List<LineBox> lines = container.Lines ?? [];
            for (int i = 0; i < lines.Count; i++)
                foreach (LineFragment fragment in lines[i].Fragments)
                    if (
                        fragment is { Kind: LineFragmentKind.Text, Box.Node: HtmlTextNode node }
                        && ReferenceEquals(node.ParentNode, hit)
                        && DisplayRect
                            .Of(fragment.Rect.Offset(fragment.Box.PaintX, fragment.Box.PaintY))
                            .Contains(point.X, point.Y)
                    )
                        found = InText(container, i, fragment, node, Along(container, point));
        }
        return found;
    }

    // Where a point is along the lines of a container.
    private static float Along(LayoutBox container, Vector2 point) => container.Flow.IsVertical ? point.Y : point.X;

    // How far into the page, in the direction in which a container's lines and blocks follow each other, a part of it begins that
    // lies there from one place to another; the last one is the one most to the left in vertical-rl.
    private static float Across(LayoutBox container, float from, float to) =>
        container.Flow.Mode == WritingMode.VerticalRl ? -to : from;

    // A box ends just before its right edge, so a point there is in front of it in vertical-rl.
    private static float Across(LayoutBox container, Vector2 point) =>
        container.Flow.Mode switch
        {
            WritingMode.VerticalRl => MathF.BitDecrement(-point.X),
            WritingMode.VerticalLr => point.X,
            _ => point.Y,
        };

    // Goes down the box tree, a box at a step: the nearest line of a box with lines, the child at the point's height in a
    // block, and the nearest child of a table, a flex and a grid container.
    private static TextPlace? Nearest(LayoutBox box, Vector2 point)
    {
        bool isText = true;
        while (true)
        {
            if (box.Replaced != ReplacedKind.None)
                return Beside(box, box.OuterFlow.IsVertical ? point.Y : point.X);
            LayoutBox? inner;
            if (box.ChildrenInline && LineNear(box, point) is var (line, side))
            {
                LineBox found = box.Lines![line];
                isText &= side != LineSide.Empty;
                inner = BlockIn(box, found);
                if (inner is null)
                {
                    // The first line's first text or the last one's last, wherever it stands on the line.
                    LineFragment fragment = side switch
                    {
                        LineSide.Above => found.Fragments.Where(IsPlace).MinBy(f => f.Start),
                        LineSide.Below => found.Fragments.Where(IsPlace).MaxBy(f => f.Start),
                        _ => FragmentNear(found, Along(box, point))!.Value,
                    };
                    float x =
                        side is not (LineSide.Above or LineSide.Below) ? Along(box, point)
                        : side == LineSide.Above == RunsToLeft(fragment) ? Far
                        : -Far;
                    if (fragment.Box.Node is HtmlTextNode node)
                        return InText(box, line, fragment, node, x) with { IsText = isText };
                    inner = fragment.Box;
                    point = box.Flow.IsVertical ? point with { Y = x } : point with { X = x };
                }
            }
            else if (box.Part is TablePart.Table or TablePart.RowGroup or TablePart.Row || box.HasItems)
                inner = Closest(box, point, Takes);
            else
                inner = box.ChildrenInline ? null : AtHeight(box, point);
            inner ??= Closest(box, point, child => IsPlacedIn(child, box));
            if (inner is null)
                return In(box);
            box = inner;
            if (box.IsTransformed)
                point = Through(MatrixOf(box), point);
        }
    }

    // As in Chrome, a float never takes a point that is on none of it.
    private static bool Takes(LayoutBox child) => child is { IsOutOfFlow: false, IsFloat: false } && IsSeen(child);

    // What is out of the flow counts only where nothing in the flow does.
    private static bool IsPlacedIn(LayoutBox child, LayoutBox box) =>
        child.IsOutOfFlow && ReferenceEquals(child.ContainingBlock, box) && IsSeen(child);

    private static bool IsSeen(LayoutBox box) => HasExtent(box) && box.Style.IsVisible();

    // Whether a box takes room between those before and behind it.
    private static bool HasExtent(LayoutBox box) => (box.OuterFlow.IsVertical ? box.Width : box.Height) > 0;

    private static LayoutBox? AtHeight(LayoutBox box, Vector2 point)
    {
        float at = Across(box, point);
        foreach (LayoutBox child in box.Children)
        {
            float end = box.Flow.Mode switch
            {
                WritingMode.VerticalRl => -child.PaintX,
                WritingMode.VerticalLr => child.PaintX + child.Width,
                _ => child.PaintY + child.Height,
            };
            if (at < end && Takes(child))
                return child;
        }
        return box.Children.FindLast(Takes);
    }

    private static LayoutBox? Closest(LayoutBox box, Vector2 point, Func<LayoutBox, bool> takes)
    {
        LayoutBox? closest = null;
        float least = float.MaxValue;
        foreach (LayoutBox child in box.Children)
        {
            if (!takes(child))
                continue;
            float dx = Distance(point.X, child.PaintX, child.Width);
            float dy = Distance(point.Y, child.PaintY, child.Height);
            float distance = dx * dx + dy * dy;
            if (distance < least)
                (closest, least) = (child, distance);
        }
        return closest;

        // From the pixel at the point.
        static float Distance(float at, float start, float length) =>
            at + 1 < start ? start - at - 1
            : at > start + length ? at - start - length
            : 0;
    }

    private enum LineSide
    {
        On,
        Above,
        Below,

        // On a line that holds no text: the place is the end of the text before it, or else the start of what follows.
        Empty,
    }

    // The line at a height, or the nearest one with something on it; null when none has.
    private static (int Line, LineSide Side)? LineNear(LayoutBox box, Vector2 point)
    {
        List<LineBox> lines = box.Lines ?? [];
        point.X -= box.PaintX - (box.IsScrollContainer ? box.ScrollX : 0);
        point.Y -= box.PaintY - (box.IsScrollContainer ? box.ScrollY : 0);
        float y = Across(box, point);
        // The last line that starts at the height or above it.
        int at = lines.Count - 1;
        while (at >= 0 && y < TopOf(lines[at]))
            at--;
        bool isOn = at >= 0 && y < TopOf(lines[at]) + lines[at].Height;
        if (isOn && HasPlace(box, lines[at]))
            return (at, LineSide.On);
        for (int i = at; i >= 0; i--)
            if (HasPlace(box, lines[i]))
                return (i, isOn ? LineSide.Empty : LineSide.Below);
        for (int i = at + 1; i < lines.Count; i++)
            if (HasPlace(box, lines[i]))
                return (i, isOn ? LineSide.Empty : LineSide.Above);
        return null;

        float TopOf(LineBox line) => Across(box, line.Top, line.Top + line.Height);
    }

    private static bool HasPlace(LayoutBox box, LineBox line) =>
        line.Fragments.Exists(IsPlace) || BlockIn(box, line) is { } inner && HasExtent(inner);

    // The block inside an inline box that a line is made of.
    private static LayoutBox? BlockIn(LayoutBox box, LineBox line)
    {
        if (line.Fragments.Count > 0 || box.Inline is not { } content)
            return null;
        for (int i = line.StartEvent; i <= line.EndEvent; i++)
            if (content.Items[content.Events[i].Item] is { Kind: InlineItemKind.BlockInInline } item)
                return item.Box;
        return null;
    }

    // Generated text and markers have no place of their own.
    private static bool IsPlace(LineFragment fragment) =>
        fragment.Kind switch
        {
            LineFragmentKind.Text => fragment.Box.Node is HtmlTextNode && fragment.Box.Style.IsVisible(),
            LineFragmentKind.Atomic => fragment.Box is { Element: not null, IsMarker: false } && fragment.Box.Style.IsVisible(),
            _ => false,
        };

    private static bool RunsToLeft(LineFragment fragment) =>
        fragment.Kind == LineFragmentKind.Atomic ? RunsToLeft(fragment.Box) : fragment.IsRightToLeft;

    private static bool RunsToLeft(LayoutBox atomic) => atomic.RunsToLeft ?? atomic.OuterFlow.IsRightToLeft;

    // Where a fragment begins along its line.
    private static float LeftOf(LineFragment fragment, bool isVertical) =>
        (isVertical, fragment.Kind) switch
        {
            (false, LineFragmentKind.Atomic) => fragment.Box.PaintX,
            (false, _) => fragment.Box.PaintX + fragment.Rect.X,
            (true, LineFragmentKind.Atomic) => fragment.Box.PaintY,
            _ => fragment.Box.PaintY + fragment.Rect.Y,
        };

    // What a line has at an x, else the next thing after it, else the last one.
    private static LineFragment? FragmentNear(LineBox line, float x)
    {
        LineFragment? after = null;
        LineFragment? before = null;
        float next = float.MaxValue;
        float last = float.MinValue;
        foreach (LineFragment fragment in line.Fragments)
        {
            if (!IsPlace(fragment))
                continue;
            float left = LeftOf(fragment, line.IsVertical);
            float right = left + (line.IsVertical ? fragment.Rect.Height : fragment.Rect.Width);
            if (x >= left && x < right)
                return fragment;
            if (left > x)
            {
                if (left < next)
                    (after, next) = (fragment, left);
            }
            else if (right >= last)
                (before, last) = (fragment, right);
        }
        return after ?? before;
    }

    private static TextPlace InText(LayoutBox container, int line, LineFragment fragment, HtmlTextNode node, float x)
    {
        InlineContent content = container.Inline!;
        // The end of a line that a preserved line break ends is before it.
        int length = fragment.End - fragment.Start;
        if (content.Flags[fragment.End - 1] == CharFlags.ForcedBreak)
            length--;
        float[] advances = container.PlacedAdvances ?? content.Advance;
        float left = LeftOf(fragment, container.Flow.IsVertical);
        int unit = TextSelection.UnitAt(
            content.Text.AsMemory(fragment.Start, length),
            advances,
            fragment.Start,
            left,
            RunPlaces.Of(fragment, left, advances).Across(x)
        );
        if (unit < length || length == 0)
            return new TextPlace(new TextAnchor(node, content.Source[fragment.Start + unit]));
        // The last unit may show several of the text's: a letter that lost its accent in capitals.
        string text = node.Text;
        int last = content.Source[fragment.Start + length - 1];
        int end = last < text.Length ? last + Characters.LengthAt(text, last) : text.Length;
        List<LineBox> lines = container.Lines!;
        bool endsLine =
            line + 1 < lines.Count && !lines[line].Fragments.Exists(other => IsPlace(other) && other.Start > fragment.Start);
        return new TextPlace(new TextAnchor(node, end), EndsLine: endsLine);
    }

    // Before or behind an image or a field, by its nearer half and the way the text runs where it stands.
    private static TextPlace? Beside(LayoutBox box, float x)
    {
        if (box.Element is not { ParentNode: not null } element)
            return null;
        float middle = box.OuterFlow.IsVertical ? box.PaintY + box.Height / 2 : box.PaintX + box.Width / 2;
        return new TextPlace(
            x < middle != RunsToLeft(box) ? TextAnchor.Before(element) : TextAnchor.Behind(element),
            IsText: false
        );
    }

    // In a box that has no text.
    private static TextPlace? In(LayoutBox box)
    {
        if (box.Element is { } element)
            return new TextPlace(new TextAnchor(element, -1), IsText: false);
        foreach (LayoutBox child in box.Children)
            if ((child.Element ?? child.Node) is { ParentNode: not null } node)
                return new TextPlace(TextAnchor.Before(node), IsText: false);
        return null;
    }
}
